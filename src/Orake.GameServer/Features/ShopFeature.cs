using Microsoft.Extensions.Logging;
using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Protocol;
using Orake.Common.Text;
using Orake.GameServer.Content;
using Orake.GameServer.Networking;
using Orake.GameServer.World;

namespace Orake.GameServer.Features;

/// <summary>
/// Shops (VB6 HandleBuyItem, HandleSellItem, HandleCloseShop, HandleRequestShops, SendOpenShop, ResetShopAction and
/// the shop tile in PlayerMove). Shopkeeper NPCs open shops through events only.
/// </summary>
public sealed class ShopFeature : IGameFeature
{
    /// <summary>VB6 sells for item 1, hard-coded as the game's coins.</summary>
    private const int Coins = 1;
    private const int MaxSellAmount = 10000;

    private readonly GameContent _content;
    private readonly GamePackets _packets;
    private readonly Inventory _inventory;
    private readonly ILogger _playerLog;

    public ShopFeature(GameContent content, GamePackets packets, Inventory inventory, WorldFeature world, ILoggerFactory loggers)
    {
        _content = content;
        _packets = packets;
        _inventory = inventory;
        _playerLog = loggers.CreateLogger("Orake.PlayerLog");

        world.TileHandlers[TileType.Shop] = (session, tile, _) =>
        {
            if (tile.Data1 > 0)
            {
                OpenShop(session, tile.Data1);
            }

            return true;
        };
    }

    public void Register(ClientPacketRouter router)
    {
        router.Register(ClientPacket.RequestShops, (session, _) => _packets.ShopDefinitions(session, forced: true));
        router.Register(ClientPacket.CloseShop, (session, _) => session.InShop = 0);
        router.Register(ClientPacket.BuyItem, HandleBuyItem);
        router.Register(ClientPacket.SellItem, HandleSellItem);
    }

    /// <summary>Opens a shop that has a name (VB6 <c>SendOpenShop</c> + <c>InShop</c>, which also stops movement).</summary>
    public void OpenShop(ClientSession session, int shopNum)
    {
        if (shopNum < 1 || shopNum >= _content.Shops.Length || VbString.TrimToNull(_content.Shops[shopNum].Name).Length == 0)
        {
            return;
        }

        var p = ClientSessions.Packet(ServerPacket.OpenShop, 8);
        p.WriteInt32(shopNum);
        ClientSessions.SendTo(session, p);
        session.InShop = shopNum;
    }

    /// <summary>
    /// VB6 <c>ResetShopAction</c> clears the client's buy/sell mode. VB6 sent it to every player online, resetting
    /// everyone else's shop window too; it now goes to the trading player only.
    /// </summary>
    private static void ResetShopAction(ClientSession session) =>
        ClientSessions.SendTo(session, ClientSessions.Packet(ServerPacket.ResetShopAction, 4));

    private void HandleBuyItem(ClientSession session, PacketReader reader)
    {
        if (session.InTrade > 0 || session.InBank || !session.IsPlaying)
        {
            return;
        }

        var shopSlot = reader.ReadInt32();
        var shopNum = session.InShop;
        if (reader.HasFailed || shopNum < 1 || shopNum >= _content.Shops.Length || shopSlot < 1 || shopSlot > GameConstants.MaxTrades)
        {
            return;
        }

        var shop = _content.Shops[shopNum];
        var trade = shop.Trades[shopSlot];
        if (!_inventory.IsValidItem(trade.Item))
        {
            return;
        }

        var has = _inventory.HasItem(session, trade.CostItem);
        if (has == 0 || has < trade.CostValue)
        {
            _packets.BattleMsg(session, "You do not have enough to buy this item.", ChatColor.BrightRed);
            ResetShopAction(session);
            return;
        }

        if (_inventory.FindOpenSlot(session, trade.Item) == 0)
        {
            _packets.BattleMsg(session, "Your inventory is full.", ChatColor.BrightRed);
            ResetShopAction(session);
            return;
        }

        _inventory.Take(session, trade.CostItem, trade.CostValue);

        // VB6 left the slot's old random stats on a bought item; random items now get rolled stats like map drops.
        var slot = _inventory.FindOpenSlot(session, trade.Item);
        if (!_inventory.IsStackable(trade.Item))
        {
            Inventory.ClearRandom(session.Character!.RandomInventory[slot]);
            _inventory.RollRandomStats(session, trade.Item, slot);
        }

        _inventory.Give(session, trade.Item, trade.ItemValue);
        _playerLog.LogInformation("{Name} bought {Amount} {Item} from shop {Shop} for {Cost} {CostItem}",
            session.Name, trade.ItemValue, _inventory.ItemName(trade.Item), VbString.Trim(shop.Name), trade.CostValue, _inventory.ItemName(trade.CostItem));

        _packets.BattleMsg(session, "Trade successful.", ChatColor.BrightGreen);
        ResetShopAction(session);
    }

    private void HandleSellItem(ClientSession session, PacketReader reader)
    {
        if (session.InTrade > 0 || session.InBank || session.InShop == 0 || !session.IsPlaying)
        {
            return;
        }

        var invSlot = reader.ReadInt32();
        var amount = reader.ReadInt32();
        if (reader.HasFailed || invSlot < 1 || invSlot > GameConstants.MaxPlayerInventory || session.InShop >= _content.Shops.Length)
        {
            return;
        }

        if (amount is <= 0 or > MaxSellAmount)
        {
            _packets.PlayerMsg(session, "You can only sell 10,000 items at a time.", ChatColor.Red);
            return;
        }

        var c = session.Character!;
        var itemNum = c.Inventory[invSlot].ItemNum;
        if (!_inventory.IsValidItem(itemNum))
        {
            return;
        }

        if (itemNum == Coins)
        {
            _packets.BattleMsg(session, "You can't sell coins.", ChatColor.BrightRed);
            return;
        }

        var shop = _content.Shops[session.InShop];
        var shopName = VbString.Trim(shop.Name);
        var price = (long)Math.Floor(_inventory.Item(itemNum).Price * (shop.BuyRate * 0.01));

        if (_inventory.IsStackable(itemNum))
        {
            amount = Math.Min(amount, c.Inventory[invSlot].Value);
            if (CoinsHeld(c) + amount * price > int.MaxValue)
            {
                _packets.PlayerMsg(session, "The amount you are selling exceeds the gold limit!", ChatColor.Red);
                return;
            }

            // VB6 took the items even when the coins had nowhere to go, so they were lost.
            if (amount < c.Inventory[invSlot].Value && _inventory.FindOpenSlot(session, Coins) == 0)
            {
                _packets.BattleMsg(session, "Your inventory is full.", ChatColor.BrightRed);
                ResetShopAction(session);
                return;
            }

            _inventory.Take(session, itemNum, amount);

            // Kept: a price under 1 pays a single coin however many items are sold.
            _inventory.Give(session, Coins, price < 1 ? 1 : (int)(amount * price));
            _playerLog.LogInformation("{Name} sold {Amount} {Item} to shop '{Shop}' for {Price} {Coins}",
                session.Name, amount, _inventory.ItemName(itemNum), shopName, amount * price, _inventory.ItemName(Coins));
        }
        else
        {
            // One item per inventory slot, each paid separately (at least 1 coin each).
            var remaining = amount;
            var count = 0;
            long total = 0;
            for (var i = 1; i <= GameConstants.MaxPlayerInventory && remaining > 0; i++)
            {
                if (c.Inventory[i].ItemNum != itemNum)
                {
                    continue;
                }

                remaining--;
                if (CoinsHeld(c) + price > int.MaxValue)
                {
                    _packets.PlayerMsg(session, "The amount you are selling exceeds the gold limit!", ChatColor.Red);
                    return;
                }

                c.Inventory[i].ItemNum = 0;
                c.Inventory[i].Value = 0;
                Inventory.ClearRandom(c.RandomInventory[i]);
                _packets.InventoryUpdate(session, i);
                _inventory.Give(session, Coins, price < 1 ? 1 : (int)price);
                count++;
                total += price;
            }

            _playerLog.LogInformation("{Name} sold {Count} {Item} for {Price} Coins by selling to shop '{Shop}'",
                session.Name, count, _inventory.ItemName(itemNum), total, shopName);
        }

        _packets.BattleMsg(session, "Trade successful.", ChatColor.BrightGreen);
        ResetShopAction(session);
    }

    private static long CoinsHeld(Character c)
    {
        long total = 0;
        for (var i = 1; i <= GameConstants.MaxPlayerInventory; i++)
        {
            if (c.Inventory[i].ItemNum == Coins)
            {
                total += c.Inventory[i].Value;
            }
        }

        return total;
    }
}
