using Microsoft.Extensions.Logging;
using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Protocol;
using Orake.GameServer.Networking;

namespace Orake.GameServer.World;

/// <summary>
/// Player-to-player trading (VB6 HandleTradeRequest, HandleAcceptTradeRequest, HandleTradeItem, HandleUntradeItem,
/// HandleAcceptTrade, HandleDeclineTrade and SendTrade/SendTradeUpdate/SendTradeStatus/SendCloseTrade).
/// </summary>
public sealed class TradeService
{
    private readonly ClientSessions _sessions;
    private readonly GamePackets _packets;
    private readonly Inventory _inventory;
    private readonly PlayerPersistence _persistence;
    private readonly PartyService _parties;
    private readonly ILogger _playerLog;

    public TradeService(
        ClientSessions sessions,
        GamePackets packets,
        Inventory inventory,
        PlayerPersistence persistence,
        PartyService parties,
        ILoggerFactory loggers)
    {
        _sessions = sessions;
        _packets = packets;
        _inventory = inventory;
        _persistence = persistence;
        _parties = parties;
        _playerLog = loggers.CreateLogger("Orake.PlayerLog");
    }

    private ClientSession? PartnerOf(ClientSession session) =>
        session.InTrade > 0 && _sessions[session.InTrade] is { } partner && partner.InTrade == session.Slot ? partner : null;

    private static bool IsBusy(ClientSession s) => s.InBank || s.InShop > 0 || s.InTrade > 0;

    // ---------------------------------------------------------------------------------------------
    // Requests
    // ---------------------------------------------------------------------------------------------

    /// <summary>VB6 <c>HandleTradeRequest</c>: asks the current player target to trade.</summary>
    public void Request(ClientSession session)
    {
        if (!session.IsPlaying)
        {
            return;
        }

        if (IsBusy(session))
        {
            _packets.PlayerMsg(session, "You can't do that right now.", ChatColor.BrightRed);
            return;
        }

        if (session.TargetType != TargetType.Player || _sessions[session.Target] is not { IsPlaying: true } target)
        {
            return;
        }

        if (target == session)
        {
            _packets.BattleMsg(session, "You can't trade with yourself.", ChatColor.BrightRed);
            return;
        }

        if (target.Map != session.Map)
        {
            return;
        }

        if (IsBusy(target))
        {
            _packets.PlayerMsg(session, "That player is busy.", ChatColor.BrightRed);
            return;
        }

        target.TradeRequest = session;
        var p = ClientSessions.Packet(ServerPacket.TradeRequest, session.Name.Length + 8);
        p.WriteString(session.Name);
        ClientSessions.SendTo(target, p);
    }

    /// <summary>
    /// VB6 <c>HandleAcceptTradeRequest</c>: opens the trade window for both. VB6 didn't check that the requester was
    /// still free, so a player could end up in two trades at once.
    /// </summary>
    public void AcceptRequest(ClientSession session)
    {
        if (!session.IsPlaying || session.InBank || session.InShop > 0)
        {
            return;
        }

        if (session.InTrade > 0)
        {
            session.TradeRequest = null;
            return;
        }

        var requester = session.TradeRequest;
        if (!_parties.IsPending(requester))
        {
            session.TradeRequest = null;
            return;
        }

        if (requester!.Map != session.Map)
        {
            _packets.BattleMsg(requester, "You are not in the same location!", ChatColor.BrightGreen);
            return;
        }

        if (IsBusy(requester))
        {
            session.TradeRequest = null;
            _packets.PlayerMsg(session, "That player is busy.", ChatColor.BrightRed);
            return;
        }

        _packets.BattleMsg(session, $"You have accepted {requester.Name}'s trade request.", ChatColor.BrightGreen);
        _packets.BattleMsg(requester, $"{session.Name} has accepted your trade request.", ChatColor.BrightGreen);
        session.TradeRequest = null;
        requester.TradeRequest = null;
        session.InTrade = requester.Slot;
        requester.InTrade = session.Slot;
        ResetTrade(session);
        ResetTrade(requester);

        SendTrade(session, requester);
        SendTrade(requester, session);
        SendUpdate(session, 0);
        SendUpdate(session, 1);
        SendUpdate(requester, 0);
        SendUpdate(requester, 1);
    }

    /// <summary>VB6 <c>HandleDeclineTradeRequest</c>.</summary>
    public void DeclineRequest(ClientSession session)
    {
        if (_parties.IsPending(session.TradeRequest))
        {
            _packets.BattleMsg(session.TradeRequest!, session.Name + " has declined your trade request.", ChatColor.BrightRed);
        }

        _packets.BattleMsg(session, "You have declined the trade request.", ChatColor.BrightRed);
        session.TradeRequest = null;
    }

    // ---------------------------------------------------------------------------------------------
    // Offers
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// VB6 <c>HandleTradeItem</c>. Currency and stackables add to an existing offer from the same slot (capped at
    /// the stack); other items can be offered once. An offer of 0 of a stackable is ignored: VB6 accepted it and
    /// then took the whole stack when the trade went through.
    /// </summary>
    public void Offer(ClientSession session, int slot, int amount)
    {
        if (!session.IsPlaying || session.InBank || session.InShop > 0 || PartnerOf(session) is not { } partner)
        {
            return;
        }

        if (slot is < 1 or > GameConstants.MaxPlayerInventory)
        {
            return;
        }

        var inv = session.Character!.Inventory[slot];
        if (!_inventory.IsValidItem(inv.ItemNum) || _inventory.Item(inv.ItemNum).BindType > 0)
        {
            return;
        }

        if (amount < 0 || amount > inv.Value)
        {
            return;
        }

        var offers = session.TradeOffers;
        if (_inventory.IsStackable(inv.ItemNum))
        {
            if (amount == 0)
            {
                return;
            }

            var existing = Array.FindIndex(offers, 1, o => o.Slot == slot);
            if (existing > 0)
            {
                offers[existing].Value = Math.Min(offers[existing].Value + amount, inv.Value);
                OffersChanged(session, partner);
                return;
            }
        }
        else if (Array.FindIndex(offers, 1, o => o.Slot == slot) > 0)
        {
            _packets.BattleMsg(session, "You've already offered this item.", ChatColor.BrightRed);
            return;
        }

        var empty = Array.FindIndex(offers, 1, o => o.Slot == 0);
        if (empty < 0)
        {
            return;
        }

        offers[empty].Slot = slot;
        offers[empty].Value = amount;
        offers[empty].ItemNum = inv.ItemNum;
        OffersChanged(session, partner);
    }

    /// <summary>VB6 <c>HandleUntradeItem</c>.</summary>
    public void Withdraw(ClientSession session, int tradeSlot)
    {
        if (session.InBank || session.InShop > 0 || tradeSlot is < 1 or > GameConstants.MaxPlayerInventory)
        {
            return;
        }

        if (session.TradeOffers[tradeSlot].Slot <= 0 || PartnerOf(session) is not { } partner)
        {
            return;
        }

        session.TradeOffers[tradeSlot].Clear();
        OffersChanged(session, partner);
    }

    /// <summary>Any change to an offer cancels both acceptances and refreshes both windows.</summary>
    private void OffersChanged(ClientSession session, ClientSession partner)
    {
        session.AcceptTrade = false;
        partner.AcceptTrade = false;
        SendStatus(session, 0);
        SendStatus(partner, 0);
        SendUpdate(session, 0);
        SendUpdate(partner, 1);
    }

    // ---------------------------------------------------------------------------------------------
    // Accept / decline
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// VB6 <c>HandleAcceptTrade</c>: once both accept, takes every offered item from both sides, then gives them
    /// to the other side (random stats included). Each offer is checked against the inventory first: VB6 trusted
    /// the offer, so a stack that had shrunk since it was offered (e.g. by banking it) was paid out in full while
    /// only what was left was taken, which duplicated currency.
    /// </summary>
    public void Accept(ClientSession session)
    {
        if (!session.IsPlaying || session.InBank || session.InShop > 0)
        {
            return;
        }

        session.AcceptTrade = true;
        if (session.InMarket || PartnerOf(session) is not { } partner)
        {
            return;
        }

        if (!partner.AcceptTrade)
        {
            SendStatus(session, 2);
            SendStatus(partner, 1);
            return;
        }

        var ownValid = OffersStillValid(session, partner);
        var partnerValid = OffersStillValid(partner, session);
        if (!ownValid || !partnerValid)
        {
            return;
        }

        if (!HasRoom(session, partner) || !HasRoom(partner, session))
        {
            return;
        }

        var fromSession = TakeOffers(session);
        var fromPartner = TakeOffers(partner);
        GiveItems(session, partner, fromPartner);
        GiveItems(partner, session, fromSession);

        _packets.Inventory(session);
        _packets.Inventory(partner);
        _persistence.SaveAccount(session);
        _persistence.SaveAccount(partner);

        session.InTrade = 0;
        partner.InTrade = 0;
        ResetTrade(session);
        ResetTrade(partner);
        _packets.BattleMsg(session, "Trade completed.", ChatColor.BrightGreen);
        _packets.BattleMsg(partner, "Trade completed.", ChatColor.BrightGreen);
        SendClose(session);
        SendClose(partner);
    }

    /// <summary>VB6 <c>HandleDeclineTrade</c>.</summary>
    public void Decline(ClientSession session)
    {
        if (PartnerOf(session) is not { } partner)
        {
            return;
        }

        EndTrade(session, partner);
        _packets.BattleMsg(session, "You have declined the trade.", ChatColor.BrightRed);
        _packets.BattleMsg(partner, session.Name + " has declined the trade.", ChatColor.BrightRed);
        SendClose(session);
        SendClose(partner);
    }

    /// <summary>VB6 <c>KillPlayer</c>: dying closes the trade.</summary>
    public void CloseOnDeath(ClientSession session)
    {
        if (PartnerOf(session) is not { } partner)
        {
            return;
        }

        EndTrade(session, partner);
        _packets.BattleMsg(session, "Trade has been closed.", ChatColor.BrightRed);
        _packets.BattleMsg(partner, "Trade has been closed.", ChatColor.BrightRed);
        SendClose(session);
        SendClose(partner);
    }

    /// <summary>VB6 <c>LeftGame</c>: the partner is told the trade was declined.</summary>
    public void CloseOnLeave(ClientSession session)
    {
        if (PartnerOf(session) is { } partner)
        {
            EndTrade(session, partner);
            _packets.BattleMsg(partner, session.Name + " has declined the trade.", ChatColor.BrightRed);
            SendClose(partner);
        }

        session.TradeRequest = null;
    }

    private static void EndTrade(ClientSession session, ClientSession partner)
    {
        session.InTrade = 0;
        partner.InTrade = 0;
        ResetTrade(session);
        ResetTrade(partner);
    }

    /// <summary>
    /// Clears offers and the accept flag. VB6 never cleared <c>AcceptTrade</c>, so an acceptance could carry over
    /// into the next trade.
    /// </summary>
    private static void ResetTrade(ClientSession session)
    {
        foreach (var offer in session.TradeOffers.Skip(1))
        {
            offer.Clear();
        }

        session.AcceptTrade = false;
    }

    /// <summary>
    /// Drops offers whose slot no longer holds the offered item or enough of it. If any were dropped, both sides
    /// have to accept again.
    /// </summary>
    private bool OffersStillValid(ClientSession owner, ClientSession partner)
    {
        var inv = owner.Character!.Inventory;
        var changed = false;
        foreach (var offer in owner.TradeOffers.Skip(1))
        {
            if (offer.Slot == 0)
            {
                continue;
            }

            var slot = inv[offer.Slot];
            if (slot.ItemNum != offer.ItemNum || !_inventory.IsValidItem(slot.ItemNum) || offer.Value > slot.Value)
            {
                offer.Clear();
                changed = true;
            }
        }

        if (!changed)
        {
            return true;
        }

        _packets.BattleMsg(owner, "Your trade offer has changed.", ChatColor.BrightRed);
        _packets.BattleMsg(partner, owner.Name + "'s trade offer has changed.", ChatColor.BrightRed);
        OffersChanged(owner, partner);
        return false;
    }

    /// <summary>VB6's space check: used slots plus the number of items coming in must fit.</summary>
    private bool HasRoom(ClientSession receiver, ClientSession giver)
    {
        var used = receiver.Character!.Inventory.Skip(1).Count(s => s.ItemNum > 0);
        var incoming = giver.TradeOffers.Skip(1).Count(o => o.Slot > 0);
        if (used + incoming <= GameConstants.MaxPlayerInventory)
        {
            return true;
        }

        _packets.PlayerMsg(receiver, "You do not have enough inventory space to complete this trade!", ChatColor.BrightRed);
        _packets.PlayerMsg(giver, receiver.Name + " does not have enough inventory space to complete this trade!", ChatColor.BrightRed);
        return false;
    }

    private sealed class TradedItem(int itemNum, int value, RandomItemStats random)
    {
        public int ItemNum { get; } = itemNum;

        public int Value { get; } = value;

        public RandomItemStats Random { get; } = random;
    }

    /// <summary>VB6 <c>TakeInvSlot</c> for every offer: stackables lose the amount, other items the whole slot.</summary>
    private List<TradedItem> TakeOffers(ClientSession owner)
    {
        var c = owner.Character!;
        var taken = new List<TradedItem>();
        foreach (var offer in owner.TradeOffers.Skip(1))
        {
            if (offer.Slot == 0 || c.Inventory[offer.Slot].ItemNum == 0)
            {
                continue;
            }

            var slot = c.Inventory[offer.Slot];
            var random = new RandomItemStats();
            Inventory.CopyRandom(c.RandomInventory[offer.Slot], random);
            taken.Add(new TradedItem(slot.ItemNum, offer.Value, random));

            if (_inventory.IsStackable(slot.ItemNum) && offer.Value < slot.Value)
            {
                slot.Value -= offer.Value;
            }
            else
            {
                slot.ItemNum = 0;
                slot.Value = 0;
            }

            Inventory.ClearRandom(c.RandomInventory[offer.Slot]);
        }

        return taken;
    }

    private void GiveItems(ClientSession receiver, ClientSession giver, List<TradedItem> items)
    {
        var c = receiver.Character!;
        foreach (var item in items)
        {
            var name = _inventory.ItemName(item.ItemNum);
            if (_inventory.IsStackable(item.ItemNum))
            {
                _inventory.Give(receiver, item.ItemNum, item.Value, sendUpdate: false);
                _playerLog.LogInformation("{Name} got {Amount} {Item} from trade with {Other}", receiver.Name, item.Value, name, giver.Name);
                continue;
            }

            var slot = _inventory.FindOpenSlot(receiver, item.ItemNum);
            if (slot == 0)
            {
                continue;
            }

            c.Inventory[slot].ItemNum = item.ItemNum;
            c.Inventory[slot].Value = item.Value;
            Inventory.CopyRandom(item.Random, c.RandomInventory[slot]);
            _playerLog.LogInformation("{Name} got {Item} from trade with {Other}", receiver.Name, name, giver.Name);
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Packets
    // ---------------------------------------------------------------------------------------------

    /// <summary>VB6 <c>SendTrade</c>: opens the trade window.</summary>
    private static void SendTrade(ClientSession session, ClientSession partner)
    {
        var p = ClientSessions.Packet(ServerPacket.Trade, 12 + partner.Name.Length);
        p.WriteInt32(partner.Slot);
        p.WriteString(partner.Name);
        ClientSessions.SendTo(session, p);
    }

    /// <summary>VB6 <c>SendTradeStatus</c>: 0 = changed, 1 = partner accepted, 2 = waiting for the partner.</summary>
    private static void SendStatus(ClientSession session, byte status)
    {
        var p = ClientSessions.Packet(ServerPacket.TradeStatus, 5);
        p.WriteByte(status);
        ClientSessions.SendTo(session, p);
    }

    private static void SendClose(ClientSession session) => ClientSessions.SendTo(session, ClientSessions.Packet(ServerPacket.CloseTrade, 4));

    /// <summary>
    /// VB6 <c>SendTradeUpdate</c>: type 0 is the player's own offer (inventory slots), type 1 the partner's (item
    /// numbers with random stats). VB6 looked up whether an own offer was currency with the slot number as the item
    /// number, skipped the random stats of the last inventory slot, and dropped the whole packet when the total
    /// worth overflowed; the worth is now computed from the real items and capped.
    /// </summary>
    private void SendUpdate(ClientSession session, byte type)
    {
        var p = ClientSessions.Packet(ServerPacket.TradeUpdate, 2048);
        p.WriteByte(type);
        long worth = 0;
        if (type == 0)
        {
            var inv = session.Character!.Inventory;
            foreach (var offer in session.TradeOffers.Skip(1))
            {
                p.WriteInt32(offer.Slot);
                p.WriteInt32(offer.Value);
                if (offer.Slot > 0)
                {
                    worth += Worth(inv[offer.Slot].ItemNum, offer.Value);
                }
            }
        }
        else
        {
            if (PartnerOf(session) is not { Character: { } other } partner)
            {
                return;
            }

            foreach (var offer in partner.TradeOffers.Skip(1))
            {
                var itemNum = offer.Slot > 0 ? other.Inventory[offer.Slot].ItemNum : 0;
                p.WriteInt32(itemNum);
                p.WriteInt32(offer.Value);
                WriteRandom(p, offer.Slot > 0 ? other.RandomInventory[offer.Slot] : null);
                worth += Worth(itemNum, offer.Value);
            }
        }

        p.WriteInt32((int)Math.Min(worth, int.MaxValue));
        ClientSessions.SendTo(session, p);
    }

    private long Worth(int itemNum, int value)
    {
        if (!_inventory.IsValidItem(itemNum))
        {
            return 0;
        }

        long price = _inventory.Item(itemNum).Price;
        return _inventory.IsStackable(itemNum) ? price * value : price;
    }

    /// <summary>Random stats in the trade window's order: prefix, suffix, damage, speed, rarity, stats.</summary>
    private static void WriteRandom(PacketWriter p, RandomItemStats? random)
    {
        p.WriteString(random?.Prefix ?? string.Empty);
        p.WriteString(random?.Suffix ?? string.Empty);
        p.WriteInt32(random?.Damage ?? 0);
        p.WriteInt32(random?.Speed ?? 0);
        p.WriteInt32(random?.Rarity ?? 0);
        for (var s = 1; s <= GameConstants.StatCount; s++)
        {
            p.WriteInt32(random?.Stats[s] ?? 0);
        }
    }
}
