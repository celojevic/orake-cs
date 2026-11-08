using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Protocol;
using Orake.GameServer;
using Orake.GameServer.Networking;
using Orake.GameServer.World;
using Orake.Storage.LegacyFiles;
using static Orake.Tests.GameplayTests;

namespace Orake.Tests;

/// <summary>Phase 3 crafting and pets end to end: crafting at a station, summoning, commanding and releasing pets.</summary>
public sealed class CraftingPetsTests : IAsyncLifetime
{
    private const int Ore = 1;
    private const int Bar = 2;
    private const int Whistle = 3;
    private const int SmeltBar = 1;
    private const int Wolf = 1;
    private const int OreSlot = 30;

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
        await stores.Items.SaveAsync(Ore, new ItemDefinition { Name = "Ore".PadRight(20), Type = (byte)ItemType.None, Stackable = 1 });
        await stores.Items.SaveAsync(Bar, new ItemDefinition { Name = "Bar".PadRight(20), Type = (byte)ItemType.None });
        await stores.Items.SaveAsync(Whistle, new ItemDefinition { Name = "Whistle".PadRight(20), Type = (byte)ItemType.Pet, Data1 = Wolf });

        // Two ore make a bar at a smithing station (tile Data1 = 4).
        await stores.Recipes.SaveAsync(SmeltBar, new RecipeDefinition
        {
            Name = "Smelt Bar", Type = 4, ItemId = Ore, ItemCount = 2, TileRecipe = 1, ResultItem = Bar, ResultCount = 1, Exp = 10,
        });
        await stores.Pets.SaveAsync(Wolf, new PetDefinition { Name = "Wolf".PadRight(20), Sprite = 3, Health = 50, Mana = 10, Level = 5, StatType = 1, Range = 3 });

        // Map 77: the anvil is just above the start tile (14, 9).
        var town = new MapDefinition { Name = "Town".PadRight(20) };
        town.Tiles[14, 8].Type = (byte)TileType.Craft;
        town.Tiles[14, 8].Data1 = 4;
        await stores.Maps.SaveAsync(77, town);
        await stores.Maps.SaveAsync(78, new MapDefinition { Name = "Field".PadRight(20) });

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

    private Task<T> OnLoop<T>(Func<ClientSession, T> action)
    {
        var loop = _server.Services.GetRequiredService<GameLoop>();
        var sessions = _server.Services.GetRequiredService<ClientSessions>();
        return loop.InvokeAsync(() => action(sessions.Playing.Single()));
    }

    private async Task<T> EventuallyOnLoop<T>(Func<ClientSession, T> read, Func<T, bool> done)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (true)
        {
            var value = await OnLoop(read);
            if (done(value) || DateTime.UtcNow > deadline)
            {
                return value;
            }

            await Task.Delay(20);
        }
    }

    private Task GiveOre(int amount) => OnLoop(s =>
    {
        s.Character!.Inventory[OreSlot].ItemNum = Ore;
        s.Character.Inventory[OreSlot].Value = amount;
        return 0;
    });

    private static async Task DragOreOntoAnvil(TestClient client)
    {
        var drag = PacketWriter.ForMessage(ClientPacket.DragItemTile);
        drag.WriteInt32(OreSlot);
        drag.WriteInt32(14);
        drag.WriteInt32(8);
        await client.SendAsync(drag);
    }

    private static PacketWriter SelectRecipe(int recipe, int count)
    {
        var select = PacketWriter.ForMessage(ClientPacket.SelectRecipe);
        select.WriteInt32(recipe);
        select.WriteInt32(count);
        return select;
    }

    [Fact]
    public async Task CraftingAtAStationTurnsIngredientsIntoTheProduct()
    {
        using var client = await TestClient.ConnectAsync(_port);
        await CreateAndEnterAsync(client, "smith", "Smith");
        await GiveOre(4);

        await DragOreOntoAnvil(client);
        var possible = await client.ReceiveUntilAsync(ServerPacket.PossibleRecipes);
        Assert.Equal(1, possible.ReadInt32());
        Assert.Equal(SmeltBar, possible.ReadInt32());
        Assert.Equal(255, possible.ReadByte());

        // Make one bar (count 1) out of two of the four ore.
        await client.SendAsync(SelectRecipe(SmeltBar, 1));
        var update = await client.ReceiveUntilAsync(ServerPacket.PlayerInvUpdate, r => { r.ReadInt32(); return r.ReadInt32() == Bar; });
        var barSlot = update.ReadInt32();

        var (ore, bars, exp) = await OnLoop(s =>
        {
            var c = s.Character!;
            return (c.Inventory[OreSlot].Value, c.Inventory[barSlot].ItemNum, c.StatExp[(int)Stat.Smithing]);
        });
        Assert.Equal(2, ore);
        Assert.Equal(Bar, bars);
        Assert.True(exp > 0);
    }

    [Fact]
    public async Task CraftingWithoutEnoughIngredientsIsRefused()
    {
        using var client = await TestClient.ConnectAsync(_port);
        await CreateAndEnterAsync(client, "novice", "Novice");
        await GiveOre(1);

        await DragOreOntoAnvil(client);
        var possible = await client.ReceiveUntilAsync(ServerPacket.PossibleRecipes);
        Assert.Equal(1, possible.ReadInt32());
        Assert.Equal(SmeltBar, possible.ReadInt32());
        Assert.Equal(0, possible.ReadByte());

        await client.SendAsync(SelectRecipe(SmeltBar, 0));
        var refused = await client.ReceiveUntilAsync(ServerPacket.BattleMsg);
        Assert.Equal("You need 2 Ore to craft a Bar.", refused.ReadString());
        Assert.Equal(1, await OnLoop(s => s.Character!.Inventory[OreSlot].Value));
    }

    [Fact]
    public async Task PetsAreSummonedCommandedAndReleased()
    {
        using var client = await TestClient.ConnectAsync(_port);
        var slot = await CreateAndEnterAsync(client, "tamer", "Tamer");
        await OnLoop(s =>
        {
            s.Character!.Inventory[OreSlot].ItemNum = Whistle;
            s.Character.Inventory[OreSlot].Value = 1;
            return 0;
        });

        var use = PacketWriter.ForMessage(ClientPacket.UseItem);
        use.WriteInt32(OreSlot);
        await client.SendAsync(use);

        // The pet appears in the owner's player data, next to the owner.
        await client.ReceiveUntilAsync(ServerPacket.PlayerData, r => r.ReadInt32() == slot);
        var pet = await OnLoop(s => s.Character!.Pet);
        Assert.True(pet.Alive);
        Assert.Equal("Wolf", pet.Name.Trim());
        Assert.Equal(50, pet.MaxHp);
        Assert.Equal(PetService.Guard, pet.AttackBehaviour);
        Assert.Equal(1, await OnLoop(s => s.TempPetNum));

        // It wanders off the owner's tile on its own (the AI runs every half second).
        await client.ReceiveUntilAsync(ServerPacket.PetMove, r => r.ReadInt32() == slot, TimeSpan.FromSeconds(15));

        // "Do nothing" makes it follow its owner.
        var behaviour = PacketWriter.ForMessage(ClientPacket.Setbehaviour);
        behaviour.WriteInt32(PetService.DoNothing);
        await client.SendAsync(behaviour);
        var (attack, target, targetType) = await EventuallyOnLoop(
            s => (s.Character!.Pet.AttackBehaviour, s.PetTarget, s.PetTargetType),
            v => v.AttackBehaviour == PetService.DoNothing);
        Assert.Equal(PetService.DoNothing, attack);
        Assert.Equal(slot, target);
        Assert.Equal(TargetType.Player, targetType);

        // Changing map brings the pet along.
        await OnLoop(s =>
        {
            _server.Services.GetRequiredService<Orake.GameServer.Features.WorldFeature>().Warp(s, 78, 5, 5);
            return 0;
        });
        var moved = await OnLoop(s => (s.Character!.Pet.Alive, s.Character.Pet.X, s.Character.Pet.Y, s.TempPetNum));
        Assert.Equal((true, 5, 5, 1), moved);

        await client.SendAsync(PacketWriter.ForMessage(ClientPacket.ReleasePet));
        var released = await EventuallyOnLoop(s => s.Character!.Pet.Alive, alive => !alive);
        Assert.False(released);
        Assert.Equal(0, await OnLoop(s => s.TempPetNum));
    }
}
