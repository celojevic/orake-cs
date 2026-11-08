using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Protocol;
using Orake.Common.Text;
using Orake.GameServer;
using Orake.GameServer.Networking;
using Orake.GameServer.World;
using Orake.Storage.LegacyFiles;
using static Orake.Tests.GameplayTests;

namespace Orake.Tests;

/// <summary>Phase 3 end to end: guilds, friends and blocks, and the player market.</summary>
public sealed class GuildsSocialMarketTests : IAsyncLifetime
{
    private const int Gold = 1;
    private const int Sword = 2;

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
            """);

        var stores = new LegacyGameContentStores(new LegacyFileLayout(_dataDirectory));
        await stores.Items.SaveAsync(Gold, new ItemDefinition { Name = "Gold".PadRight(20), Type = (byte)ItemType.Currency });
        await stores.Items.SaveAsync(Sword, new ItemDefinition { Name = "Sword".PadRight(20), Type = (byte)ItemType.None });

        // A group warp just below the start tile (14, 9), to a copy of map 78.
        var town = new MapDefinition { Name = "Town".PadRight(20) };
        town.Tiles[14, 10].Type = (byte)TileType.GuildWarp;
        town.Tiles[14, 10].Data1 = 78;
        town.Tiles[14, 10].Data2 = 5;
        town.Tiles[14, 10].Data3 = 6;
        await stores.Maps.SaveAsync(77, town);
        await stores.Maps.SaveAsync(78, new MapDefinition { Name = "Dungeon".PadRight(20) });

        var builder = Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["GameServer:Port"] = "0",
            ["GameServer:ListenAddress"] = "127.0.0.1",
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

    [Fact]
    public async Task GuildLifecycle()
    {
        using var alice = await TestClient.ConnectAsync(_port);
        await CreateAndEnterAsync(alice, "alice", "Hero");
        using var bob = await TestClient.ConnectAsync(_port);
        await CreateAndEnterAsync(bob, "bob", "Bobby");

        // Too poor (and too low) to found a guild.
        await alice.SendAsync(GuildCommand(1, "Knights", "KNT"));
        await ExpectMessageAsync(alice, ServerPacket.BattleMsg, "You need to be at least combat level 10 to start a guild.");
        await OnLoopAsync(() => Player("Hero").Character!.Level = 10);
        await alice.SendAsync(GuildCommand(1, "Knights", "KNT"));
        await ExpectMessageAsync(alice, ServerPacket.BattleMsg, "Not enough gold.");

        await OnLoopAsync(() => SetSlot("Hero", 1, Gold, 150000));
        await alice.SendAsync(GuildCommand(1, "Knights", "KNT"));
        var guildPanel = await alice.ReceiveUntilAsync(ServerPacket.SendGuild);
        Assert.Equal("Knights", guildPanel.ReadString());
        Assert.Equal("KNT", guildPanel.ReadString());
        await ExpectMessageAsync(alice, ServerPacket.BattleMsg, "Guild successfully created!");
        Assert.Equal(50000, await OnLoopAsync(() => Player("Hero").Character!.Inventory[1].Value));
        await Eventually(() => File.Exists(Path.Combine(_dataDirectory, "guilds", "Guild1.dat")), exists => exists);

        // Players see the guild in the player data.
        var heroData = await alice.ReceiveUntilAsync(ServerPacket.PlayerData, r => r.ReadInt32() > 0 && r.ReadString() == "Hero");
        Assert.Contains("Knights", ReadGuildName(heroData));

        // Bob can't chat in a guild he isn't in.
        await bob.SendAsync(SayGuild("hello?"));
        await ExpectMessageAsync(bob, ServerPacket.BattleMsg, "You need to be in a guild to chat in the Guild channel!");

        // Invite and accept.
        await alice.SendAsync(GuildCommand(2, "Bobby", ""));
        var invite = await bob.ReceiveUntilAsync(ServerPacket.GuildInvite);
        Assert.Equal("Hero", invite.ReadString());
        Assert.Equal("Knights", invite.ReadString());
        await ExpectMessageAsync(alice, ServerPacket.BattleMsg, "Guild invite sent!");

        await bob.SendAsync(GuildCommand(6, "", ""));
        await ExpectMessageAsync(bob, ServerPacket.BattleMsg, "Welcome to Knights.");
        var joined = await alice.ReceiveUntilAsync(ServerPacket.SayMsg);
        Assert.Equal("Bobby", joined.ReadString());
        joined.ReadByte();
        joined.ReadByte();
        Assert.Equal("Joined the guild.", joined.ReadString());
        Assert.Equal(3, joined.ReadByte());
        Assert.Equal("[KNT] ", joined.ReadString());
        Assert.Equal(1, await OnLoopAsync(() => Player("Bobby").Character!.GuildFileId));

        // Guild chat reaches both members.
        await bob.SendAsync(SayGuild("hi all"));
        foreach (var client in new[] { alice, bob })
        {
            var chat = await client.ReceiveUntilAsync(ServerPacket.SayMsg, r =>
            {
                var name = r.ReadString();
                r.ReadByte();
                r.ReadByte();
                return name == "Bobby" && r.ReadString() == "hi all";
            });
            Assert.Equal("Bobby", chat.ReadString());
        }

        // A rank-1 member may not kick.
        await bob.SendAsync(GuildCommand(9, "Hero", ""));
        await ExpectMessageAsync(bob, ServerPacket.BattleMsg, "Sorry, your Guild rank is not high enough!");

        // The founder can't leave; Bob can.
        await alice.SendAsync(GuildCommand(3, "", ""));
        await ExpectMessageAsync(alice, ServerPacket.BattleMsg, "The founder cannot leave or be kicked. Founder status must first be transferred.");
        await bob.SendAsync(GuildCommand(3, "", ""));
        await ExpectMessageAsync(bob, ServerPacket.BattleMsg, "You have left the guild.");
        Assert.Equal(0, await OnLoopAsync(() => Player("Bobby").Character!.GuildFileId));
        Assert.False(await OnLoopAsync(() => Player("Hero").Guild!.Members.Skip(1).Any(m => m.Used && VbString.Trim(m.UserName) == "Bobby")));

        // Logging out unloads the guild (and saves it); logging back in loads it again.
        alice.Dispose();
        var guilds = _server.Services.GetRequiredService<GuildService>();
        await EventuallyAsync(() => OnLoopAsync(() => guilds.FindLoaded(1)), slot => slot == 0);
        var saved = await _server.Services.GetRequiredService<Orake.Common.Storage.IGuildStore>().LoadAsync(1);
        Assert.NotNull(saved);
        Assert.Equal("Knights", saved.Name);
        Assert.Equal(1, saved.Members.Skip(1).Count(m => m.Used));
    }

    [Fact]
    public async Task FriendsAndBlocks()
    {
        using var alice = await TestClient.ConnectAsync(_port);
        await CreateAndEnterAsync(alice, "carol", "Carol");
        using var bob = await TestClient.ConnectAsync(_port);
        await CreateAndEnterAsync(bob, "dave", "Dave");

        await alice.SendAsync(Named(ClientPacket.AddFriend, "Carol"));
        await ExpectMessageAsync(alice, ServerPacket.PlayerMsg, "You can't add yourself!");
        await alice.SendAsync(Named(ClientPacket.AddFriend, "Nobody"));
        await ExpectMessageAsync(alice, ServerPacket.PlayerMsg, "That player doesn't exist!");

        await alice.SendAsync(Named(ClientPacket.AddFriend, "Dave"));
        await ExpectMessageAsync(alice, ServerPacket.PlayerMsg, "You added Dave to your friend list!");
        var list = await alice.ReceiveUntilAsync(ServerPacket.FriendsList);
        Assert.Equal(1, list.ReadInt32());
        await alice.SendAsync(Named(ClientPacket.AddFriend, "Dave"));
        await ExpectMessageAsync(alice, ServerPacket.PlayerMsg, "Dave is already your friend!");

        await alice.SendAsync(PacketWriter.ForMessage(ClientPacket.FriendList));
        await ExpectMessageAsync(alice, ServerPacket.PlayerMsg, "Friend List: Dave");

        await alice.SendAsync(Named(ClientPacket.RemoveFriend, "Dave"));
        await ExpectMessageAsync(alice, ServerPacket.PlayerMsg, "You deleted Dave from your friend list!");
        list = await alice.ReceiveUntilAsync(ServerPacket.FriendsList);
        Assert.Equal(0, list.ReadInt32());

        await alice.SendAsync(Named(ClientPacket.AddBlock, "Dave"));
        await ExpectMessageAsync(alice, ServerPacket.PlayerMsg, "Player added to block list.");
        var blocks = await alice.ReceiveUntilAsync(ServerPacket.PlayerBlock);
        Assert.Equal("Dave", VbString.Trim(blocks.ReadString()));

        // Blocked players can't send private messages.
        var tell = PacketWriter.ForMessage(ClientPacket.PlayerMsg);
        tell.WriteString("Carol");
        tell.WriteString("psst");
        await bob.SendAsync(tell);

        await alice.SendAsync(Named(ClientPacket.AddBlock, "Dave"));
        await ExpectMessageAsync(alice, ServerPacket.PlayerMsg, "Player already added.");
        await alice.SendAsync(Named(ClientPacket.RemoveBlock, "Dave"));
        await ExpectMessageAsync(alice, ServerPacket.PlayerMsg, "Player removed from block list.");
        await alice.SendAsync(PacketWriter.ForMessage(ClientPacket.BlockList));
        await ExpectMessageAsync(alice, ServerPacket.PlayerMsg, "Block List: None");

        // Once unblocked, the next message arrives (the first one never did).
        await bob.SendAsync(tell);
        var from = await alice.ReceiveUntilAsync(ServerPacket.PlayerMsg, r => r.ReadString().StartsWith("From "));
        Assert.Equal("From Dave: psst", from.ReadString());
    }

    [Fact]
    public async Task MarketListBuyAndCollect()
    {
        using var seller = await TestClient.ConnectAsync(_port);
        await CreateAndEnterAsync(seller, "erin", "Erin");
        using var buyer = await TestClient.ConnectAsync(_port);
        await CreateAndEnterAsync(buyer, "finn", "Finn");

        // A non-stackable sword whose slot value claims 5 copies must list (and sell) as one sword.
        await OnLoopAsync(() => SetSlot("Erin", 1, Sword, 5));
        await OnLoopAsync(() => SetSlot("Finn", 1, Gold, 300));

        var sell = PacketWriter.ForMessage(ClientPacket.MarketSellItem);
        sell.WriteInt32(Sword);
        sell.WriteInt32(5);
        sell.WriteInt32(500);
        sell.WriteByte(0);
        await seller.SendAsync(sell);
        var listed = await buyer.ReceiveUntilAsync(ServerPacket.MarketDataSlot);
        var marketSlot = listed.ReadInt32();
        Assert.Equal(MarketService.StatusAvailable, listed.ReadByte());
        Assert.Equal(Sword, listed.ReadInt32());
        Assert.Equal(1, listed.ReadInt32());
        Assert.Equal(500, listed.ReadInt32());
        Assert.Equal("Erin", listed.ReadString());
        await ExpectMessageAsync(seller, ServerPacket.PlayerMsg, "Your item has been listed on the market.");
        Assert.Equal(0, await OnLoopAsync(() => Player("Erin").Character!.Inventory[1].ItemNum));
        await Eventually(() => File.Exists(Path.Combine(_dataDirectory, "market_data.dat")), exists => exists);

        // A second listing in the same slot is refused.
        await OnLoopAsync(() => SetSlot("Erin", 2, Sword, 1));
        await seller.SendAsync(sell);
        await ExpectMessageAsync(seller, ServerPacket.PlayerMsg, "You cannot list anymore items on the market!");

        // Not enough gold, then enough.
        await buyer.SendAsync(Slot(ClientPacket.BuyMarketData, marketSlot));
        await ExpectMessageAsync(buyer, ServerPacket.PlayerMsg, "You do not have enough to buy this item.");
        await OnLoopAsync(() => SetSlot("Finn", 1, Gold, 800));
        await buyer.SendAsync(Slot(ClientPacket.BuyMarketData, marketSlot));
        await ExpectMessageAsync(buyer, ServerPacket.PlayerMsg, "You have successfully purchased an item.");
        Assert.Equal(300, await OnLoopAsync(() => Player("Finn").Character!.Inventory[1].Value));
        Assert.Equal(1, await OnLoopAsync(() => Player("Finn").Character!.Inventory.Skip(1).Count(s => s.ItemNum == Sword)));

        // Buying the sold listing again does nothing; the buyer can't collect the seller's pay.
        await buyer.SendAsync(Slot(ClientPacket.BuyMarketData, marketSlot));
        await buyer.SendAsync(Slot(ClientPacket.GetMarketPay, marketSlot));

        await seller.SendAsync(Slot(ClientPacket.GetMarketPay, marketSlot));
        var cleared = await seller.ReceiveUntilAsync(ServerPacket.MarketDataSlot, r => r.ReadInt32() == marketSlot && r.ReadByte() == MarketService.StatusNone);
        Assert.Equal(marketSlot, cleared.ReadInt32());
        Assert.Equal(500, await OnLoopAsync(() => Player("Erin").Character!.Inventory.Skip(1).Single(s => s.ItemNum == Gold).Value));
        Assert.Equal(300, await OnLoopAsync(() => Player("Finn").Character!.Inventory[1].Value));
        Assert.Equal(1, await OnLoopAsync(() => Player("Finn").Character!.Inventory.Skip(1).Count(s => s.ItemNum == Sword)));

        // The saved market matches.
        var store = _server.Services.GetRequiredService<Orake.Common.Storage.IMarketStore>();
        await EventuallyAsync(async () => (await store.LoadAsync()).Listings[marketSlot].Status, status => status == MarketService.StatusNone);
    }

    [Fact]
    public async Task GroupWarpCopiesTheMapToAFreeDungeonSlot()
    {
        using var client = await TestClient.ConnectAsync(_port);
        await CreateAndEnterAsync(client, "gina", "Gina");

        var move = PacketWriter.ForMessage(ClientPacket.PlayerMove);
        move.WriteByte((byte)Direction.Down);
        move.WriteByte((byte)MovementType.Walking);
        move.WriteByte(14);
        move.WriteByte(9);
        await client.SendAsync(move);

        var check = await client.ReceiveUntilAsync(ServerPacket.CheckForMap);
        check.ReadInt32();
        Assert.Equal(301, check.ReadInt32());
        var content = _server.Services.GetRequiredService<Orake.GameServer.Content.GameContent>();
        Assert.Equal("Dungeon", await OnLoopAsync(() => VbString.Trim(content.Maps[301].Name)));
        Assert.Equal((301, 5, 6), await OnLoopAsync(() => (Player("Gina").Map, (int)Player("Gina").Character!.X, (int)Player("Gina").Character!.Y)));
    }

    [Fact]
    public void MarketDatesUseVb6Format()
    {
        var today = new DateTime(2026, 1, 31);
        Assert.Equal("3/2/2026", MarketService.FormatDate(today.AddDays(30)));
        Assert.Equal(30, MarketService.DaysUntil(MarketService.FormatDate(today.AddDays(30)).PadRight(20), today));
        Assert.Equal(0, MarketService.DaysUntil("garbage", today));
    }

    // ---------------------------------------------------------------------------------------------

    private static async Task EventuallyAsync<T>(Func<Task<T>> read, Func<T, bool> done)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!done(await read()))
        {
            Assert.True(DateTime.UtcNow < deadline, "Condition was not met within 5 seconds.");
            await Task.Delay(25);
        }
    }

    private ClientSession Player(string name) =>
        _server.Services.GetRequiredService<ClientSessions>().Playing.Single(s => s.Name == name);

    private Task<T> OnLoopAsync<T>(Func<T> function) => _server.Services.GetRequiredService<GameLoop>().InvokeAsync(function);

    private Task OnLoopAsync(Action action) => OnLoopAsync(() =>
    {
        action();
        return 0;
    });

    private void SetSlot(string name, int slot, int itemNum, int value)
    {
        var inv = Player(name).Character!.Inventory[slot];
        inv.ItemNum = itemNum;
        inv.Value = value;
    }

    private static PacketWriter GuildCommand(short command, string text, string text2)
    {
        var p = PacketWriter.ForMessage(ClientPacket.GuildCommand);
        p.WriteInt16(command);
        p.WriteString(text);
        p.WriteString(text2);
        return p;
    }

    private static PacketWriter SayGuild(string message) => Named(ClientPacket.SayGuild, message);

    private static PacketWriter Named(ClientPacket id, string name)
    {
        var p = PacketWriter.ForMessage(id);
        p.WriteString(name);
        return p;
    }

    private static PacketWriter Slot(ClientPacket id, int slot)
    {
        var p = PacketWriter.ForMessage(id);
        p.WriteInt32(slot);
        return p;
    }

    private static Task<Received> ExpectMessageAsync(TestClient client, ServerPacket id, string text) =>
        client.ReceiveUntilAsync(id, r => r.ReadString() == text);

    /// <summary>Skips a PlayerData packet's fixed part and returns the guild name ("" if none).</summary>
    private static string ReadGuildName(Received data)
    {
        data.ReadInt32();
        data.ReadString();
        data.ReadByte();
        data.ReadInt32();
        data.ReadInt32();
        for (var i = 0; i < 5; i++)
        {
            data.ReadByte();
        }

        for (var i = 0; i < 5 + (GameConstants.StatCount * 2); i++)
        {
            data.ReadInt32();
        }

        return data.ReadByte() == 1 ? data.ReadString() : string.Empty;
    }
}
