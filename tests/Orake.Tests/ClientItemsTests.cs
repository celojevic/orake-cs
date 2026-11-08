using Microsoft.Extensions.DependencyInjection;
using Orake.Client.Core;
using Orake.Client.Core.State;
using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Protocol;
using Orake.GameServer;
using Orake.GameServer.Networking;
using Orake.Storage.LegacyFiles;

namespace Orake.Tests;

/// <summary>
/// The client core's item, shop, bank, trade, market and crafting features against a real game server. The client's
/// packet layouts come from the VB6 client source, the server's from the VB6 server source.
/// </summary>
public sealed class ClientItemsTests : IAsyncLifetime
{
    private const int Gold = 1;
    private const int Sword = 2;
    private const int Arrow = 3;
    private const int Bread = 4;

    private readonly ClientTestServer _server = new();

    public async Task InitializeAsync()
    {
        // Content goes in before the server starts; StartAsync then writes classes.ini, which we replace with one
        // that has starting items: 500 gold (slot 1), a sword (slot 2) and 30 arrows (slot 3).
        Directory.CreateDirectory(_server.DataDirectory);
        var stores = new LegacyGameContentStores(new LegacyFileLayout(_server.DataDirectory));
        await stores.Items.SaveAsync(Gold, new ItemDefinition { Name = "Gold".PadRight(20), Type = (byte)ItemType.Currency });
        await stores.Items.SaveAsync(Sword, new ItemDefinition { Name = "Sword".PadRight(20), Type = (byte)ItemType.Weapon, Data2 = 10, Price = 100 });
        await stores.Items.SaveAsync(Arrow, new ItemDefinition { Name = "Arrow".PadRight(20), Stackable = 1, Price = 10 });
        await stores.Items.SaveAsync(Bread, new ItemDefinition { Name = "Bread".PadRight(20), Type = (byte)ItemType.Consume });

        var shop = new ShopDefinition { Name = "General".PadRight(20), BuyRate = 50 };
        shop.Trades[1].Item = Sword;
        shop.Trades[1].ItemValue = 1;
        shop.Trades[1].CostItem = Gold;
        shop.Trades[1].CostValue = 100;
        await stores.Shops.SaveAsync(1, shop);

        await stores.Recipes.SaveAsync(1, new RecipeDefinition
        {
            Name = "Bake bread", Type = 2, ItemId = Arrow, ItemCount = 3, ResultItem = Bread, ResultCount = 2, Exp = 15, LevelReq = 4,
        });

        // Around the start tile (14, 9) of map 77: a shop to the right and a bank to the left.
        var map = new MapDefinition { Name = "Town".PadRight(20) };
        map.Tiles[15, 9].Type = (byte)TileType.Shop;
        map.Tiles[15, 9].Data1 = 1;
        map.Tiles[13, 9].Type = (byte)TileType.Bank;
        await stores.Maps.SaveAsync(77, map);
        await stores.Maps.SaveAsync(78, new MapDefinition { Name = "Field".PadRight(20) });

        await _server.StartAsync(directory => File.WriteAllText(Path.Combine(directory, "classes.ini"), """
            [CLASS1]
            Name=Warrior
            MaleSprite=7,8
            FemaleSprite=9
            Attack=5
            Endurance=5
            StartItemCount=3
            StartItem1=1
            StartValue1=500
            StartItem2=2
            StartValue2=1
            StartItem3=3
            StartValue3=30
            """));
    }

    public Task DisposeAsync() => _server.DisposeAsync().AsTask();

    [Fact]
    public async Task ContentInventoryAndMapItemsArriveOnEnteringTheGame()
    {
        using var alice = await _server.ConnectAsync();
        await ClientTestServer.CreateAndEnterAsync(alice, "alice", "Hero");
        var items = alice.State.Items;
        await alice.WaitUntilAsync(() => items.HasRecipe[1]);

        // Item and shop definitions arrive as raw VB6 memory records.
        Assert.Equal("Sword", items.Definitions[Sword].Name.Trim());
        Assert.Equal((byte)ItemType.Weapon, items.Definitions[Sword].Type);
        Assert.Equal(10, items.Definitions[Sword].Data2);
        Assert.Equal(100, items.Definitions[Sword].Price);
        Assert.Equal((byte)ItemType.Currency, items.Definitions[Gold].Type);
        Assert.Equal(1, items.Definitions[Arrow].Stackable);
        Assert.Equal("General", items.Shops[1].Name.Trim());
        Assert.Equal(50, items.Shops[1].BuyRate);
        Assert.Equal((Sword, 1, Gold, 100), (items.Shops[1].Trades[1].Item, items.Shops[1].Trades[1].ItemValue, items.Shops[1].Trades[1].CostItem, items.Shops[1].Trades[1].CostValue));

        var recipe = items.Recipes[1];
        Assert.Equal("Bake bread", recipe.Name);
        Assert.Equal((2, Arrow, 3, Bread, 2, 15, 4), ((int)recipe.Type, recipe.ItemId, recipe.ItemCount, recipe.ResultItem, recipe.ResultCount, recipe.Exp, recipe.LevelReq));
        Assert.False(items.HasRecipe[2]);

        // The starting inventory, no equipment, an empty map and an empty market.
        Assert.Equal((Gold, 500), Slot(alice, 1));
        Assert.Equal(Sword, items.Inventory[2].ItemNum);
        Assert.Equal((Arrow, 30), Slot(alice, 3));
        Assert.Equal(0, items.Inventory[4].ItemNum);
        Assert.Equal(0, items.EquipmentOf(alice.State.MyIndex, EquipmentSlot.Weapon));
        Assert.All(items.MapItems.Skip(1), i => Assert.True(i.IsEmpty));
        Assert.Empty(alice.State.Economy.ListedMarketSlots());
    }

    [Fact]
    public async Task EquippingDroppingAndPickingUpItems()
    {
        using var alice = await _server.ConnectAsync();
        await ClientTestServer.CreateAndEnterAsync(alice, "alice", "Hero");
        using var bob = await _server.ConnectAsync();
        await ClientTestServer.CreateAndEnterAsync(bob, "bob", "Bobby");
        var aliceIndex = alice.State.MyIndex;
        var items = alice.State.Items;
        var inventoryChanges = 0;
        alice.Items.InventoryChanged += () => inventoryChanges++;

        // Equip the sword: it leaves the inventory, and Bob sees Alice wield it.
        alice.Items.SendUseItem(2);
        await alice.WaitUntilAsync(() => items.EquipmentOf(aliceIndex, EquipmentSlot.Weapon) == Sword && items.Inventory[2].ItemNum == 0);
        await bob.WaitUntilAsync(() => bob.State.Items.EquipmentOf(aliceIndex, EquipmentSlot.Weapon) == Sword);
        Assert.True(inventoryChanges > 0);

        // Drop 40 gold on her tile: it lies there, reserved for her, and both see it.
        var me = alice.State.Me!;
        alice.Items.SendDropItem(1, 40);
        await alice.WaitUntilAsync(() => CountOf(alice, Gold) == 460 && FindMapItem(alice, Gold) is not null);
        var dropped = FindMapItem(alice, Gold)!;
        Assert.Equal(("Hero", 40, me.X, me.Y), (dropped.PlayerName, dropped.Value, dropped.X, dropped.Y));
        await bob.WaitUntilAsync(() => FindMapItem(bob, Gold) is { Value: 40 });

        // Out-of-range amounts of a stack aren't sent at all (VB6 SendDropItem).
        alice.Items.SendDropItem(1, 461);
        alice.Items.SendDropItem(1, 0);

        // Pick it up again.
        alice.Items.SendMapGetItem();
        await alice.WaitUntilAsync(() => CountOf(alice, Gold) == 500 && FindMapItem(alice, Gold) is null);
        await bob.WaitUntilAsync(() => FindMapItem(bob, Gold) is null);

        // Take the sword off.
        alice.Items.SendUnequip(EquipmentSlot.Weapon);
        await alice.WaitUntilAsync(() => items.EquipmentOf(aliceIndex, EquipmentSlot.Weapon) == 0 && CountOf(alice, Sword) == 1);
        await bob.WaitUntilAsync(() => bob.State.Items.EquipmentOf(aliceIndex, EquipmentSlot.Weapon) == 0);

        // Move it to the last slot.
        var swordSlot = Array.FindIndex(items.Inventory, 1, s => s.ItemNum == Sword);
        alice.Items.SendChangeInvSlots(swordSlot, GameConstants.MaxPlayerInventory);
        await alice.WaitUntilAsync(() => items.Inventory[GameConstants.MaxPlayerInventory].ItemNum == Sword && items.Inventory[swordSlot].ItemNum == 0);
    }

    [Fact]
    public async Task BuyingAndSellingAtAShop()
    {
        using var alice = await _server.ConnectAsync();
        await ClientTestServer.CreateAndEnterAsync(alice, "alice", "Hero");
        var opened = 0;
        var resets = 0;
        alice.ShopBank.ShopOpened += shop => opened = shop;
        alice.ShopBank.ShopActionReset += () => resets++;

        alice.World.Move(Direction.Right);
        await alice.WaitUntilAsync(() => opened == 1);
        Assert.Equal(1, alice.State.Economy.InShop);

        // Dropping is refused by the client while a shop is open.
        alice.Items.SendDropItem(1, 10);

        alice.State.Economy.ShopAction = 1;
        alice.ShopBank.SendBuyItem(1);
        await alice.WaitUntilAsync(() => resets == 1 && CountOf(alice, Sword) == 2 && CountOf(alice, Gold) == 400);
        Assert.Equal(0, alice.State.Economy.ShopAction);

        // A sword sells for 50 (half its price at a 50% buy rate).
        alice.ShopBank.SendSellItem(2, 1);
        await alice.WaitUntilAsync(() => resets == 2 && CountOf(alice, Sword) == 1 && CountOf(alice, Gold) == 450);
        Assert.Equal(30, CountOf(alice, Arrow));

        alice.ShopBank.SendCloseShop();
        Assert.Equal(0, alice.State.Economy.InShop);
        await UntilAsync(() => OnServerAsync("Hero", s => s.InShop == 0));
    }

    [Fact]
    public async Task DepositingAndWithdrawingAtTheBank()
    {
        using var alice = await _server.ConnectAsync();
        await ClientTestServer.CreateAndEnterAsync(alice, "alice", "Hero");
        var economy = alice.State.Economy;
        var bankUpdates = 0;
        alice.ShopBank.BankOpened += () => bankUpdates++;

        alice.World.Move(Direction.Left);
        await alice.WaitUntilAsync(() => bankUpdates == 1);
        Assert.True(economy.InBank);
        Assert.Equal(1, economy.BankTab);
        Assert.All(economy.Bank.Items.Skip(1), i => Assert.Equal(0, i.ItemNum));

        alice.ShopBank.SendDepositItem(3, 10);
        await alice.WaitUntilAsync(() => bankUpdates == 2 && CountOf(alice, Arrow) == 20);
        Assert.Equal((Arrow, 10), (economy.Bank.Items[1].ItemNum, economy.Bank.Items[1].Value));

        alice.ShopBank.SendWithdrawItem(1, 4);
        await alice.WaitUntilAsync(() => bankUpdates == 3 && CountOf(alice, Arrow) == 24);
        Assert.Equal((Arrow, 6), (economy.Bank.Items[1].ItemNum, economy.Bank.Items[1].Value));

        alice.ShopBank.SendChangeBankSlots(1, 5);
        await alice.WaitUntilAsync(() => economy.Bank.Items[5].ItemNum == Arrow && economy.Bank.Items[1].ItemNum == 0);

        // The other tab of the regular bank is tab 3, and it's empty.
        alice.ShopBank.SendSwitchBankTab();
        await alice.WaitUntilAsync(() => economy.BankTab == 3);
        Assert.Equal(0, economy.Bank.Items[5].ItemNum);

        alice.ShopBank.SendCloseBank();
        Assert.False(economy.InBank);
        await UntilAsync(() => OnServerAsync("Hero", s => !s.InBank));
    }

    [Fact]
    public async Task TwoPlayersTradeGoldForASword()
    {
        using var alice = await _server.ConnectAsync();
        await ClientTestServer.CreateAndEnterAsync(alice, "alice", "Hero");
        using var bob = await _server.ConnectAsync();
        await ClientTestServer.CreateAndEnterAsync(bob, "bob", "Bobby");
        var aliceIndex = alice.State.MyIndex;
        var bobIndex = bob.State.MyIndex;
        string? requestFrom = null;
        bob.Trade.TradeRequested += name => requestFrom = name;
        var closed = 0;
        alice.Trade.TradeClosed += () => closed++;
        bob.Trade.TradeClosed += () => closed++;

        // Alice targets Bob (CTarget belongs to the combat feature) and asks him to trade.
        var target = PacketWriter.ForMessage(ClientPacket.Target);
        target.WriteInt32(bobIndex);
        alice.Send(target);
        alice.Trade.SendTradeRequest();
        await bob.WaitUntilAsync(() => requestFrom == "Hero");

        bob.Trade.SendAcceptTradeRequest();
        await alice.WaitUntilAsync(() => alice.State.Economy.InTrade == bobIndex);
        await bob.WaitUntilAsync(() => bob.State.Economy.InTrade == aliceIndex);

        // Alice offers 100 gold, Bob his sword.
        alice.Trade.SendTradeItem(1, 100);
        await alice.WaitUntilAsync(() => alice.State.Economy.YourOffer[1].InventorySlot == 1 && alice.State.Economy.YourOffer[1].Value == 100);
        await bob.WaitUntilAsync(() => bob.State.Economy.TheirOffer[1].ItemNum == Gold && bob.State.Economy.TheirOffer[1].Value == 100);
        Assert.Equal(alice.State.Economy.YourWorth, bob.State.Economy.TheirWorth);

        bob.Trade.SendTradeItem(2, 1);
        await alice.WaitUntilAsync(() => alice.State.Economy.TheirOffer[1].ItemNum == Sword);
        Assert.Equal(100, alice.State.Economy.TheirWorth); // the sword's price

        alice.Trade.SendAcceptTrade();
        await alice.WaitUntilAsync(() => alice.State.Economy.TradeStatus == TradeStatus.WaitingForPartner);
        await bob.WaitUntilAsync(() => bob.State.Economy.TradeStatus == TradeStatus.PartnerAccepted);

        bob.Trade.SendAcceptTrade();
        await alice.WaitUntilAsync(() => alice.State.Economy.InTrade == 0 && CountOf(alice, Sword) == 2 && CountOf(alice, Gold) == 400);
        await bob.WaitUntilAsync(() => bob.State.Economy.InTrade == 0 && CountOf(bob, Sword) == 0 && CountOf(bob, Gold) == 600);
        Assert.Equal(2, closed);
        Assert.Equal(TradeStatus.None, alice.State.Economy.TradeStatus);
    }

    [Fact]
    public async Task SellingOnThePlayerMarket()
    {
        using var alice = await _server.ConnectAsync();
        await ClientTestServer.CreateAndEnterAsync(alice, "alice", "Hero");
        using var bob = await _server.ConnectAsync();
        await ClientTestServer.CreateAndEnterAsync(bob, "bob", "Bobby");

        // Alice lists five arrows for 70 gold; everyone sees the listing.
        alice.Market.SendMarketSellItem(Arrow, 5, 70, 0);
        await bob.WaitUntilAsync(() => bob.State.Economy.FindListing("Hero", 0) > 0);
        var slot = bob.State.Economy.FindListing("Hero", 0);
        var listing = bob.State.Economy.Market[slot];
        Assert.Equal((Arrow, 5, 70, (byte)1), (listing.ItemNum, listing.ItemAmount, listing.Price, listing.Status));
        Assert.Equal([slot], bob.State.Economy.ListedMarketSlots());
        await alice.WaitUntilAsync(() => CountOf(alice, Arrow) == 25 && alice.State.Economy.Market[slot].ItemNum == Arrow);

        // Bob buys it; Alice collects the payment.
        bob.Market.SendBuyMarketData(slot);
        await bob.WaitUntilAsync(() => CountOf(bob, Arrow) == 35 && CountOf(bob, Gold) == 430 && bob.State.Economy.Market[slot].Status == 2);
        await alice.WaitUntilAsync(() => alice.State.Economy.Market[slot].Status == 2);

        alice.Market.SendGetMarketPay(slot);
        await alice.WaitUntilAsync(() => CountOf(alice, Gold) == 570 && alice.State.Economy.Market[slot].ItemNum == 0);
        Assert.Empty(alice.State.Economy.ListedMarketSlots());
    }

    [Fact]
    public async Task ItemsOnTheMapAreClearedOnMapChange()
    {
        using var alice = await _server.ConnectAsync();
        await ClientTestServer.CreateAndEnterAsync(alice, "alice", "Hero");
        alice.Items.SendDropItem(3, 5);
        await alice.WaitUntilAsync(() => FindMapItem(alice, Arrow) is not null);

        // A warp (VB6 HandleCheckForMap) clears the client's map items before the new map's items arrive.
        bool? clearedOnMapChange = null;
        alice.Events.PacketHandled += p =>
        {
            if (p == ServerPacket.CheckForMap)
            {
                clearedOnMapChange = FindMapItem(alice, Arrow) is null;
            }
        };
        await OnServerAsync("Hero", s =>
        {
            _server.Services.GetRequiredService<Orake.GameServer.Features.WorldFeature>().Warp(s, 78, 5, 5);
            return 0;
        });
        await alice.WaitUntilAsync(() => clearedOnMapChange is not null && alice.State.MapNumber == 78 && alice.State.CanMove);
        Assert.True(clearedOnMapChange);
        Assert.Null(FindMapItem(alice, Arrow));
    }

    private static (int ItemNum, int Value) Slot(GameClient client, int slot) =>
        (client.State.Items.Inventory[slot].ItemNum, client.State.Items.Inventory[slot].Value);

    private static int CountOf(GameClient client, int itemNum) =>
        client.State.Items.Inventory.Skip(1).Where(i => i.ItemNum == itemNum).Sum(i => i.Value == 0 ? 1 : i.Value);

    private static ClientMapItem? FindMapItem(GameClient client, int itemNum) =>
        client.State.Items.MapItems.Skip(1).FirstOrDefault(i => i.Num == itemNum);

    private Task<T> OnServerAsync<T>(string name, Func<ClientSession, T> action)
    {
        var sessions = _server.Services.GetRequiredService<ClientSessions>();
        return _server.Services.GetRequiredService<GameLoop>().InvokeAsync(() => action(sessions.Playing.Single(s => s.Name == name)));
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
}
