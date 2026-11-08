namespace Orake.GameServer.Networking;

/// <summary>Per-player state for Poison Wars (VB6 <c>tempplayer.PoisonWarsCangetHit</c> / <c>PoisonWarsGraceTimer</c>).</summary>
public sealed partial class ClientSession
{
    /// <summary>0 during the 5.5-second grace period after joining Poison Wars; arrows only hit players with 1.</summary>
    public byte PoisonWarsCanGetHit;
    public long PoisonWarsGraceTimer;
}
