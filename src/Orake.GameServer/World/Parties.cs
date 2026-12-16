using Microsoft.Extensions.Logging;
using Orake.Common.Game;
using Orake.Common.Protocol;
using Orake.Common.Text;
using Orake.GameServer.Networking;

namespace Orake.GameServer.World;

/// <summary>A party (VB6 <c>PartyRec</c>): leader and members are player slots.</summary>
public sealed class Party
{
    public int Leader;
    public readonly int[] Members = new int[GameConstants.MaxPartyMembers + 1];
    public int MemberCount;

    public void Clear()
    {
        Leader = 0;
        Array.Clear(Members, 0, Members.Length);
        MemberCount = 0;
    }
}

/// <summary>
/// Parties (VB6 <c>Party_*</c> in modGameLogic, <c>PartyMsg</c>, <c>PartyChatMsg</c>, <c>SendPartyUpdate</c>,
/// <c>SendPartyVitals</c>). VB6 never shares experience in parties (<c>Party_ShareExp</c> has no callers), so
/// neither does this. Owns the party hooks of <see cref="Combat"/>, <see cref="SpellService"/>,
/// <see cref="Inventory"/> and <see cref="Progression"/>.
/// </summary>
public sealed class PartyService
{
    private readonly ClientSessions _sessions;
    private readonly GamePackets _packets;
    private readonly PlayerStats _stats;
    private readonly ILogger _chatLog;

    /// <summary>
    /// Party slots (1-based). VB6 had 35 (<c>MAX_PARTYS</c>); with 95 players a 36th two-player party wrote into
    /// party 0. There is now room for every player to be in a party.
    /// </summary>
    private readonly Party[] _parties;

    public PartyService(
        ClientSessions sessions,
        GamePackets packets,
        PlayerStats stats,
        Combat combat,
        SpellService spells,
        Inventory inventory,
        Progression progression,
        ILoggerFactory loggers)
    {
        _sessions = sessions;
        _packets = packets;
        _stats = stats;
        _chatLog = loggers.CreateLogger("Orake.Chat");
        _parties = GameConstants.OneBased<Party>(Math.Max(1, sessions.Capacity / 2));

        combat.PartyOf = Members;
        combat.PartyMessage = (session, text, color) => PartyMsg(session.InParty, text, color);
        combat.PartyVitals += PartyVitals;
        spells.PartyVitals += PartyVitals;
        inventory.PartyVitals += PartyVitals;
        progression.PartyVitals += PartyVitals;
    }

    public Party? Get(int partyNum) => partyNum >= 1 && partyNum < _parties.Length ? _parties[partyNum] : null;

    /// <summary>The session's party members in party order (the session included), or empty.</summary>
    public IReadOnlyList<ClientSession> Members(ClientSession session)
    {
        if (Get(session.InParty) is not { } party)
        {
            return [];
        }

        var members = new List<ClientSession>(party.MemberCount);
        for (var i = 1; i <= party.MemberCount; i++)
        {
            if (_sessions[party.Members[i]] is { } member)
            {
                members.Add(member);
            }
        }

        return members;
    }

    /// <summary>A pending request from this player that still counts (the sender is still in game).</summary>
    public bool IsPending(ClientSession? from) => from is not null && _sessions.IsCurrent(from) && from.IsPlaying;

    // ---------------------------------------------------------------------------------------------
    // Invitations
    // ---------------------------------------------------------------------------------------------

    /// <summary>VB6 <c>HandlePartyRequest</c> + <c>Party_Invite</c>: invites the current player target.</summary>
    public void Invite(ClientSession session)
    {
        if (!session.IsPlaying || session.TargetType != TargetType.Player || session.Target == session.Slot)
        {
            return;
        }

        if (_sessions[session.Target] is not { IsPlaying: true } target || target.Map != session.Map)
        {
            return;
        }

        if (IsPending(session.PartyInvite) || IsPending(session.TradeRequest))
        {
            _packets.BattleMsg(session, "You cannot send party invitations right now.", ChatColor.BrightRed);
            return;
        }

        if (IsPending(target.PartyInvite) || IsPending(target.TradeRequest))
        {
            _packets.BattleMsg(session, "This player is busy.", ChatColor.BrightRed);
            return;
        }

        if (target.InParty > 0)
        {
            _packets.BattleMsg(session, "This player is already in a party.", ChatColor.BrightRed);
            return;
        }

        if (Get(session.InParty) is { } party)
        {
            if (party.Leader != session.Slot)
            {
                _packets.BattleMsg(session, "You are not the party leader.", ChatColor.BrightRed);
                return;
            }

            if (Array.IndexOf(party.Members, 0, 1) < 0)
            {
                _packets.BattleMsg(session, "Party is full.", ChatColor.BrightRed);
                return;
            }
        }

        var p = ClientSessions.Packet(ServerPacket.PartyInvite, session.Name.Length + 8);
        p.WriteString(session.Name);
        ClientSessions.SendTo(target, p);
        target.PartyInvite = session;
        _packets.BattleMsg(session, "Invitation sent.", ChatColor.Pink);
    }

    /// <summary>
    /// VB6 <c>Party_InviteAccept</c>: joins the inviter's party, or makes a new one with the inviter as leader.
    /// VB6 left the invitation set when joining an existing party or when the party was full, which kept the
    /// player "busy" (no invitations sent or received) until they left a party.
    /// </summary>
    public void Accept(ClientSession session)
    {
        var inviter = session.PartyInvite;
        session.PartyInvite = null;
        if (!session.IsPlaying || !IsPending(inviter) || session.InParty > 0)
        {
            return;
        }

        if (Get(inviter!.InParty) is { } party)
        {
            var free = Array.IndexOf(party.Members, 0, 1);
            if (free < 0)
            {
                _packets.BattleMsg(inviter, "Party is full.", ChatColor.BrightRed);
                _packets.BattleMsg(session, "Party is full.", ChatColor.BrightRed);
                return;
            }

            party.Members[free] = session.Slot;
            CountMembers(party);
            SendUpdate(party);
            SendVitals(party, session);
            PartyMsg(inviter.InParty, session.Name + " has joined the party.", ChatColor.Pink);
            session.InParty = inviter.InParty;
            return;
        }

        var partyNum = Array.FindIndex(_parties, 1, x => x.Leader <= 0);
        if (partyNum < 0)
        {
            _packets.BattleMsg(inviter, "Party is full.", ChatColor.BrightRed);
            _packets.BattleMsg(session, "Party is full.", ChatColor.BrightRed);
            return;
        }

        party = _parties[partyNum];
        party.MemberCount = 2;
        party.Leader = inviter.Slot;
        party.Members[1] = inviter.Slot;
        party.Members[2] = session.Slot;
        SendUpdate(party);
        SendVitals(party, inviter);
        SendVitals(party, session);
        PartyMsg(partyNum, "Party created.", ChatColor.BrightGreen);
        PartyMsg(partyNum, inviter.Name + " has joined the party.", ChatColor.Pink);
        PartyMsg(partyNum, session.Name + " has joined the party.", ChatColor.Pink);
        inviter.InParty = partyNum;
        session.InParty = partyNum;
    }

    /// <summary>VB6 <c>Party_InviteDecline</c>.</summary>
    public void Decline(ClientSession session)
    {
        var inviter = session.PartyInvite;
        if (IsPending(inviter))
        {
            _packets.BattleMsg(inviter!, session.Name + " has declined to join the party.", ChatColor.BrightRed);
        }

        _packets.BattleMsg(session, "You declined to join the party.", ChatColor.BrightRed);
        session.PartyInvite = null;
    }

    // ---------------------------------------------------------------------------------------------
    // Leaving
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// VB6 <c>Party_PlayerLeave</c>: with more than two members the player leaves (the next member becomes
    /// leader if needed), otherwise the party is disbanded.
    /// </summary>
    public void Leave(ClientSession session)
    {
        var partyNum = session.InParty;
        if (Get(partyNum) is not { } party)
        {
            return;
        }

        CountMembers(party);
        if (party.MemberCount > 2)
        {
            if (party.Leader == session.Slot)
            {
                for (var i = 1; i <= GameConstants.MaxPartyMembers; i++)
                {
                    if (party.Members[i] > 0 && party.Members[i] != session.Slot)
                    {
                        party.Leader = party.Members[i];
                        // Kept: VB6's odd text. It named the player in *slot* i; this names the new leader.
                        PartyMsg(partyNum, NameOf(party.Leader) + " You have left the party.", ChatColor.BrightBlue);
                        break;
                    }
                }
            }

            PartyMsg(partyNum, session.Name + " left the party.", ChatColor.BrightRed);
            var index = Array.IndexOf(party.Members, session.Slot, 1);
            if (index > 0)
            {
                party.Members[index] = 0;
            }

            session.InParty = 0;
            session.PartyInvite = null;
            CountMembers(party);
            SendUpdate(party);
            SendUpdateTo(session);
            return;
        }

        PartyMsg(partyNum, "Party disbanded.", ChatColor.BrightRed);
        for (var i = 1; i <= GameConstants.MaxPartyMembers; i++)
        {
            if (_sessions[party.Members[i]] is { } member && member.InParty == partyNum)
            {
                member.PartyInvite = null;
                member.InParty = 0;
                SendUpdateTo(member);
            }
        }

        party.Clear();
    }

    // ---------------------------------------------------------------------------------------------
    // Messages and packets
    // ---------------------------------------------------------------------------------------------

    /// <summary>VB6 <c>PartyMsg</c>: a message to every member in game.</summary>
    public void PartyMsg(int partyNum, string message, ChatColor color)
    {
        if (Get(partyNum) is not { } party)
        {
            return;
        }

        for (var i = 1; i <= GameConstants.MaxPartyMembers; i++)
        {
            if (_sessions[party.Members[i]] is { IsPlaying: true } member)
            {
                _packets.PlayerMsg(member, message, color);
            }
        }
    }

    /// <summary>
    /// VB6 <c>PartyChatMsg</c>. VB6 checked only one entry of each member's block list (the one at the member's
    /// party position); the whole list is checked now.
    /// </summary>
    public void Chat(ClientSession session, string message)
    {
        if (!session.IsPlaying)
        {
            return;
        }

        if (Get(session.InParty) is not { } party)
        {
            _packets.BattleMsg(session, "You are not in a party.", ChatColor.BrightRed);
            return;
        }

        for (var i = 1; i <= GameConstants.MaxPartyMembers; i++)
        {
            if (_sessions[party.Members[i]] is not { IsPlaying: true } member)
            {
                continue;
            }

            var blocked = member.Account!.BlockedPlayers.Skip(1)
                .Any(b => string.Equals(VbString.TrimToNull(b), session.Name, StringComparison.OrdinalIgnoreCase));
            if (!blocked)
            {
                _packets.PlayerMsg(member, "[Party] " + session.Name + ": " + message, ChatColor.Pink);
            }
        }

        _chatLog.LogInformation("(Party) {Name}: {Message}", session.Name, message);
    }

    /// <summary>VB6 <c>SendPartyVitals</c> for a member, if they are in a party.</summary>
    public void PartyVitals(ClientSession session)
    {
        if (Get(session.InParty) is { } party)
        {
            SendVitals(party, session);
        }
    }

    private void SendVitals(Party party, ClientSession session)
    {
        if (session.Character is not { } c)
        {
            return;
        }

        var p = ClientSessions.Packet(ServerPacket.PartyVitals, 24);
        p.WriteInt32(session.Slot);
        foreach (var vital in new[] { Vital.Hp, Vital.Mp })
        {
            p.WriteInt32(_stats.MaxVital(session, vital));
            p.WriteInt32(c.Vitals[(int)vital]);
        }

        SendToParty(party, p);
    }

    /// <summary>VB6 <c>SendPartyUpdate</c>.</summary>
    private void SendUpdate(Party party) => SendToParty(party, UpdatePacket(party));

    /// <summary>VB6 <c>SendPartyUpdateTo</c>: the player's party, or "no party".</summary>
    private void SendUpdateTo(ClientSession session)
    {
        if (Get(session.InParty) is { } party)
        {
            ClientSessions.SendTo(session, UpdatePacket(party));
            return;
        }

        var p = ClientSessions.Packet(ServerPacket.PartyUpdate, 5);
        p.WriteByte(0);
        ClientSessions.SendTo(session, p);
    }

    private static Common.Networking.PacketWriter UpdatePacket(Party party)
    {
        var p = ClientSessions.Packet(ServerPacket.PartyUpdate, 13 + (GameConstants.MaxPartyMembers * 4));
        p.WriteByte(1);
        p.WriteInt32(party.Leader);
        for (var i = 1; i <= GameConstants.MaxPartyMembers; i++)
        {
            p.WriteInt32(party.Members[i]);
        }

        p.WriteInt32(party.MemberCount);
        return p;
    }

    /// <summary>VB6 <c>SendDataToParty</c>: members 1..MemberCount, in game or not.</summary>
    private void SendToParty(Party party, Common.Networking.PacketWriter packet)
    {
        for (var i = 1; i <= party.MemberCount; i++)
        {
            if (_sessions[party.Members[i]] is { } member)
            {
                ClientSessions.SendTo(member, packet);
            }
        }
    }

    /// <summary>VB6 <c>Party_CountMembers</c>: moves members down over gaps and counts them.</summary>
    private static void CountMembers(Party party)
    {
        var members = party.Members.Skip(1).Where(m => m > 0).ToList();
        Array.Clear(party.Members, 0, party.Members.Length);
        for (var i = 0; i < members.Count; i++)
        {
            party.Members[i + 1] = members[i];
        }

        party.MemberCount = members.Count;
    }

    private string NameOf(int slot) => _sessions[slot]?.Name ?? string.Empty;
}
