#if !NETFRAMEWORK
using System.Net.Sockets;
using System.Net.WebSockets;
#endif

namespace Orake.Common.Networking;

/// <summary>
/// A connection carrying length-prefixed packets over a TCP socket or a WebSocket. Receiving runs on its own task
/// and hands each packet to a callback; sending is synchronous and meant to be called from a single owner (the
/// server's event loop).
/// </summary>
public sealed class PacketConnection : IDisposable
{
    private readonly IPacketTransport _transport;
    private readonly FrameDecoder _decoder;
    private int _closed;

#if !NETFRAMEWORK
    public PacketConnection(int slot, Socket socket, int maxFrameLength = FrameDecoder.DefaultMaxFrameLength)
        : this(slot, new SocketTransport(socket), () => maxFrameLength)
    {
    }

    /// <summary>A connection whose packet size limit is read for every packet.</summary>
    public PacketConnection(int slot, Socket socket, Func<int> maxFrameLength)
        : this(slot, new SocketTransport(socket), maxFrameLength)
    {
    }
#endif

    /// <summary>A connection over any transport, whose packet size limit is read for every packet.</summary>
    public PacketConnection(int slot, IPacketTransport transport, Func<int> maxFrameLength)
    {
        Slot = slot;
        _transport = transport;
        _decoder = new FrameDecoder(maxFrameLength);
    }

    public int Slot { get; }

    /// <summary>IP and port.</summary>
    public string RemoteAddress => _transport.RemoteAddress;

    public string RemoteIp => _transport.RemoteIp;

    public bool IsOpen => Volatile.Read(ref _closed) == 0;

    /// <summary>Why the connection ended, if it was because of a protocol error.</summary>
    public string? CloseReason { get; private set; }

#if !NETFRAMEWORK
    /// <summary>Reads packets until the connection ends; the returned task never throws.</summary>
    public async Task ReceiveLoopAsync(Func<byte[], ValueTask> onPacket, CancellationToken cancellationToken)
    {
        var buffer = new byte[16 * 1024];
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var read = await _transport.ReceiveAsync(buffer, cancellationToken);
                if (read == 0)
                {
                    return;
                }

                _decoder.Append(buffer.AsSpan(0, read));
                while (_decoder.TryReadFrame(out var payload))
                {
                    await onPacket(payload);
                }
            }
        }
        catch (InvalidDataException ex)
        {
            CloseReason = ex.Message;
        }
        catch (Exception ex) when (ex is SocketException or WebSocketException or ObjectDisposedException or OperationCanceledException)
        {
            // Connection ended or was closed locally. The caller handles cleanup.
        }
    }
#endif

    /// <summary>Sends an already framed packet. Returns false (and closes) if the transport fails.</summary>
    public bool Send(byte[] framedPacket)
    {
        if (!IsOpen)
        {
            return false;
        }

        if (_transport.Send(framedPacket))
        {
            return true;
        }

        Dispose();
        return false;
    }

    public bool Send(PacketWriter packet) => Send(FrameDecoder.Frame(packet.WrittenSpan));

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _closed, 1) != 0)
        {
            return;
        }

        _transport.Dispose();
    }
}
