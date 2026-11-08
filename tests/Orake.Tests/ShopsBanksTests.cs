using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Protocol;
using Orake.Common.Storage;
using Orake.Common.Text;
using Orake.GameServer;
using Orake.GameServer.Networking;
using Orake.Storage.LegacyFiles;
using static Orake.Tests.GameplayTests;

namespace Orake.Tests;

/// <summary>Phase 3d end to end: buying and selling at shops, banking, bank tabs.</summary>
public sealed class ShopsBanksTests : IAsyncLifetime
{
    private const int Gold = 1;
    private const int Sword = 2;
    private const int Arrow = 3;
    private const int Crown = 4;
    private const int Blade = 5;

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
            StartValue1=500
            StartItem2=3
            StartValue2=30
            """);

        var stores = new LegacyGameContentStores(new LegacyFileLayout(_dataDirectory));
        await stores.Items.SaveAsync(Gold, new ItemDefinition { Name = "Gold".PadRight(20), Type = (byte)ItemType.Currency });
        await stores.Items.SaveAsync(Sword, new ItemDefinition { Name = "Sword".PadRight(20), Type = (byte)ItemType.Weapon, Data2 = 10, Price = 100 });
        await stores.Items.SaveAsync(Arrow, new ItemDefinition { Name = "Arrow".PadRight(20), Type = (byte)ItemType.None, Stackable = 1, Price = 10 });
        await stores.Items.SaveAsync(Crown, new ItemDefinition { Name = "Crown".PadRight(20), Type = (byte)ItemType.None });
        await stores.Items.SaveAsync(Blade, new ItemDefinition { Name = "Blade".PadRight(20), Type = (byte)ItemType.Weapon, Data2 = 5, Random = 1, ItemLevel = 10 });

        var shop = new ShopDefinition { Name = "General".PadRight(20), BuyRate = 50 };
        shop.Trades[1].Item = Sword;
        shop.Trades[1].ItemValue = 1;
        shop.Trades[1].CostItem = Gold;
        shop.Trades[1].CostValue = 100;
        shop.Trades[2].Item = Crown;
        shop.Trades[2].ItemValue = 1;
        shop.Trades[2].CostItem = Gold;
        shop.Trades[2].CostValue = 1_000_000;
        await stores.Shops.SaveAsync(1, shop);

        // Around the start tile (14, 9): a shop to the right, a bank to the left and a member bank below.
        var map = new MapDefinition { Name = "Town".PadRight(20) };
        map.Tiles[15, 9].Type = (byte)TileType.Shop;
        map.Tiles[15, 9].Data1 = 1;
        map.Tiles[13, 9].Type = (byte)TileType.Bank;
        map.Tiles[14, 10].Type = (byte)TileType.BankMember;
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
    public async Task BuyingAndSellingAtAShop()
    {
        using var client = await TestClient.ConnectAsync(_port);
        await CreateAndEnterAsync(client, "erin", "Erin");

        await MoveAsync(client, Direction.Right, 14, 9);
        var open = await client.ReceiveUntilAsync(ServerPacket.OpenShop);
        Assert.Equal(1, open.ReadInt32());

        await client.SendAsync(Packet(ClientPacket.BuyItem, 1));
        await ExpectBattleMsgAsync(client, "Trade successful.");
        await client.ReceiveUntilAsync(ServerPacket.ResetShopAction);
        Assert.Equal(400, await CountAsync("Erin", Gold));
        Assert.Equal(1, await CountAsync("Erin", Sword));

        await client.SendAsync(Packet(ClientPacket.BuyItem, 2));
        await ExpectBattleMsgAsync(client, "You do not have enough to buy this item.");

        // Selling three swords pays 50 coins each (half of the price at a 50% buy rate).
        await WithPlayerAsync("Erin", s =>
        {
            s.Character!.Inventory[10].ItemNum = Sword;
            s.Character.Inventory[11].ItemNum = Sword;
        });
        await client.SendAsync(Packet(ClientPacket.SellItem, 10, 3));
        await ExpectBattleMsgAsync(client, "Trade successful.");
        Assert.Equal(550, await CountAsync("Erin", Gold));
        Assert.Equal(0, await CountAsync("Erin", Sword));

        // Ten arrows at 5 coins each.
        await client.SendAsync(Packet(ClientPacket.SellItem, 2, 10));
        await ExpectBattleMsgAsync(client, "Trade successful.");
        Assert.Equal(600, await CountAsync("Erin", Gold));
        Assert.Equal(20, await CountAsync("Erin", Arrow));

        await client.SendAsync(Packet(ClientPacket.SellItem, 1, 10));
        await ExpectBattleMsgAsync(client, "You can't sell coins.");
        await client.SendAsync(Packet(ClientPacket.SellItem, 2, 10001));
        var tooMany = await client.ReceiveUntilAsync(ServerPacket.PlayerMsg);
        Assert.Equal("You can only sell 10,000 items at a time.", tooMany.ReadString());

        // Gold that would pass the limit is refused.
        await WithPlayerAsync("Erin", s => s.Character!.Inventory[1].Value = int.MaxValue - 10);
        await client.SendAsync(Packet(ClientPacket.SellItem, 2, 10));
        var limit = await client.ReceiveUntilAsync(ServerPacket.PlayerMsg);
        Assert.Equal("The amount you are selling exceeds the gold limit!", limit.ReadString());
        Assert.Equal(20, await CountAsync("Erin", Arrow));

        await client.SendAsync(PacketWriter.ForMessage(ClientPacket.CloseShop));
        await UntilAsync(() => WithPlayerAsync("Erin", s => s.InShop == 0));
    }

    [Fact]
    public async Task BuyingWithAFullInventoryIsRefused()
    {
        using var client = await TestClient.ConnectAsync(_port);
        await CreateAndEnterAsync(client, "finn", "Finn");
        await WithPlayerAsync("Finn", s =>
        {
            for (var i = 2; i <= GameConstants.MaxPlayerInventory; i++)
            {
                s.Character!.Inventory[i].ItemNum = Crown;
                s.Character.Inventory[i].Value = 1;
            }
        });

        await MoveAsync(client, Direction.Right, 14, 9);
        await client.ReceiveUntilAsync(ServerPacket.OpenShop);
        await client.SendAsync(Packet(ClientPacket.BuyItem, 1));
        await ExpectBattleMsgAsync(client, "Your inventory is full.");
        await client.ReceiveUntilAsync(ServerPacket.ResetShopAction);
        Assert.Equal(500, await CountAsync("Finn", Gold));
    }

    [Fact]
    public async Task DepositingAndWithdrawing()
    {
        using var client = await TestClient.ConnectAsync(_port);
        await CreateAndEnterAsync(client, "gwen", "Gwen");

        await MoveAsync(client, Direction.Left, 14, 9);
        var opened = ReadBank(await client.ReceiveUntilAsync(ServerPacket.Bank));
        Assert.Equal(1, opened.Tab);

        // A stackable deposit.
        await client.SendAsync(Packet(ClientPacket.DepositItem, 2, 10, 0));
        var bank = ReadBank(await client.ReceiveUntilAsync(ServerPacket.Bank));
        Assert.Equal((Arrow, 10), bank.Slots[1]);
        Assert.Equal(20, await CountAsync("Gwen", Arrow));

        // Asking for three swords deposits all three into one bank slot.
        await WithPlayerAsync("Gwen", s =>
        {
            for (var i = 3; i <= 5; i++)
            {
                s.Character!.Inventory[i].ItemNum = Sword;
                s.Character.Inventory[i].Value = 1;
            }
        });
        await client.SendAsync(Packet(ClientPacket.DepositItem, 3, 3, 0));
        bank = ReadBank(await client.ReceiveUntilAsync(ServerPacket.Bank));
        Assert.Equal((Sword, 3), bank.Slots[2]);
        Assert.Equal(0, await CountAsync("Gwen", Sword));

        await client.SendAsync(Packet(ClientPacket.WithdrawItem, 2, 2, 0));
        bank = ReadBank(await client.ReceiveUntilAsync(ServerPacket.Bank));
        Assert.Equal((Sword, 1), bank.Slots[2]);
        Assert.Equal(2, await CountAsync("Gwen", Sword));

        // Withdrawing more than the stack holds takes the whole stack.
        await client.SendAsync(Packet(ClientPacket.WithdrawItem, 1, 100, 0));
        bank = ReadBank(await client.ReceiveUntilAsync(ServerPacket.Bank));
        Assert.Equal((0, 0), bank.Slots[1]);
        Assert.Equal(30, await CountAsync("Gwen", Arrow));

        await client.SendAsync(Packet(ClientPacket.ChangeBankSlots, 2, 5));
        bank = ReadBank(await client.ReceiveUntilAsync(ServerPacket.Bank));
        Assert.Equal((Sword, 1), bank.Slots[5]);
        Assert.Equal((0, 0), bank.Slots[2]);

        // Closing the bank saves it.
        await client.SendAsync(PacketWriter.ForMessage(ClientPacket.CloseBank));
        var accounts = _server.Services.GetRequiredService<IAccountStore>();
        await UntilAsync(async () => (await accounts.LoadBanksAsync("gwen")).Tabs[1].Items[5].ItemNum == Sword);
        await UntilAsync(() => WithPlayerAsync("Gwen", s => !s.InBank));
    }

    [Fact]
    public async Task RandomItemsKeepTheirStatsInTheBank()
    {
        using var client = await TestClient.ConnectAsync(_port);
        await CreateAndEnterAsync(client, "hugo", "Hugo");
        await WithPlayerAsync("Hugo", s =>
        {
            for (var i = 3; i <= 4; i++)
            {
                s.Character!.Inventory[i].ItemNum = Blade;
                s.Character.Inventory[i].Value = 1;
                s.Character.RandomInventory[i].Prefix = VbString.ToFixed(i == 3 ? "Epic " : "Rare ", GameConstants.NameLength);
                s.Character.RandomInventory[i].Damage = i * 10;
            }
        });

        await MoveAsync(client, Direction.Left, 14, 9);
        await client.ReceiveUntilAsync(ServerPacket.Bank);

        await client.SendAsync(Packet(ClientPacket.DepositItem, 3, 2, 0));
        var bank = ReadBank(await client.ReceiveUntilAsync(ServerPacket.Bank));
        Assert.Equal((Blade, 1), bank.Slots[1]);
        Assert.Equal((Blade, 1), bank.Slots[2]);
        Assert.Equal("Epic", bank.Prefixes[1]);
        Assert.Equal("Rare", bank.Prefixes[2]);

        await client.SendAsync(Packet(ClientPacket.WithdrawItem, 2, 5, 0));
        await client.ReceiveUntilAsync(ServerPacket.Bank);
        var damage = await WithPlayerAsync("Hugo", s =>
        {
            var slot = Array.FindIndex(s.Character!.Inventory, 1, i => i.ItemNum == Blade);
            return s.Character.RandomInventory[slot].Damage;
        });
        Assert.Equal(40, damage);
    }

    [Fact]
    public async Task SwitchingBankTabs()
    {
        using var client = await TestClient.ConnectAsync(_port);
        await CreateAndEnterAsync(client, "ivy", "Ivy");

        await MoveAsync(client, Direction.Left, 14, 9);
        await client.ReceiveUntilAsync(ServerPacket.Bank);
        await client.SendAsync(Packet(ClientPacket.DepositItem, 2, 5, 0));
        await client.ReceiveUntilAsync(ServerPacket.Bank);

        // Tab 1 switches to tab 3, which is empty, and back.
        await client.SendAsync(SwitchTab(1));
        var bank = ReadBank(await client.ReceiveUntilAsync(ServerPacket.Bank));
        Assert.Equal(3, bank.Tab);
        Assert.Equal((0, 0), bank.Slots[1]);
        await client.SendAsync(Packet(ClientPacket.DepositItem, 2, 7, 0));
        bank = ReadBank(await client.ReceiveUntilAsync(ServerPacket.Bank));
        Assert.Equal((Arrow, 7), bank.Slots[1]);

        // The regular bank can't open the member tabs.
        await client.SendAsync(SwitchTab(2));
        await client.SendAsync(SwitchTab(3));
        bank = ReadBank(await client.ReceiveUntilAsync(ServerPacket.Bank));
        Assert.Equal(1, bank.Tab);
        Assert.Equal((Arrow, 5), bank.Slots[1]);

        // At the member bank, only members get the second member tab.
        await MoveAsync(client, Direction.Right, 13, 9);
        await MoveAsync(client, Direction.Down, 14, 9);
        bank = ReadBank(await client.ReceiveUntilAsync(ServerPacket.Bank));
        Assert.Equal(2, bank.Tab);
        await client.SendAsync(SwitchTab(2));
        Assert.Equal(2, ReadBank(await client.ReceiveUntilAsync(ServerPacket.Bank)).Tab);

        await WithPlayerAsync("Ivy", s => s.Account!.IsMember = 1);
        await client.SendAsync(SwitchTab(2));
        Assert.Equal(4, ReadBank(await client.ReceiveUntilAsync(ServerPacket.Bank)).Tab);
    }

    private static async Task UntilAsync(Func<Task<bool>> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!await condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "Condition was not met within 5 seconds.");
            await Task.Delay(25);
        }
    }

    private static PacketWriter Packet(ClientPacket id, params int[] values)
    {
        var p = PacketWriter.ForMessage(id);
        foreach (var value in values)
        {
            p.WriteInt32(value);
        }

        return p;
    }

    private static PacketWriter SwitchTab(byte tab)
    {
        var p = PacketWriter.ForMessage(ClientPacket.SwitchBankTab);
        p.WriteByte(tab);
        return p;
    }

    private static async Task MoveAsync(TestClient client, Direction dir, byte x, byte y)
    {
        var p = PacketWriter.ForMessage(ClientPacket.PlayerMove);
        p.WriteByte((byte)dir);
        p.WriteByte(1);
        p.WriteByte(x);
        p.WriteByte(y);
        await client.SendAsync(p);
    }

    private static async Task ExpectBattleMsgAsync(TestClient client, string text)
    {
        var message = await client.ReceiveUntilAsync(ServerPacket.BattleMsg);
        Assert.Equal(text, message.ReadString());
    }

    private Task<T> WithPlayerAsync<T>(string name, Func<ClientSession, T> action)
    {
        var sessions = _server.Services.GetRequiredService<ClientSessions>();
        return _server.Services.GetRequiredService<GameLoop>().InvokeAsync(() => action(sessions.Playing.Single(s => s.Name == name)));
    }

    private Task WithPlayerAsync(string name, Action<ClientSession> action) => WithPlayerAsync(name, s =>
    {
        action(s);
        return 0;
    });

    private Task<int> CountAsync(string name, int itemNum) => WithPlayerAsync(name, s =>
        s.Character!.Inventory.Skip(1).Where(i => i.ItemNum == itemNum).Sum(i => i.Value == 0 ? 1 : i.Value));

    private static (int Tab, (int Num, int Value)[] Slots, string[] Prefixes) ReadBank(Received packet)
    {
        var tab = packet.ReadByte();
        var slots = new (int, int)[GameConstants.MaxBank + 1];
        var prefixes = new string[GameConstants.MaxBank + 1];
        for (var i = 1; i <= GameConstants.MaxBank; i++)
        {
            slots[i] = (packet.ReadInt32(), packet.ReadInt32());
            prefixes[i] = packet.ReadString().Trim();
            packet.ReadString();
            for (var s = 0; s < GameConstants.StatCount + 3; s++)
            {
                packet.ReadInt32();
            }
        }

        return (tab, slots, prefixes);
    }
}
