namespace Orake.GameServer.Networking;

public sealed partial class ClientSession
{
    /// <summary>
    /// Base class of the class choice offered with SNewClass (0 = none). A NewClass packet is only accepted
    /// while an offer is open.
    /// </summary>
    public byte OfferedNewClass;
}
