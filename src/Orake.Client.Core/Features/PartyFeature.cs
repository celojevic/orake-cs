using Orake.Common.Networking;
using Orake.Common.Protocol;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.Core.Features;

/// <summary>
/// Parties (VB6 <c>HandlePartyInvite</c>, <c>HandlePartyUpdate</c>, <c>HandlePartyVitals</c>; <c>SendPartyRequest</c>,
/// <c>SendAcceptParty</c>, <c>SendDeclineParty</c>, <c>SendPartyLeave</c>, <c>SendPartyChatMsg</c>). The party itself is
/// <see cref="Core.State.ClientState.Party"/>.
/// </summary>
public sealed class PartyFeature(GameClient client) : ClientFeature(client)
{
    /// <summary>
    /// A player invited us to their party (VB6 <c>Dialogue "Party Invitation"</c>); answer with
    /// <see cref="SendAcceptParty"/> or <see cref="SendDeclineParty"/>. The argument is the inviter's name.
    /// </summary>
    public event Action<string>? Invited;

    /// <summary>The party changed (members, leader, or we're no longer in one).</summary>
    public event Action? Updated;

    /// <summary>A party member's vitals changed (their player slot); read <see cref="Core.State.ClientState.PartyVitals"/>.</summary>
    public event Action<int>? VitalsUpdated;

    public override void Register()
    {
        Handle(ServerPacket.PartyInvite, r => Invited?.Invoke(r.ReadString()));
        Handle(ServerPacket.PartyUpdate, HandlePartyUpdate);
        Handle(ServerPacket.PartyVitals, HandlePartyVitals);
    }

    // ---- Senders (VB6 modClientTCP) ----

    /// <summary>Invites the player we have targeted (the server uses our current target; VB6 right-click menu "[Party]").</summary>
    public void SendPartyRequest() => SendFlag(ClientPacket.PartyRequest);

    public void SendAcceptParty() => SendFlag(ClientPacket.AcceptParty);

    public void SendDeclineParty() => SendFlag(ClientPacket.DeclineParty);

    public void SendPartyLeave() => SendFlag(ClientPacket.PartyLeave);

    public void SendPartyChatMsg(string text)
    {
        var p = Packet(ClientPacket.PartyChatMsg, text.Length + 8);
        p.WriteString(text);
        Send(p);
    }

    private void SendFlag(ClientPacket id)
    {
        var p = Packet(id, 8);
        p.WriteByte(1);
        Send(p);
    }

    // ---- Handlers ----

    private void HandlePartyUpdate(PacketReader r)
    {
        var party = State.Party;
        if (r.ReadByte() == 0)
        {
            // VB6 ZeroMemory(Party): no party.
            party.Leader = 0;
            Array.Clear(party.Members);
            party.MemberCount = 0;
            Updated?.Invoke();
            return;
        }

        party.Leader = r.ReadInt32();
        for (var i = 1; i <= MaxPartyMembers; i++)
        {
            party.Members[i] = r.ReadInt32();
        }

        party.MemberCount = r.ReadInt32();
        Updated?.Invoke();
    }

    /// <summary>VB6 <c>HandlePartyVitals</c>: max and current for each vital (HP, MP) of one player.</summary>
    private void HandlePartyVitals(PacketReader r)
    {
        var playerNum = r.ReadInt32();
        if (playerNum < 1 || playerNum > MaxPlayers)
        {
            return;
        }

        var vitals = State.PartyVitals;
        for (var v = 1; v <= VitalCount; v++)
        {
            vitals.Max[playerNum, v] = r.ReadInt32();
            vitals.Current[playerNum, v] = r.ReadInt32();
        }

        VitalsUpdated?.Invoke(playerNum);
    }
}
