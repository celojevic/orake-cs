using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Persistence;
using Orake.Common.Protocol;
using Orake.GameServer;
using Orake.GameServer.Networking;
using Orake.Storage.LegacyFiles;
using static Orake.Tests.GameplayTests;

namespace Orake.Tests;

/// <summary>Phase 3a end to end: picking up, equipping, dropping and consuming items.</summary>
public sealed class ItemTests : IAsyncLifetime
{
    private const int Sword = 1;
    private const int Gold = 2;
    private const int Potion = 3;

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
            StartItemCount=2
            StartItem1=1
            StartValue1=1
            StartItem2=3
            StartValue2=1
            """);

        var stores = new LegacyGameContentStores(new LegacyFileLayout(_dataDirectory));
        await stores.Items.SaveAsync(Sword, new ItemDefinition { Name = "Sword".PadRight(20), Type = (byte)ItemType.Weapon, Data2 = 10 });
        await stores.Items.SaveAsync(Gold, new ItemDefinition { Name = "Gold".PadRight(20), Type = (byte)ItemType.Currency });
        await stores.Items.SaveAsync(Potion, new ItemDefinition { Name = "Potion".PadRight(20), Type = (byte)ItemType.Consume, AddHp = 50 });

        // 100 gold lying on the start tile of map 77.
        var map = new MapDefinition { Name = "Town".PadRight(20) };
        map.Tiles[14, 9].Type = (byte)TileType.Item;
        map.Tiles[14, 9].Data1 = Gold;
        map.Tiles[14, 9].Data2 = 100;
        await stores.Maps.SaveAsync(77, map);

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
    public async Task PickUpEquipDropAndConsume()
    {
        using var client = await TestClient.ConnectAsync(_port);
        await CreateAndEnterAsync(client, "erin", "Erin");

        // Pick up the gold on the start tile.
        await client.SendAsync(PacketWriter.ForMessage(ClientPacket.MapGetItem));
        var update = await client.ReceiveUntilAsync(ServerPacket.PlayerInvUpdate, r => r.ReadInt32() > 0 && r.ReadInt32() == Gold);
        var goldSlot = update.ReadInt32();
        Assert.Equal(Gold, update.ReadInt32());
        Assert.Equal(100, update.ReadInt32());
        var cleared = await client.ReceiveUntilAsync(ServerPacket.SpawnItem);
        cleared.ReadInt32();
        cleared.ReadString();
        Assert.Equal(0, cleared.ReadInt32()); // the map slot is now empty

        // Equip the starting sword (inventory slot 1).
        var use = PacketWriter.ForMessage(ClientPacket.UseItem);
        use.WriteInt32(1);
        await client.SendAsync(use);
        var worn = await client.ReceiveUntilAsync(ServerPacket.PlayerWornEq);
        Assert.Equal(Sword, worn.ReadInt32());

        // Drop 40 gold: it appears on the map, reserved for the dropper.
        var drop = PacketWriter.ForMessage(ClientPacket.MapDropItem);
        drop.WriteInt32(40);
        drop.WriteInt32(goldSlot);
        await client.SendAsync(drop);
        var spawned = await client.ReceiveUntilAsync(ServerPacket.SpawnItem, r => r.ReadInt32() > 0 && r.ReadString() == "Erin");
        spawned.ReadInt32();
        Assert.Equal("Erin", spawned.ReadString());
        Assert.Equal(Gold, spawned.ReadInt32());
        Assert.Equal(40, spawned.ReadInt32());

        // Unequip the sword.
        var unequip = PacketWriter.ForMessage(ClientPacket.Unequip);
        unequip.WriteInt32((int)EquipmentSlot.Weapon);
        await client.SendAsync(unequip);
        var afterUnequip = await client.ReceiveUntilAsync(ServerPacket.PlayerWornEq);
        Assert.Equal(0, afterUnequip.ReadInt32());

        // Drink the potion at full health: it is consumed and HP stays at the maximum.
        var drink = PacketWriter.ForMessage(ClientPacket.UseItem);
        drink.WriteInt32(2);
        await client.SendAsync(drink);
        var emptied = await client.ReceiveUntilAsync(ServerPacket.PlayerInvUpdate, r => r.ReadInt32() == 2);
        emptied.ReadInt32();
        Assert.Equal(0, emptied.ReadInt32());

        // Logging out saves 60 gold and the sword back in the inventory.
        client.Dispose();
        var saved = await Eventually(() =>
        {
            var path = Path.Combine(_dataDirectory, "accounts", "erin.bin");
            return File.Exists(path) ? Vb6Binary.Read<Account>(File.ReadAllBytes(path)) : null;
        }, a => a is not null && a.Characters[1].Inventory.Any(s => s.ItemNum == Gold && s.Value == 60));
        Assert.Contains(saved!.Characters[1].Inventory, s => s.ItemNum == Sword);
        Assert.Equal(0, saved.Characters[1].Equipment[(int)EquipmentSlot.Weapon]);
        Assert.DoesNotContain(saved.Characters[1].Inventory, s => s.ItemNum == Potion);
    }
}
