namespace Orake.GameServer.Networking;

public sealed partial class ClientSession
{
    /// <summary>
    /// The sub-event of <see cref="CurrentEvent"/> last shown to the client (a message or a menu), used to check the
    /// option the client picks next.
    /// </summary>
    public int EventStep;
}
