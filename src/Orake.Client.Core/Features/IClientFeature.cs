using Orake.Client.Core.State;
using Orake.Common.Networking;
using Orake.Common.Protocol;

namespace Orake.Client.Core.Features;

/// <summary>
/// One area of the client: the handlers for its server packets and the senders for its client packets. Handlers are
/// ported from VB6 <c>modHandleData</c>, senders from <c>modClientTCP</c> (and the modules that built packets inline).
/// </summary>
public interface IClientFeature
{
    /// <summary>Registers this feature's packet handlers with the client.</summary>
    void Register();
}

/// <summary>Shared plumbing for features.</summary>
public abstract class ClientFeature(GameClient client) : IClientFeature
{
    protected GameClient Client { get; } = client;

    protected ClientState State => Client.State;

    protected ClientEvents Events => Client.Events;

    public abstract void Register();

    protected void Handle(ServerPacket id, Action<PacketReader> handler) => Client.Register(id, handler);

    protected static PacketWriter Packet(ClientPacket id, int capacity = 64) => PacketWriter.ForMessage(id, capacity);

    protected void Send(PacketWriter packet) => Client.Send(packet);

    /// <summary>A player slot from a packet, or null when out of range (VB6 <c>If I &lt; 1 Or I &gt; MAX_PLAYERS Then Exit Sub</c>).</summary>
    protected ClientPlayer? PlayerAt(int index) =>
        index >= 1 && index < State.Players.Length ? State.Players[index] : null;
}
