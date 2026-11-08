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

/// <summary>Phase 3d end to end: trading between players and parties.</summary>
public sealed class TradePartyTests : IAsyncLifetime
{
    private const int Gold = 1;
    private const int Sword = 2;
    private const int Bone = 3;
    private const int Rat = 1;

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
        await stores.Items.SaveAsync(Gold, new ItemDefinition { Name = "Gold".PadRight(20), Type = (byte)ItemType.Currency, Price = 1 });
        await stores.Items.SaveAsync(Sword, new ItemDefinition { Name = "Sword".PadRight(20), Type = (byte)ItemType.None, Price = 50 });
        await stores.Items.SaveAsync(Bone, new ItemDefinition { Name = "Bone".PadRight(20), Type = (byte)ItemType.None });

        var rat = new NpcDefinition { Name = "Rat".PadRight(20), Hp = 1, Behaviour = (byte)NpcBehaviour.AttackWhenAttacked, Level = 1, SpawnSecs = 3600 };
        rat.DropItem[1] = Bone;
        rat.DropItemValue[1] = 1;
        rat.DropChance[1] = 1;
        await stores.Npcs.SaveAsync(Rat, rat);

        var town = new MapDefinition { Name = "Town".PadRight(20) };
        town.Npcs[1] = Rat;
        town.Tiles[14, 10].Type = (byte)TileType.NpcSpawn;
        // Wall the NPC in so its random wandering can't take it out of reach.
        town.Tiles[13, 10].Type = (byte)TileType.Blocked;
        town.Tiles[15, 10].Type = (byte)TileType.Blocked;
        town.Tiles[14, 11].Type = (byte)TileType.Blocked;
        town.Tiles[14, 10].Data1 = 1;
        await stores.Maps.SaveAsync(77, town);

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

    private Task<T> OnLoop<T>(Func<ClientSessions, T> action)
    {
        var sessions = _server.Services.GetRequiredService<ClientSessions>();
        return _server.Services.GetRequiredService<GameLoop>().InvokeAsync(() => action(sessions));
    }

    private Task Target(string from, string to) => OnLoop(s =>
    {
        var source = s.Playing.Single(p => p.Name == from);
        source.Target = s.Playing.Single(p => p.Name == to).Slot;
        source.TargetType = TargetType.Player;
        return 0;
    });

    private static Task Send(TestClient client, ClientPacket id, params int[] values)
    {
        var p = PacketWriter.ForMessage(id);
        foreach (var v in values)
        {
            p.WriteInt32(v);
        }

        return client.SendAsync(p);
    }

    private static Task<Received> Message(TestClient client, ServerPacket id, string text) =>
        client.ReceiveUntilAsync(id, r => r.ReadString() == text);

    /// <summary>Alice asks Bob to trade and Bob accepts; returns once both trade windows are open.</summary>
    private async Task OpenTradeAsync(TestClient alice, TestClient bob)
    {
        await Target("Alice", "Bob");
        await Send(alice, ClientPacket.TradeRequest);
        var request = await bob.ReceiveUntilAsync(ServerPacket.TradeRequest);
        Assert.Equal("Alice", request.ReadString());

        await Send(bob, ClientPacket.AcceptTradeRequest);
        foreach (var client in new[] { alice, bob })
        {
            var trade = await client.ReceiveUntilAsync(ServerPacket.Trade);
            trade.ReadInt32();
            Assert.Equal(client == alice ? "Bob" : "Alice", trade.ReadString());
        }
    }

    private async Task<(TestClient Alice, TestClient Bob)> TwoPlayersAsync()
    {
        var alice = await TestClient.ConnectAsync(_port);
        await CreateAndEnterAsync(alice, "alice", "Alice");
        var bob = await TestClient.ConnectAsync(_port);
        await CreateAndEnterAsync(bob, "bob", "Bob");
        return (alice, bob);
    }

    [Fact]
    public async Task PlayersSwapItemsAndCurrency()
    {
        var (alice, bob) = await TwoPlayersAsync();
        using var _ = alice;
        using var __ = bob;
        await OnLoop(s =>
        {
            var a = s.Playing.Single(p => p.Name == "Alice").Character!;
            a.Inventory[3].ItemNum = Sword;
            a.Inventory[3].Value = 1;
            a.RandomInventory[3].Prefix = VbString.ToFixed("Sharp", GameConstants.NameLength);
            a.RandomInventory[3].Damage = 7;
            var b = s.Playing.Single(p => p.Name == "Bob").Character!;
            b.Inventory[1].ItemNum = Gold;
            b.Inventory[1].Value = 500;
            return 0;
        });

        await OpenTradeAsync(alice, bob);

        await Send(alice, ClientPacket.TradeItem, 3, 1);
        var offer = await bob.ReceiveUntilAsync(ServerPacket.TradeUpdate, r => r.ReadByte() == 1 && r.ReadInt32() == Sword);
        offer.ReadByte();
        Assert.Equal(Sword, offer.ReadInt32());
        Assert.Equal(1, offer.ReadInt32());
        Assert.Equal("Sharp", VbString.Trim(offer.ReadString()));
        offer.ReadString();
        Assert.Equal(7, offer.ReadInt32());

        await Send(bob, ClientPacket.TradeItem, 1, 150);
        await Send(bob, ClientPacket.TradeItem, 1, 50); // adds to the same offer
        await alice.ReceiveUntilAsync(ServerPacket.TradeUpdate, r => r.ReadByte() == 1 && r.ReadInt32() == Gold && r.ReadInt32() == 200);

        await Send(alice, ClientPacket.AcceptTrade);
        var waiting = await alice.ReceiveUntilAsync(ServerPacket.TradeStatus);
        Assert.Equal(2, waiting.ReadByte());
        await Send(bob, ClientPacket.AcceptTrade);

        await Message(alice, ServerPacket.BattleMsg, "Trade completed.");
        await alice.ReceiveUntilAsync(ServerPacket.CloseTrade);
        await bob.ReceiveUntilAsync(ServerPacket.CloseTrade);

        var result = await OnLoop(s =>
        {
            var a = s.Playing.Single(p => p.Name == "Alice");
            var b = s.Playing.Single(p => p.Name == "Bob");
            var bobSword = Array.FindIndex(b.Character!.Inventory, 1, i => i.ItemNum == Sword);
            return (
                AliceGold: a.Character!.Inventory.Skip(1).Where(i => i.ItemNum == Gold).Sum(i => i.Value),
                AliceSword: a.Character.Inventory.Skip(1).Any(i => i.ItemNum == Sword),
                AliceRandomCleared: VbString.Trim(a.Character.RandomInventory[3].Prefix).Length == 0,
                BobGold: b.Character.Inventory[1].Value,
                BobPrefix: bobSword > 0 ? VbString.Trim(b.Character.RandomInventory[bobSword].Prefix) : null,
                InTrade: a.InTrade + b.InTrade);
        });
        Assert.Equal(200, result.AliceGold);
        Assert.False(result.AliceSword);
        Assert.True(result.AliceRandomCleared);
        Assert.Equal(300, result.BobGold);
        Assert.Equal("Sharp", result.BobPrefix);
        Assert.Equal(0, result.InTrade);
    }

    [Fact]
    public async Task DecliningRequestsAndTradesLeavesInventoriesAlone()
    {
        var (alice, bob) = await TwoPlayersAsync();
        using var _ = alice;
        using var __ = bob;
        await Target("Alice", "Bob");
        await Send(alice, ClientPacket.TradeRequest);
        await bob.ReceiveUntilAsync(ServerPacket.TradeRequest);
        await Send(bob, ClientPacket.DeclineTradeRequest);
        await Message(alice, ServerPacket.BattleMsg, "Bob has declined your trade request.");

        await OnLoop(s => s.Playing.Single(p => p.Name == "Bob").Character!.Inventory[1] = new InventorySlot { ItemNum = Gold, Value = 10 });
        await OpenTradeAsync(alice, bob);
        await Send(bob, ClientPacket.TradeItem, 1, 10);
        await alice.ReceiveUntilAsync(ServerPacket.TradeUpdate, r => r.ReadByte() == 1 && r.ReadInt32() == Gold);
        await Send(bob, ClientPacket.DeclineTrade);
        await Message(alice, ServerPacket.BattleMsg, "Bob has declined the trade.");
        await alice.ReceiveUntilAsync(ServerPacket.CloseTrade);

        var state = await OnLoop(s => (
            BobGold: s.Playing.Single(p => p.Name == "Bob").Character!.Inventory[1].Value,
            InTrade: s.Playing.Sum(p => p.InTrade)));
        Assert.Equal(10, state.BobGold);
        Assert.Equal(0, state.InTrade);
    }

    [Fact]
    public async Task AStackThatShrankAfterBeingOfferedIsNotPaidOut()
    {
        var (alice, bob) = await TwoPlayersAsync();
        using var _ = alice;
        using var __ = bob;
        await OnLoop(s => s.Playing.Single(p => p.Name == "Alice").Character!.Inventory[1] = new InventorySlot { ItemNum = Gold, Value = 100 });
        await OpenTradeAsync(alice, bob);
        await Send(alice, ClientPacket.TradeItem, 1, 100);
        await bob.ReceiveUntilAsync(ServerPacket.TradeUpdate, r => r.ReadByte() == 1 && r.ReadInt32() == Gold);

        // Something outside the trade (e.g. the bank) takes most of the stack.
        await OnLoop(s => s.Playing.Single(p => p.Name == "Alice").Character!.Inventory[1].Value = 10);
        await Send(alice, ClientPacket.AcceptTrade);
        await alice.ReceiveUntilAsync(ServerPacket.TradeStatus);
        await Send(bob, ClientPacket.AcceptTrade);
        await Message(bob, ServerPacket.BattleMsg, "Alice's trade offer has changed.");

        var state = await OnLoop(s => (
            AliceGold: s.Playing.Single(p => p.Name == "Alice").Character!.Inventory[1].Value,
            BobGold: s.Playing.Single(p => p.Name == "Bob").Character!.Inventory.Skip(1).Where(i => i.ItemNum == Gold).Sum(i => i.Value),
            StillTrading: s.Playing.All(p => p.InTrade > 0),
            Offered: s.Playing.Single(p => p.Name == "Alice").TradeOffers[1].Slot));
        Assert.Equal(10, state.AliceGold);
        Assert.Equal(0, state.BobGold);
        Assert.True(state.StillTrading);
        Assert.Equal(0, state.Offered);
    }

    [Fact]
    public async Task PartiesFormChatShareLootAndDisband()
    {
        var (alice, bob) = await TwoPlayersAsync();
        using var _ = alice;
        using var __ = bob;
        await Target("Alice", "Bob");
        await Send(alice, ClientPacket.PartyRequest);
        var invite = await bob.ReceiveUntilAsync(ServerPacket.PartyInvite);
        Assert.Equal("Alice", invite.ReadString());
        await Message(alice, ServerPacket.BattleMsg, "Invitation sent.");

        await Send(bob, ClientPacket.AcceptParty);
        var update = await alice.ReceiveUntilAsync(ServerPacket.PartyUpdate);
        Assert.Equal(1, update.ReadByte());
        var leader = update.ReadInt32();
        Assert.Equal(leader, update.ReadInt32());
        Assert.NotEqual(0, update.ReadInt32());
        await alice.ReceiveUntilAsync(ServerPacket.PartyVitals);
        await Message(bob, ServerPacket.PlayerMsg, "Party created.");
        await Message(bob, ServerPacket.PlayerMsg, "Bob has joined the party.");

        var chat = PacketWriter.ForMessage(ClientPacket.PartyChatMsg);
        chat.WriteString("hello team");
        await alice.SendAsync(chat);
        await Message(bob, ServerPacket.PlayerMsg, "[Party] Alice: hello team");

        // Alice kills the rat below the start tile; the drop goes to a random member and is announced.
        var face = PacketWriter.ForMessage(ClientPacket.PlayerDir);
        face.WriteByte((byte)Direction.Down);
        await alice.SendAsync(face);
        var attack = PacketWriter.ForMessage(ClientPacket.Attack);
        attack.WriteByte(0);
        await alice.SendAsync(attack);
        await bob.ReceiveUntilAsync(ServerPacket.PlayerMsg, r => r.ReadString() is "Alice Won Bone!" or "Bob Won Bone!");

        await Send(bob, ClientPacket.PartyLeave);
        await Message(alice, ServerPacket.PlayerMsg, "Party disbanded.");
        var cleared = await alice.ReceiveUntilAsync(ServerPacket.PartyUpdate);
        Assert.Equal(0, cleared.ReadByte());
        Assert.Equal(0, await OnLoop(s => s.Playing.Sum(p => p.InParty)));
    }

    [Fact]
    public async Task PartyRefusalsAndLeavingTheGame()
    {
        var (alice, bob) = await TwoPlayersAsync();
        using var _ = alice;
        var carolClient = await TestClient.ConnectAsync(_port);
        await CreateAndEnterAsync(carolClient, "carol", "Carol");

        // Bob declines, then accepts a second invitation.
        await Target("Alice", "Bob");
        await Send(alice, ClientPacket.PartyRequest);
        await bob.ReceiveUntilAsync(ServerPacket.PartyInvite);
        await Send(bob, ClientPacket.DeclineParty);
        await Message(alice, ServerPacket.BattleMsg, "Bob has declined to join the party.");
        await Send(alice, ClientPacket.PartyRequest);
        await bob.ReceiveUntilAsync(ServerPacket.PartyInvite);
        await Send(bob, ClientPacket.AcceptParty);
        await alice.ReceiveUntilAsync(ServerPacket.PartyUpdate);

        // Only the leader can invite; Bob is not the leader.
        await Target("Bob", "Carol");
        await Send(bob, ClientPacket.PartyRequest);
        await Message(bob, ServerPacket.BattleMsg, "You are not the party leader.");

        // Carol joins; when Bob logs out, Alice and Carol stay in the party.
        await Target("Alice", "Carol");
        await Send(alice, ClientPacket.PartyRequest);
        await carolClient.ReceiveUntilAsync(ServerPacket.PartyInvite);
        await Send(carolClient, ClientPacket.AcceptParty);
        await Message(alice, ServerPacket.PlayerMsg, "Carol has joined the party.");

        bob.Dispose();
        await Message(alice, ServerPacket.PlayerMsg, "Bob left the party.");
        var update = await alice.ReceiveUntilAsync(ServerPacket.PartyUpdate);
        Assert.Equal(1, update.ReadByte());
        update.ReadInt32();
        update.ReadInt32();
        update.ReadInt32();
        for (var i = 3; i <= GameConstants.MaxPartyMembers; i++)
        {
            Assert.Equal(0, update.ReadInt32());
        }

        Assert.Equal(2, update.ReadInt32());
        carolClient.Dispose();
    }
}
