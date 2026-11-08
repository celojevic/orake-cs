using Orake.Common.Game;

namespace Orake.GameServer.Networking;

/// <summary>Trade and party state (VB6 <c>tempplayer.TradeOffer/AcceptTrade/TradeRequest/partyInvite</c>).</summary>
public sealed partial class ClientSession
{
    /// <summary>What this player offers in the open trade (1-based, one entry per inventory slot at most).</summary>
    public readonly TradeOffer[] TradeOffers = GameConstants.OneBased<TradeOffer>(GameConstants.MaxPlayerInventory);

    /// <summary>Pressed "accept" in the open trade.</summary>
    public bool AcceptTrade;

    /// <summary>
    /// The player who asked to trade with this one. VB6 kept a slot number, so a request could outlive the player
    /// and be accepted by whoever took the slot next; a reference is only honoured while that session is current.
    /// </summary>
    public ClientSession? TradeRequest;

    /// <summary>The player who invited this one to a party (VB6 <c>partyInvite</c>, same caveat as above).</summary>
    public ClientSession? PartyInvite;
}

/// <summary>One trade offer (VB6 <c>PlayerInvRec</c> used as slot + amount).</summary>
public sealed class TradeOffer
{
    /// <summary>Inventory slot offered (VB6 <c>Num</c>), 0 = empty.</summary>
    public int Slot;

    /// <summary>Amount offered.</summary>
    public int Value;

    /// <summary>The item that was in the slot when it was offered, checked again when the trade goes through.</summary>
    public int ItemNum;

    public void Clear()
    {
        Slot = 0;
        Value = 0;
        ItemNum = 0;
    }
}
