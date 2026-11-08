using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Persistence;
using Orake.Common.Protocol;
using Orake.Common.Text;
using Orake.GameServer;
using Orake.GameServer.Content;
using Orake.GameServer.Features;
using Orake.GameServer.Networking;
using Orake.GameServer.World;
using Orake.Storage.LegacyFiles;
using static Orake.Tests.GameplayTests;

namespace Orake.Tests;

/// <summary>Reading the VB6 in-memory record layout the editors send.</summary>
public sealed class Vb6MemoryReaderTests
{
    [Theory]
    [InlineData(typeof(ItemDefinition))]
    [InlineData(typeof(NpcDefinition))]
    [InlineData(typeof(ShopDefinition))]
    [InlineData(typeof(SpellDefinition))]
    [InlineData(typeof(ResourceDefinition))]
    [InlineData(typeof(AnimationDefinition))]
    [InlineData(typeof(QuestDefinition))]
    [InlineData(typeof(PetDefinition))]
    public void EveryEditedRecordSurvivesAMemoryRoundTrip(Type type)
    {
        var original = (IVb6Record)Activator.CreateInstance(type)!;
        original.Visit(new RandomFiller(type.Name.Length));

        var memory = Vb6MemoryWriter.Write(original);
        var read = typeof(Vb6MemoryReaderTests).GetMethod(nameof(ReadRecord), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.MakeGenericMethod(type);
        var copy = (IVb6Record)read.Invoke(null, [memory])!;

        Assert.Equal(Vb6Binary.Write(original), Vb6Binary.Write(copy));
        Assert.Equal(memory, Vb6MemoryWriter.Write(copy));
    }

    private static T ReadRecord<T>(byte[] memory) where T : IVb6Record, new() => Vb6MemoryReader.Read<T>(memory);

    [Fact]
    public void FixedStringsUseCodePage1252InMemory()
    {
        var euro = (char)0x80;
        var eAcute = (char)0xE9;
        var anim = new AnimationDefinition { Name = $"{euro}x{eAcute}".PadRight(20) };
        var memory = Vb6MemoryWriter.Write(anim);
        Assert.Equal(0x20AC, BitConverter.ToUInt16(memory, 0));
        Assert.Equal(0xE9, BitConverter.ToUInt16(memory, 4));
        Assert.Equal($"{euro}x{eAcute}", Vb6MemoryReader.Read<AnimationDefinition>(memory).Name[..3]);

        // A character outside code page 1252 (here U+043A) becomes '?', as VB6's ANSI conversion does.
        memory[2] = 0x3A;
        memory[3] = 0x04;
        Assert.Equal('?', Vb6MemoryReader.Read<AnimationDefinition>(memory).Name[1]);
    }

    [Fact]
    public void AShortRecordIsRejected()
    {
        var memory = Vb6MemoryWriter.Write(new ItemDefinition());
        Assert.Throws<InvalidDataException>(() => Vb6MemoryReader.Read<ItemDefinition>(memory.AsSpan(0, memory.Length - 1)));
    }

    /// <summary>Fills every field of a record with pseudo-random values (including ANSI bytes 0x80-0xFF).</summary>
    private sealed class RandomFiller(int seed) : IVb6Visitor
    {
        private readonly Random _random = new(seed);

        public bool IsReading => true;

        public void Byte(ref byte value) => value = (byte)_random.Next(256);

        public void Boolean(ref bool value) => value = _random.Next(2) == 1;

        public void Int16(ref short value) => value = (short)_random.Next(short.MinValue, short.MaxValue);

        public void Int32(ref int value) => value = _random.Next(int.MinValue, int.MaxValue);

        public void Single(ref float value) => value = (float)(_random.NextDouble() * 1000);

        public void Double(ref double value) => value = _random.NextDouble() * 1e6;

        public void FixedString(ref string value, int length)
        {
            var chars = new char[length];
            for (var i = 0; i < length; i++)
            {
                chars[i] = (char)_random.Next(0x20, 0x100);
            }

            value = new string(chars);
        }

        public void String(ref string value) => throw new NotSupportedException();

        public void ArrayDescriptor(ref int lowerBound, ref int count) => throw new NotSupportedException();

        public void Record(IVb6Record record) => record.Visit(this);
    }
}

/// <summary>Phase 4 end to end: the DevSuite content editors, the news editor and the class choice.</summary>
public sealed class ContentEditorsTests : IAsyncLifetime
{
    private const int Sword = 5;
    private const int Fireball = 3;
    private const int Slash = 2;
    private const int Rat = 6;

    private readonly string _dataDirectory = Path.Combine(Path.GetTempPath(), "orake-tests", Guid.NewGuid().ToString("N"));
    private IHost _server = null!;
    private int _port;

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_dataDirectory);
        await File.WriteAllTextAsync(Path.Combine(_dataDirectory, "classes.ini"), """
            [CLASS1]
            Name=Warrior
            MaleSprite=7
            FemaleSprite=9
            Attack=5
            Endurance=5
            [CLASS2]
            Name=Knight
            MaleSprite=7
            FemaleSprite=9
            Attack=3
            Endurance=4
            StartSpellCount=1
            StartSpell1=3
            """);

        var stores = new LegacyGameContentStores(new LegacyFileLayout(_dataDirectory));
        await stores.Items.SaveAsync(Sword, new ItemDefinition { Name = "Old".PadRight(GameConstants.NameLength) });
        await stores.Spells.SaveAsync(Fireball, new SpellDefinition { Name = "Fireball".PadRight(GameConstants.NameLength) });
        await stores.Animations.SaveAsync(Slash, new AnimationDefinition { Name = "Slash".PadRight(GameConstants.NameLength) });
        await stores.Maps.SaveAsync(77, new MapDefinition { Name = "Town".PadRight(20) });

        var builder = Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["GameServer:Port"] = "0",
            ["GameServer:DataDirectory"] = _dataDirectory,
            ["GameServer:MainServer:Host"] = "127.0.0.1",
            ["GameServer:MainServer:Port"] = "1",
            ["GameServer:MainServer:ReconnectDelay"] = "00:01:00",
        });
        builder.Services.AddOptions<GameServerOptions>().Bind(builder.Configuration.GetSection(GameServerOptions.SectionName));
        builder.Services.AddGameServer();
        _server = builder.Build();
        await _server.StartAsync();
        _port = await _server.Services.GetRequiredService<ClientListener>().ListeningPort.WaitAsync(TimeSpan.FromSeconds(5));
    }

    public async Task DisposeAsync()
    {
        await _server.StopAsync();
        _server.Dispose();
        if (Directory.Exists(_dataDirectory))
        {
            Directory.Delete(_dataDirectory, recursive: true);
        }
    }

    // A saved item is 1206 bytes, over the 999-byte client packet limit on this branch; the map-event-editors slice
    // lifts the limit for mapper+ sessions. Remove the Skip once both are merged.
    [Fact(Skip = "Needs the larger client packet limit for staff from the map-event-editors slice")]
    public async Task AnAdminSavedItemReachesOtherPlayersAndIsPersisted()
    {
        using var admin = await TestClient.ConnectAsync(_port);
        await CreateAndEnterAsync(admin, "ada", "Ada");
        await MakeDeveloperAsync("Ada");
        using var other = await TestClient.ConnectAsync(_port);
        await CreateAndEnterAsync(other, "bob", "Bob");

        await admin.SendAsync(PacketWriter.ForMessage(ClientPacket.RequestEditItem));
        await admin.ReceiveUntilAsync(ServerPacket.ItemEditor);

        var sword = new ItemDefinition { Name = "Sword".PadRight(GameConstants.NameLength), Type = (byte)ItemType.Weapon, Price = 250 };
        await admin.SendAsync(SaveItem(Sword, revision: 7, sword));

        var update = await other.ReceiveUntilAsync(ServerPacket.UpdateItem, r => r.ReadInt32() == Sword && r.ReadInt16() == 'S');
        Assert.Equal(Sword, update.ReadInt32());
        Assert.Equal("Sword", ReadMemoryString(update, 5));

        var content = _server.Services.GetRequiredService<GameContent>();
        Assert.Equal(250, content.Items[Sword].Price);

        var stores = new LegacyGameContentStores(new LegacyFileLayout(_dataDirectory));
        var saved = await EventuallyAsync(async () => (await stores.Items.LoadAllAsync())[Sword], item => VbString.TrimToNull(item.Name) == "Sword");
        Assert.Equal(250, saved.Price);
        Assert.Equal((byte)ItemType.Weapon, saved.Type);
        await EventuallyAsync(async () => (await stores.LoadDataRevisionsAsync())[(int)DataRevision.Item], revision => revision == 7);
    }

    [Fact]
    public async Task AnAdminSavedNpcReachesOtherPlayersAndIsPersisted()
    {
        using var admin = await TestClient.ConnectAsync(_port);
        await CreateAndEnterAsync(admin, "ada", "Ada");
        await MakeDeveloperAsync("Ada");
        using var other = await TestClient.ConnectAsync(_port);
        await CreateAndEnterAsync(other, "bob", "Bob");

        await admin.SendAsync(PacketWriter.ForMessage(ClientPacket.RequestEditNpc));
        await admin.ReceiveUntilAsync(ServerPacket.NpcEditor);

        var rat = new NpcDefinition { Name = "Rat".PadRight(GameConstants.NameLength), Hp = 42, Level = 3 };
        var save = PacketWriter.ForMessage(ClientPacket.SaveNpc);
        save.WriteInt32(Rat);
        save.WriteInt16(4);
        save.WriteBytes(Vb6MemoryWriter.Write(rat));
        await admin.SendAsync(save);

        var update = await other.ReceiveUntilAsync(ServerPacket.UpdateNpc, r => r.ReadInt32() == Rat);
        Assert.Equal(Rat, update.ReadInt32());
        Assert.Equal("Rat", ReadMemoryString(update, 3));
        Assert.Equal(42, _server.Services.GetRequiredService<GameContent>().Npcs[Rat].Hp);

        var stores = new LegacyGameContentStores(new LegacyFileLayout(_dataDirectory));
        var saved = await EventuallyAsync(async () => (await stores.Npcs.LoadAllAsync())[Rat], npc => VbString.TrimToNull(npc.Name) == "Rat");
        Assert.Equal(42, saved.Hp);
        Assert.Equal(3, saved.Level);
        await EventuallyAsync(async () => (await stores.LoadDataRevisionsAsync())[(int)DataRevision.Npc], revision => revision == 4);
    }

    [Fact]
    public async Task PlayersCannotUseTheEditors()
    {
        using var client = await TestClient.ConnectAsync(_port);
        await CreateAndEnterAsync(client, "eve", "Eve");

        await client.SendAsync(PacketWriter.ForMessage(ClientPacket.RequestEditItem));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.ReceiveUntilAsync(ServerPacket.ItemEditor, within: TimeSpan.FromSeconds(1)));

        await client.SendAsync(SaveAnimation(Slash, revision: 9, new AnimationDefinition { Name = "Hacked".PadRight(GameConstants.NameLength) }));
        var news = PacketWriter.ForMessage(ClientPacket.EditNews);
        news.WriteString("Free gold!");
        await client.SendAsync(news);
        await client.SendAsync(PacketWriter.ForMessage(ClientPacket.CheckPing));
        await client.ReceiveUntilAsync(ServerPacket.SendPing);

        var content = _server.Services.GetRequiredService<GameContent>();
        Assert.Equal("Slash", VbString.TrimToNull(content.Animations[Slash].Name));
        Assert.NotEqual(9, _server.Services.GetRequiredService<GameWorld>().DataRevisions[(int)DataRevision.Animation]);
        var stores = new LegacyGameContentStores(new LegacyFileLayout(_dataDirectory));
        Assert.Equal("Slash", VbString.TrimToNull((await stores.Animations.LoadAllAsync())[Slash].Name));
        Assert.False(File.Exists(Path.Combine(_dataDirectory, "news.txt")));
    }

    [Fact]
    public async Task AnAdminSavesRecipesAndNews()
    {
        using var admin = await TestClient.ConnectAsync(_port);
        await CreateAndEnterAsync(admin, "ada", "Ada");
        await MakeDeveloperAsync("Ada");

        await admin.SendAsync(PacketWriter.ForMessage(ClientPacket.RequestEditRecipe));
        await admin.ReceiveUntilAsync(ServerPacket.RecipeEditor);

        var save = PacketWriter.ForMessage(ClientPacket.SaveRecipe);
        save.WriteInt32(4);
        save.WriteInt16(3);
        save.WriteString("Bread");
        save.WriteInt32(2);
        save.WriteInt32(10);
        save.WriteInt32(2);
        save.WriteByte(1);
        save.WriteInt32(0);
        save.WriteInt32(11);
        save.WriteInt32(1);
        save.WriteInt32(0);
        save.WriteInt32(15);
        save.WriteInt32(3);
        await admin.SendAsync(save);

        var update = await admin.ReceiveUntilAsync(ServerPacket.UpdateRecipe, r => r.ReadInt32() == 4);
        Assert.Equal(4, update.ReadInt32());
        Assert.Equal("Bread", update.ReadString());

        var stores = new LegacyGameContentStores(new LegacyFileLayout(_dataDirectory));
        var recipe = await EventuallyAsync(async () => (await stores.Recipes.LoadAllAsync())[4], r => r.Name == "Bread");
        Assert.Equal(2, recipe.Type);
        Assert.Equal(11, recipe.ResultItem);
        Assert.Equal(15, recipe.Exp);

        var news = PacketWriter.ForMessage(ClientPacket.EditNews);
        news.WriteString("  Server up  ");
        await admin.SendAsync(news);
        var newsFile = Path.Combine(_dataDirectory, "news.txt");
        await Eventually(() => File.Exists(newsFile), exists => exists);
        Assert.Equal("Server up\r\n", await File.ReadAllTextAsync(newsFile));
    }

    [Fact]
    public async Task AClassCanOnlyBeChosenWhenOffered()
    {
        using var client = await TestClient.ConnectAsync(_port);
        await CreateAndEnterAsync(client, "kit", "Kit");
        var loop = _server.Services.GetRequiredService<GameLoop>();
        var sessions = _server.Services.GetRequiredService<ClientSessions>();
        var kit = await loop.InvokeAsync(() => sessions.Playing.Single(s => s.Name == "Kit"));
        var attack = await loop.InvokeAsync(() => kit.Character!.Stats[(int)Stat.Attack]);

        var choose = PacketWriter.ForMessage(ClientPacket.NewClass);
        choose.WriteByte(2);
        await client.SendAsync(choose);
        await client.SendAsync(PacketWriter.ForMessage(ClientPacket.CheckPing));
        await client.ReceiveUntilAsync(ServerPacket.SendPing);
        Assert.Equal(1, await loop.InvokeAsync(() => kit.Character!.Class));

        await loop.InvokeAsync(() =>
        {
            _server.Services.GetRequiredService<ContentEditorFeature>().OfferNewClass(kit, 1);
            return 0;
        });
        Assert.Equal(1, (await client.ReceiveUntilAsync(ServerPacket.NewClass)).ReadByte());
        await client.SendAsync(choose);
        var spells = await client.ReceiveUntilAsync(ServerPacket.Spells);
        Assert.Equal(Fireball, spells.ReadInt32());

        Assert.Equal(2, await loop.InvokeAsync(() => kit.Character!.Class));
        Assert.Equal(attack + 3, await loop.InvokeAsync(() => kit.Character!.Stats[(int)Stat.Attack]));

        // The offer is used up.
        await client.SendAsync(choose);
        await client.SendAsync(PacketWriter.ForMessage(ClientPacket.CheckPing));
        await client.ReceiveUntilAsync(ServerPacket.SendPing);
        Assert.Equal(attack + 3, await loop.InvokeAsync(() => kit.Character!.Stats[(int)Stat.Attack]));
    }

    private async Task MakeDeveloperAsync(string name)
    {
        var loop = _server.Services.GetRequiredService<GameLoop>();
        var sessions = _server.Services.GetRequiredService<ClientSessions>();
        await loop.InvokeAsync(() => sessions.Playing.Single(s => s.Name == name).Account!.Access = (byte)AccessLevel.Developer);
    }

    private static async Task<T> EventuallyAsync<T>(Func<Task<T>> read, Func<T, bool> done)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (true)
        {
            try
            {
                var value = await read();
                if (done(value))
                {
                    return value;
                }
            }
            catch (IOException)
            {
                // The server may be replacing the file right now.
            }

            if (DateTime.UtcNow > deadline)
            {
                Assert.Fail("Condition was not met within 5 seconds.");
            }

            await Task.Delay(25);
        }
    }

    private static PacketWriter SaveItem(int index, short revision, ItemDefinition item)
    {
        var p = PacketWriter.ForMessage(ClientPacket.SaveItem);
        p.WriteInt32(index);
        p.WriteInt16(revision);
        p.WriteBytes(Vb6MemoryWriter.Write(item));
        return p;
    }

    private static PacketWriter SaveAnimation(int index, short revision, AnimationDefinition animation)
    {
        var p = PacketWriter.ForMessage(ClientPacket.SaveAnimation);
        p.WriteInt32(index);
        p.WriteInt16(revision);
        p.WriteBytes(Vb6MemoryWriter.Write(animation));
        return p;
    }

    private static string ReadMemoryString(Received received, int length)
    {
        var chars = new char[length];
        for (var i = 0; i < length; i++)
        {
            chars[i] = (char)received.ReadInt16();
        }

        return new string(chars);
    }
}
