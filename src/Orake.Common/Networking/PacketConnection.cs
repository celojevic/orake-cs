using System.Net.Sockets;

namespace Orake.Common.Networking;

/// <summary>
/// A TCP connection carrying length-prefixed packets. Receiving runs on its own task and hands each packet to
/// a callback; sending is synchronous and meant to be called from a single owner (the server's event loop).
/// </summary>
public sealed class PacketConnection : IDisposable
{
    private readonly Socket _socket;
    private readonly FrameDecoder _decoder;
    private int _closed;

    public PacketConnection(int slot, Socket socket, int maxFrameLength = FrameDecoder.DefaultMaxFrameLength)
        : this(slot, socket, () => maxFrameLength)
    {
    }

    /// <summary>A connection whose packet size limit is read for every packet.</summary>
    public PacketConnection(int slot, Socket socket, Func<int> maxFrameLength)
    {
        Slot = slot;
        _socket = socket;
        _socket.NoDelay = true;
        _socket.SendTimeout = 5000;
        _decoder = new FrameDecoder(maxFrameLength);
        RemoteAddress = socket.RemoteEndPoint?.ToString() ?? "unknown";
        RemoteIp = (socket.RemoteEndPoint as System.Net.IPEndPoint)?.Address.ToString() ?? "unknown";
    }

    public int Slot { get; }

    /// <summary>IP and port.</summary>
    public string RemoteAddress { get; }

    public string RemoteIp { get; }

    public bool IsOpen => Volatile.Read(ref _closed) == 0;

    /// <summary>Why the connection ended, if it was because of a protocol error.</summary>
    public string? CloseReason { get; private set; }

    /// <summary>Reads packets until the connection ends; the returned task never throws.</summary>
    public async Task ReceiveLoopAsync(Func<byte[], ValueTask> onPacket, CancellationToken cancellationToken)
    {
        var buffer = new byte[16 * 1024];
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var read = await _socket.ReceiveAsync(buffer, SocketFlags.None, cancellationToken);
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
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException or OperationCanceledException)
        {
            // Connection ended or was closed locally. The caller handles cleanup.
        }
    }

    /// <summary>Sends an already framed packet. Returns false (and closes) if the socket fails.</summary>
    public bool Send(byte[] framedPacket)
    {
        if (!IsOpen)
        {
            return false;
        }

        try
        {
            _socket.Send(framedPacket);
            return true;
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
        {
            Dispose();
            return false;
        }
    }

    public bool Send(PacketWriter packet) => Send(FrameDecoder.Frame(packet.WrittenSpan));

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _closed, 1) != 0)
        {
            return;
        }

        try
        {
            _socket.Shutdown(SocketShutdown.Both);
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
        {
        }

        _socket.Dispose();
    }
}
