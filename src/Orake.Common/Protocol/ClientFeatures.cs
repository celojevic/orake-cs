namespace Orake.Common.Protocol;

/// <summary>
/// What a client understands beyond the VB6 protocol. The ported clients send these after the version in the Login
/// packet; the VB6 client sends nothing there, so it gets the VB6 packets.
/// </summary>
[Flags]
public enum ClientFeatures
{
    None = 0,

    /// <summary>
    /// Entering the game sends its data compressed in one <see cref="ServerPacket.Bundle"/>, only the events that
    /// exist, and the character's event states in one <see cref="ServerPacket.EventStates"/>, instead of the VB6 3000
    /// packets for the 1000 events.
    /// </summary>
    CompactLogin = 1,
}
