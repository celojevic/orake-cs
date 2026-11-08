using Orake.Common.Networking;
using Orake.Common.Protocol;
using Orake.GameServer.Networking;
using Orake.GameServer.World;

namespace Orake.GameServer.Features;

/// <summary>
/// Trade and party packets (VB6 HandleTradeRequest ... HandlePartyChatMsg), plus the cleanup VB6 did in
/// <c>KillPlayer</c> (close the trade, leave the party) and <c>LeftGame</c> (decline the trade, leave the party).
/// </summary>
public sealed class TradePartyFeature : IGameFeature
{
    private readonly TradeService _trades;
    private readonly PartyService _parties;

    public TradePartyFeature(TradeService trades, PartyService parties, Combat combat, WorldFeature world)
    {
        _trades = trades;
        _parties = parties;
        combat.PlayerDying += OnPlayerDying;
        world.PlayerLeaving += OnPlayerLeaving;
    }

    public void Register(ClientPacketRouter router)
    {
        router.Register(ClientPacket.TradeRequest, (s, _) => _trades.Request(s));
        router.Register(ClientPacket.AcceptTradeRequest, (s, _) => _trades.AcceptRequest(s));
        router.Register(ClientPacket.DeclineTradeRequest, (s, _) => _trades.DeclineRequest(s));
        router.Register(ClientPacket.AcceptTrade, (s, _) => _trades.Accept(s));
        router.Register(ClientPacket.DeclineTrade, (s, _) => _trades.Decline(s));
        router.Register(ClientPacket.TradeItem, HandleTradeItem);
        router.Register(ClientPacket.UntradeItem, HandleUntradeItem);
        router.Register(ClientPacket.PartyRequest, (s, _) => _parties.Invite(s));
        router.Register(ClientPacket.AcceptParty, (s, _) => _parties.Accept(s));
        router.Register(ClientPacket.DeclineParty, (s, _) => _parties.Decline(s));
        router.Register(ClientPacket.PartyLeave, (s, _) => _parties.Leave(s));
        router.Register(ClientPacket.PartyChatMsg, HandlePartyChat);
    }

    private void HandleTradeItem(ClientSession session, PacketReader reader)
    {
        var slot = reader.ReadInt32();
        var amount = reader.ReadInt32();
        if (!reader.HasFailed)
        {
            _trades.Offer(session, slot, amount);
        }
    }

    private void HandleUntradeItem(ClientSession session, PacketReader reader)
    {
        var tradeSlot = reader.ReadInt32();
        if (!reader.HasFailed)
        {
            _trades.Withdraw(session, tradeSlot);
        }
    }

    private void HandlePartyChat(ClientSession session, PacketReader reader)
    {
        var message = reader.ReadString();
        if (!reader.HasFailed)
        {
            _parties.Chat(session, message);
        }
    }

    /// <summary>
    /// Kept: VB6 <c>KillPlayer</c> also takes the player out of their party on every death (a two-player party
    /// is disbanded).
    /// </summary>
    private void OnPlayerDying(ClientSession victim)
    {
        _trades.CloseOnDeath(victim);
        _parties.Leave(victim);
    }

    private void OnPlayerLeaving(ClientSession session)
    {
        _trades.CloseOnLeave(session);
        _parties.Leave(session);
        session.PartyInvite = null;
    }
}
