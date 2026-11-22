using Orake.Client.Core.State;
using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Protocol;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.Core.Features;

/// <summary>The player market (VB6 <c>modMarket</c>) and the auction house.</summary>
public sealed class MarketFeature(GameClient client) : ClientFeature(client)
{
    /// <summary>Open the market window (VB6 <c>HandleOpenMarket</c>: <c>SortMarketData</c>, <c>OpenMarketList</c>).</summary>
    public event Action? MarketOpened;

    /// <summary>Market listings changed (MarketData or MarketDataSlot); VB6 re-sorted the list (<see cref="EconomyState.ListedMarketSlots"/>).</summary>
    public event Action? MarketChanged;

    /// <summary>
    /// The auction list arrived (VB6 <c>HandleOpenAuction</c>, which refreshed the list with <c>ReloadMarket</c>);
    /// the flag says whether to show the auction window.
    /// </summary>
    public event Action<bool>? AuctionsUpdated;

    private EconomyState Economy => State.Economy;

    public override void Register()
    {
        Handle(ServerPacket.MarketData, HandleMarketData);
        Handle(ServerPacket.MarketDataSlot, HandleMarketDataSlot);
        Handle(ServerPacket.OpenMarket, _ => MarketOpened?.Invoke());
        Handle(ServerPacket.OpenAuction, HandleOpenAuction);
    }

    // ---- Market senders ----

    /// <summary>
    /// Lists an item on the market (VB6 <c>SendMarketSellItem</c>). <paramref name="marketSlot"/> is the seller's
    /// listing slot: 0, or 1 for members' second listing.
    /// </summary>
    public void SendMarketSellItem(int itemNum, int amount, int price, byte marketSlot)
    {
        var p = Packet(ClientPacket.MarketSellItem, 20);
        p.WriteInt32(itemNum);
        p.WriteInt32(amount);
        p.WriteInt32(price);
        p.WriteByte(marketSlot);
        Send(p);
    }

    /// <summary>Takes our unsold listing back (VB6 <c>SendTakeMarketData</c>).</summary>
    public void SendTakeMarketData(int marketSlot) => SendSlot(ClientPacket.TakeMarketData, marketSlot);

    /// <summary>Buys a listing (VB6 <c>SendBuyMarketData</c>).</summary>
    public void SendBuyMarketData(int marketSlot) => SendSlot(ClientPacket.BuyMarketData, marketSlot);

    /// <summary>Collects the payment for our sold listing (VB6 <c>SendGetMarketPay</c>).</summary>
    public void SendGetMarketPay(int marketSlot) => SendSlot(ClientPacket.GetMarketPay, marketSlot);

    // ---- Auction senders (the server accepts these but the auction house does nothing, as in VB6) ----

    /// <summary>VB6 <c>SendAddAuct</c>.</summary>
    public void SendAddAuct(int itemNum, int amount, int price)
    {
        var p = Packet(ClientPacket.AddAuct, 16);
        p.WriteInt32(itemNum);
        p.WriteInt32(amount);
        p.WriteInt32(price);
        Send(p);
    }

    /// <summary>VB6 <c>SendBid</c>.</summary>
    public void SendBid(int auction) => SendSlot(ClientPacket.Bid, auction);

    /// <summary>VB6 <c>Sendremovebid</c>.</summary>
    public void SendRemoveBid(int auction) => SendSlot(ClientPacket.RemoveBid, auction);

    private void SendSlot(ClientPacket id, int slot)
    {
        var p = Packet(id, 8);
        p.WriteInt32(slot);
        Send(p);
    }

    // ---- Handlers ----

    /// <summary>
    /// The whole market. The VB6 client read <c>MAX_MARKET_DATA</c> = 7000 listings, but the VB6 server (and the port)
    /// send 1000 (<see cref="GameConstants.MaxMarketData"/>), so VB6 read past the end of the packet; the port reads
    /// what is sent.
    /// </summary>
    private void HandleMarketData(PacketReader r)
    {
        for (var i = 1; i <= MaxMarketData; i++)
        {
            Economy.Market[i] = ReadListing(r);
        }

        MarketChanged?.Invoke();
    }

    /// <summary>One listing. VB6 didn't range-check the slot.</summary>
    private void HandleMarketDataSlot(PacketReader r)
    {
        var slot = r.ReadInt32();
        if (slot is < 1 or > MaxMarketData)
        {
            return;
        }

        Economy.Market[slot] = ReadListing(r);
        MarketChanged?.Invoke();
    }

    private static MarketListing ReadListing(PacketReader r) => new()
    {
        Status = r.ReadByte(),
        ItemNum = r.ReadInt32(),
        ItemAmount = r.ReadInt32(),
        Price = r.ReadInt32(),
        SellerName = r.ReadString().Trim(),
        MarketSlot = r.ReadByte(),
    };

    private void HandleOpenAuction(PacketReader r)
    {
        for (var i = 1; i <= MaxAuctions; i++)
        {
            var auction = new Auction
            {
                Owner = r.ReadString(),
                Item = r.ReadInt32(),
                Price = r.ReadInt32(),
                EndDate = r.ReadInt32(),
                Amount = r.ReadInt32(),
            };
            var rand = ItemPackets.ReadRandom(r);
            auction.ItemRand.Prefix = rand.Prefix;
            auction.ItemRand.Suffix = rand.Suffix;
            auction.ItemRand.Rarity = rand.Rarity;
            Array.Copy(rand.Stats, auction.ItemRand.Stats, rand.Stats.Length);
            auction.ItemRand.Damage = rand.Damage;
            auction.ItemRand.Speed = rand.Speed;
            Economy.Auctions[i] = auction;
        }

        AuctionsUpdated?.Invoke(r.ReadByte() == 1);
    }
}
