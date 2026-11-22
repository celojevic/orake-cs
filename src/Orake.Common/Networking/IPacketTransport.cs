namespace Orake.Common.Networking;

/// <summary>
/// The byte stream under a <see cref="PacketConnection"/>: a TCP socket or a WebSocket. Both carry the same
/// length-prefixed packets, so framing and packet handling don't depend on the transport.
/// </summary>
public interface IPacketTransport : IDisposable
{
    /// <summary>IP and port.</summary>
    string RemoteAddress { get; }

    string RemoteIp { get; }

    /// <summary>Reads the next bytes of the stream. Returns 0 when the peer closed the connection.</summary>
    ValueTask<int> ReceiveAsync(Memory<byte> buffer, CancellationToken cancellationToken);

    /// <summary>Sends one framed packet without waiting for the peer. Returns false if the transport failed.</summary>
    bool Send(byte[] framedPacket);
}
