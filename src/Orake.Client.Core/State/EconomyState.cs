using Orake.Common.Game;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.Core.State;

/// <summary>
/// Shops, the bank, trading, the player market and the auction house (VB6 <c>InShop</c>, <c>ShopAction</c>,
/// <c>Bank</c>, <c>CurBankTab</c>, <c>InBank</c>, <c>InTrade</c>, <c>TradeYourOffer</c>, <c>TheirTrade</c>,
/// <c>GameMarket</c>, <c>Auction()</c>).
/// </summary>
public sealed class EconomyState
{
    /// <summary>The open shop, 0 when none (VB6 <c>InShop</c>).</summary>
    public int InShop { get; set; }

    /// <summary>The shop window's buy/sell mode, set by the front end; ResetShopAction clears it (VB6 <c>ShopAction</c>).</summary>
    public int ShopAction { get; set; }

    /// <summary>The bank window is open (VB6 <c>InBank</c>).</summary>
    public bool InBank { get; set; }

    /// <summary>The bank tab shown, 1-4 (VB6 <c>CurBankTab</c>); tabs 2 and 4 are the member bank.</summary>
    public int BankTab { get; set; }

    /// <summary>The contents of the open bank tab (VB6 <c>Bank</c>).</summary>
    public Bank Bank { get; set; } = new();

    /// <summary>The player we trade with, 0 when not trading (VB6 <c>InTrade</c>).</summary>
    public int InTrade { get; set; }

    /// <summary>Our offer: inventory slots and amounts (VB6 <c>TradeYourOffer</c>).</summary>
    public TradeOffer[] YourOffer { get; } = OneBased<TradeOffer>(MaxPlayerInventory);

    /// <summary>The partner's offer: item numbers, amounts and random stats (VB6 <c>TheirTrade</c>).</summary>
    public TheirTradeOffer[] TheirOffer { get; } = OneBased<TheirTradeOffer>(MaxPlayerInventory);

    /// <summary>The worth of our offer in gold (VB6 <c>YourWorth</c>, shown with a "g").</summary>
    public int YourWorth { get; set; }

    /// <summary>The worth of the partner's offer in gold (VB6 <c>TheirWorth</c>).</summary>
    public int TheirWorth { get; set; }

    public TradeStatus TradeStatus { get; set; }

    /// <summary>The player market (VB6 <c>GameMarket.MarketData</c>); <see cref="MarketListing.SellerName"/> holds the trimmed name.</summary>
    public MarketListing[] Market { get; } = OneBased<MarketListing>(MaxMarketData);

    /// <summary>The auction house (VB6 <c>Auction()</c>).</summary>
    public Auction[] Auctions { get; } = OneBased<Auction>(MaxAuctions);

    /// <summary>VB6 <c>SortMarketData</c>: the market slots that hold an item, in slot order (VB6 <c>MarketSlot()</c>).</summary>
    public IEnumerable<int> ListedMarketSlots()
    {
        for (var i = 1; i < Market.Length; i++)
        {
            if (Market[i].ItemNum > 0)
            {
                yield return i;
            }
        }
    }

    /// <summary>
    /// VB6 <c>CheckMyMarket</c>: the market slot holding a seller's listing in their market slot 0 or 1 (members have
    /// two), or 0 when they have none there.
    /// </summary>
    public int FindListing(string sellerName, byte marketSlot)
    {
        for (var i = 1; i < Market.Length; i++)
        {
            var listing = Market[i];
            if (listing.Status != 0 && listing.MarketSlot == marketSlot && listing.SellerName == sellerName.Trim())
            {
                return i;
            }
        }

        return 0;
    }

    /// <summary>VB6 <c>HandleCloseTrade</c>; also clears the offers, which VB6 left stale until the next trade sent its own.</summary>
    internal void ClearTrade()
    {
        InTrade = 0;
        TradeStatus = TradeStatus.None;
        for (var i = 1; i < YourOffer.Length; i++)
        {
            YourOffer[i] = new TradeOffer();
            TheirOffer[i] = new TheirTradeOffer();
        }

        YourWorth = 0;
        TheirWorth = 0;
    }
}

/// <summary>One of our trade offer slots: which inventory slot and how many.</summary>
public sealed class TradeOffer
{
    public int InventorySlot;
    public int Value;
}

/// <summary>One of the partner's trade offer slots (VB6 <c>TheirTradeRec</c>).</summary>
public sealed class TheirTradeOffer
{
    public int ItemNum;
    public int Value;
    public RandomItemStats Random = new();
}

/// <summary>VB6 <c>HandleTradeStatus</c> values.</summary>
public enum TradeStatus : byte
{
    /// <summary>The offers changed; nobody has accepted.</summary>
    None = 0,

    /// <summary>"Other player has accepted."</summary>
    PartnerAccepted = 1,

    /// <summary>"Waiting for other player to accept."</summary>
    WaitingForPartner = 2,
}
