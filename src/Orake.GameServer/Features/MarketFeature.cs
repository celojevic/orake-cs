using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Protocol;
using Orake.GameServer.Networking;
using Orake.GameServer.World;

namespace Orake.GameServer.Features;

/// <summary>
/// Market packets and the market tile (VB6 HandleMarketSellItem, HandleTakeMarketData, HandleBuyMarketData,
/// HandleGetMarketPay, TILE_TYPE_MARKET), the market summary on login, and the old auction packets (whose VB6
/// handlers were empty).
/// </summary>
public sealed class MarketFeature : IGameFeature
{
    private readonly MarketService _market;
    private readonly Inventory _inventory;

    public MarketFeature(MarketService market, Inventory inventory, WorldFeature world)
    {
        _market = market;
        _inventory = inventory;
        world.PlayerJoined += _market.CheckPlayerMarket;
        world.TileHandlers[TileType.Market] = (session, _, _) =>
        {
            if (session.InTrade > 0)
            {
                return false;
            }

            MarketService.OpenMarket(session);
            return true;
        };
    }

    public void Register(ClientPacketRouter router)
    {
        router.Register(ClientPacket.MarketSellItem, HandleSellItem);
        router.Register(ClientPacket.TakeMarketData, (session, reader) => HandleSlot(session, reader, _market.TakeBack));
        router.Register(ClientPacket.BuyMarketData, (session, reader) => HandleSlot(session, reader, _market.Buy));
        router.Register(ClientPacket.GetMarketPay, (session, reader) => HandleSlot(session, reader, _market.CollectPayment));

        // The auction house was replaced by the market; VB6 kept these handlers with their bodies commented out.
        router.Register(ClientPacket.AddAuct, (_, _) => { });
        router.Register(ClientPacket.Bid, (_, _) => { });
        router.Register(ClientPacket.RemoveBid, (_, _) => { });
    }

    private static bool CanUseMarket(ClientSession session) =>
        session.IsPlaying && session.InShop <= 0 && !session.InBank && session.InTrade <= 0;

    private void HandleSellItem(ClientSession session, PacketReader reader)
    {
        var itemNum = reader.ReadInt32();
        var amount = reader.ReadInt32();
        var price = reader.ReadInt32();
        var marketSlot = reader.ReadByte();
        if (!CanUseMarket(session) || itemNum is <= 0 or > GameConstants.MaxItems || marketSlot > 1)
        {
            return;
        }

        amount = Math.Max(amount, 1);
        price = Math.Max(price, 0);
        var invSlot = _inventory.FindItem(session, itemNum);
        if (invSlot is <= 0 or > GameConstants.MaxPlayerInventory)
        {
            return;
        }

        amount = Math.Min(amount, session.Character!.Inventory[invSlot].Value);
        _market.AddListing(session, invSlot, Math.Max(amount, 1), price, marketSlot);
    }

    private static void HandleSlot(ClientSession session, PacketReader reader, Action<ClientSession, int> action)
    {
        var slot = reader.ReadInt32();
        if (CanUseMarket(session) && slot is >= 1 and <= GameConstants.MaxMarketData)
        {
            action(session, slot);
        }
    }
}
