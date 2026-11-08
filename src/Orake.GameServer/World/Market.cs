using System.Globalization;
using Microsoft.Extensions.Logging;
using Orake.Common.Game;
using Orake.Common.Protocol;
using Orake.Common.Storage;
using Orake.Common.Text;
using Orake.GameServer.Networking;

namespace Orake.GameServer.World;

/// <summary>
/// The player market (VB6 modMarket): listing, buying, taking back and collecting payment, and the 2-second
/// expiry check. Every change saves the market and the player's account right away, so a crash can't keep an
/// item or gold on both sides.
/// </summary>
public sealed class MarketService : IGameTicker
{
    public const byte StatusNone = 0;
    public const byte StatusAvailable = 1;
    public const byte StatusSold = 2;
    public const byte StatusExpired = 3;
    public const int GoldItem = 1;
    public const int MaxValue = 500000000;
    public const int ListingDays = 30;
    public const int UpdateIntervalMs = 2000;

    private readonly GameWorld _world;
    private readonly ClientSessions _sessions;
    private readonly GamePackets _packets;
    private readonly Inventory _inventory;
    private readonly PlayerPersistence _persistence;
    private readonly IMarketStore _store;
    private readonly ILogger _log;
    private long _nextUpdate;

    public MarketService(
        GameWorld world,
        ClientSessions sessions,
        GamePackets packets,
        Inventory inventory,
        PlayerPersistence persistence,
        IMarketStore store,
        ILoggerFactory loggers)
    {
        _world = world;
        _sessions = sessions;
        _packets = packets;
        _inventory = inventory;
        _persistence = persistence;
        _store = store;
        _log = loggers.CreateLogger("Orake.Market");
    }

    /// <summary>A listing slot (1..MaxMarketData).</summary>
    public MarketListing Listing(int slot)
    {
        var market = _world.Market;
        if (market.Listings.Length <= GameConstants.MaxMarketData)
        {
            var old = market.Listings;
            market.Listings = GameConstants.OneBased<MarketListing>(GameConstants.MaxMarketData);
            Array.Copy(old, market.Listings, Math.Min(old.Length, market.Listings.Length));
        }

        return market.Listings[slot];
    }

    public static string FormatDate(DateTime date) => date.ToString("M/d/yyyy", CultureInfo.InvariantCulture);

    /// <summary>
    /// Days from <paramref name="today"/> to a stored date (VB6 <c>DateDiff("d", Date, ...)</c>). VB6 stored the
    /// dates in the system's short date format; an unreadable date counts as today.
    /// </summary>
    public static int DaysUntil(string stored, DateTime today)
    {
        var text = VbString.TrimToNull(stored);
        if (DateTime.TryParseExact(text, ["M/d/yyyy", "M/d/yy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            || DateTime.TryParse(text, CultureInfo.CurrentCulture, DateTimeStyles.None, out date)
            || DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
        {
            return (date.Date - today.Date).Days;
        }

        return 0;
    }

    public void Tick(long now)
    {
        if (now < _nextUpdate)
        {
            return;
        }

        _nextUpdate = now + UpdateIntervalMs;
        Update(DateTime.Today);
    }

    /// <summary>VB6 <c>UpdateMarketData</c>: expires listings after 30 days and removes them 30 days later.</summary>
    public void Update(DateTime today)
    {
        var changed = false;
        for (var i = 1; i <= GameConstants.MaxMarketData; i++)
        {
            var listing = Listing(i);
            if (listing.Status == StatusAvailable)
            {
                if (DaysUntil(listing.DateExpire, today) <= 0)
                {
                    listing.Status = StatusExpired;
                    listing.DateRemove = VbString.ToFixed(FormatDate(today.AddDays(ListingDays)), GameConstants.NameLength);
                    SendSlot(i);
                    changed = true;
                }
            }
            else if (listing.Status is StatusExpired or StatusSold && DaysUntil(listing.DateRemove, today) <= 0)
            {
                _log.LogInformation("Market Item {Item} from player {Seller} has expired and been removed",
                    _inventory.ItemName(listing.ItemNum), VbString.Trim(listing.SellerName));
                Clear(listing, keepSeller: true);
                SendSlot(i);
                changed = true;
            }
        }

        if (changed)
        {
            Save();
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Player actions
    // ---------------------------------------------------------------------------------------------

    /// <summary>VB6 <c>AddMarketData</c>.</summary>
    public void AddListing(ClientSession seller, int invSlot, int amount, int price, byte marketSlot)
    {
        if (invSlot is < 1 or > GameConstants.MaxPlayerInventory || !seller.IsPlaying)
        {
            return;
        }

        var itemNum = seller.Character!.Inventory[invSlot].ItemNum;
        if (!_inventory.IsValidItem(itemNum))
        {
            return;
        }

        if (seller.InTrade > 0)
        {
            _packets.PlayerMsg(seller, "You cannot use the market while in a trade!", ChatColor.BrightRed);
            return;
        }

        if (marketSlot != 0 && seller.Account!.IsMember <= 0)
        {
            _packets.PlayerMsg(seller, "You must be a member to list another item on the market!", ChatColor.BrightRed);
            return;
        }

        amount = Math.Clamp(amount, 1, MaxValue);
        price = Math.Min(price, MaxValue);

        CheckPlayerMarket(seller);

        // VB6's per-seller limit counted nothing (the count was commented out), so any number of items could be
        // listed. The client offers one slot (two for members); a seller now has one listing per slot.
        for (var i = 1; i <= GameConstants.MaxMarketData; i++)
        {
            var other = Listing(i);
            if (other.Status != StatusNone && other.MarketSlot == marketSlot && VbString.Trim(other.SellerName) == seller.Name)
            {
                _packets.PlayerMsg(seller, "You cannot list anymore items on the market!", ChatColor.BrightRed);
                return;
            }
        }

        if (_inventory.Item(itemNum).BindType > 0)
        {
            _packets.PlayerMsg(seller, "You cannot list untradeable items on the market!", ChatColor.BrightRed);
            return;
        }

        var slot = FindOpenSlot();
        if (slot == 0)
        {
            _packets.PlayerMsg(seller, "The market is currently full.", ChatColor.BrightRed);
            return;
        }

        // A non-stackable item is one item whatever its slot value says; VB6 listed the slot value as the amount
        // and the buyer received that many copies.
        if (!_inventory.IsStackable(itemNum))
        {
            amount = 1;
        }

        _inventory.Take(seller, itemNum, amount);

        var today = DateTime.Today;
        var listing = Listing(slot);
        listing.ItemNum = itemNum;
        listing.ItemAmount = amount;
        listing.Price = price;
        listing.Status = StatusAvailable;
        listing.MarketSlot = marketSlot;
        listing.DateExpire = VbString.ToFixed(FormatDate(today.AddDays(ListingDays)), GameConstants.NameLength);
        listing.DateRemove = VbString.ToFixed(FormatDate(today.AddDays(ListingDays * 2)), GameConstants.NameLength);
        listing.SellerName = VbString.ToFixed(seller.Name, GameConstants.AccountLength);

        SendSlot(slot);
        _packets.PlayerMsg(seller, "Your item has been listed on the market.", ChatColor.White);
        _log.LogInformation("{Seller} listed {Amount} {Item} for {Price} in slot {Slot}", seller.Name, amount, _inventory.ItemName(itemNum), price, slot);
        Commit(seller);
    }

    /// <summary>VB6 <c>TakeMarketData</c>: the seller takes back an unsold item.</summary>
    public void TakeBack(ClientSession session, int slot)
    {
        if (slot is < 1 or > GameConstants.MaxMarketData || !session.IsPlaying)
        {
            return;
        }

        var listing = Listing(slot);
        if (session.Name != VbString.Trim(listing.SellerName) || listing.Status is not (StatusAvailable or StatusExpired) || session.InTrade > 0)
        {
            return;
        }

        if (!CanReceive(session, listing.ItemNum, listing.ItemAmount))
        {
            return;
        }

        _inventory.GiveMany(session, listing.ItemNum, listing.ItemAmount);
        _log.LogInformation("Market Item {Item} from player {Seller} has been taken by {Name}",
            _inventory.ItemName(listing.ItemNum), VbString.Trim(listing.SellerName), session.Name);
        Clear(listing, keepSeller: true);
        SendSlot(slot);
        _packets.PlayerMsg(session, "Your item on the market has been removed and sent to your inventory.", ChatColor.White);
        Commit(session);
    }

    /// <summary>VB6 <c>BuyMarketData</c>.</summary>
    public void Buy(ClientSession buyer, int slot)
    {
        if (slot is < 1 or > GameConstants.MaxMarketData || !buyer.IsPlaying || buyer.InTrade > 0)
        {
            return;
        }

        var listing = Listing(slot);
        if (listing.Status != StatusAvailable || listing.ItemNum <= 0 || !CanReceive(buyer, listing.ItemNum, listing.ItemAmount))
        {
            return;
        }

        var gold = _inventory.HasItem(buyer, GoldItem);
        if (gold <= 0 || gold < listing.Price)
        {
            _packets.PlayerMsg(buyer, "You do not have enough to buy this item.", ChatColor.BrightRed);
            return;
        }

        _inventory.Take(buyer, GoldItem, listing.Price);
        _inventory.GiveMany(buyer, listing.ItemNum, listing.ItemAmount);
        listing.Status = StatusSold;
        listing.DateRemove = VbString.ToFixed(FormatDate(DateTime.Today.AddDays(ListingDays)), GameConstants.NameLength);
        SendSlot(slot);
        _packets.PlayerMsg(buyer, "You have successfully purchased an item.", ChatColor.White);
        _log.LogInformation("{Buyer} bought {Amount} {Item} from {Seller} for {Price}",
            buyer.Name, listing.ItemAmount, _inventory.ItemName(listing.ItemNum), VbString.Trim(listing.SellerName), listing.Price);
        Commit(buyer);
    }

    /// <summary>VB6 <c>GetMarketPay</c>: the seller collects the price of a sold item.</summary>
    public void CollectPayment(ClientSession session, int slot)
    {
        if (slot is < 1 or > GameConstants.MaxMarketData || !session.IsPlaying)
        {
            return;
        }

        var listing = Listing(slot);
        if (!string.Equals(session.Name, VbString.Trim(listing.SellerName), StringComparison.OrdinalIgnoreCase) || listing.Status != StatusSold)
        {
            return;
        }

        if (!CanReceive(session, GoldItem, listing.Price))
        {
            return;
        }

        _inventory.GiveMany(session, GoldItem, listing.Price);
        _log.LogInformation("{Name} collected {Price} for {Item}", session.Name, listing.Price, _inventory.ItemName(listing.ItemNum));
        Clear(listing, keepSeller: false);
        SendSlot(slot);
        Commit(session);
    }

    /// <summary>VB6 <c>CheckPlayerMarket</c>: lists the player's market items (on login and when listing).</summary>
    public void CheckPlayerMarket(ClientSession session)
    {
        if (session.Character is null)
        {
            return;
        }

        var today = DateTime.Today;
        for (var i = 1; i <= GameConstants.MaxMarketData; i++)
        {
            var listing = Listing(i);
            if (listing.ItemNum <= 0 || VbString.Trim(listing.SellerName) != session.Name)
            {
                continue;
            }

            var (status, until, date) = listing.Status switch
            {
                StatusAvailable => ("Available", "expires", listing.DateExpire),
                StatusExpired => ("Expired", "is removed", listing.DateRemove),
                StatusSold => ("Sold", "is removed", listing.DateRemove),
                _ => (null, null, null),
            };

            if (status is null)
            {
                continue;
            }

            var name = _inventory.IsValidItem(listing.ItemNum) ? VbString.Trim(_inventory.Item(listing.ItemNum).Name) : string.Empty;
            _packets.PlayerMsg(session,
                $"[Market] [Item: {name} Amount:{listing.ItemAmount} Status: {status}] Day(s) before it {until}: {DaysUntil(date!, today)}",
                ChatColor.White);
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Packets and helpers
    // ---------------------------------------------------------------------------------------------

    /// <summary>VB6 <c>SendMarketDataSlot</c>: one listing, to everyone in game (or one player).</summary>
    public void SendSlot(int slot, ClientSession? to = null)
    {
        var listing = Listing(slot);
        var p = ClientSessions.Packet(ServerPacket.MarketDataSlot, 64);
        p.WriteInt32(slot);
        p.WriteByte(listing.Status);
        p.WriteInt32(listing.ItemNum);
        p.WriteInt32(listing.ItemAmount);
        p.WriteInt32(listing.Price);
        p.WriteString(VbString.Trim(listing.SellerName));
        p.WriteByte(listing.MarketSlot);
        if (to is not null)
        {
            ClientSessions.SendTo(to, p);
        }
        else
        {
            _sessions.SendToAll(p);
        }
    }

    /// <summary>VB6 <c>SendOpenMarket</c>.</summary>
    public static void OpenMarket(ClientSession session) => ClientSessions.SendTo(session, ClientSessions.Packet(ServerPacket.OpenMarket, 4));

    public void Save() => Observe(_store.SaveAsync(_world.Market));

    private int FindOpenSlot()
    {
        for (var i = 1; i <= GameConstants.MaxMarketData; i++)
        {
            if (Listing(i).Status == StatusNone)
            {
                return i;
            }
        }

        return 0;
    }

    /// <summary>
    /// VB6 only required one free inventory slot. A non-stackable item needs a free slot per copy, and a stack
    /// must not overflow (VB6 lost the extra copies and wrapped the gold stack to a negative amount).
    /// </summary>
    private bool CanReceive(ClientSession session, int itemNum, int amount)
    {
        if (_inventory.FreeSlots(session) <= 0)
        {
            return false;
        }

        var inv = session.Character!.Inventory;
        if (_inventory.IsStackable(itemNum))
        {
            var stack = _inventory.FindItem(session, itemNum);
            if (stack > 0 && (long)inv[stack].Value + amount > int.MaxValue)
            {
                _packets.PlayerMsg(session, "You cannot carry that much.", ChatColor.BrightRed);
                return false;
            }

            return true;
        }

        return _inventory.FreeSlots(session) >= Math.Max(amount, 1);
    }

    private static void Clear(MarketListing listing, bool keepSeller)
    {
        listing.ItemNum = 0;
        listing.ItemAmount = 0;
        listing.Price = 0;
        listing.Status = StatusNone;
        listing.MarketSlot = 0;
        listing.DateExpire = VbString.ToFixed(string.Empty, GameConstants.NameLength);
        listing.DateRemove = VbString.ToFixed(string.Empty, GameConstants.NameLength);
        if (!keepSeller)
        {
            listing.SellerName = VbString.ToFixed(string.Empty, GameConstants.AccountLength);
        }
    }

    /// <summary>Saves the market and the player together (VB6 saved the market only on shutdown and auto-save).</summary>
    private void Commit(ClientSession session)
    {
        Save();
        _persistence.SaveAccount(session);
    }

    private async void Observe(Task save)
    {
        try
        {
            await save;
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Failed to save the market");
        }
    }
}
