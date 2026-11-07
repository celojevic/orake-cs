using System.Net.Sockets;
using Orake.Common.Networking;

namespace Orake.MainServer.Networking;

/// <summary>
/// One connected game server. Receiving runs on its own task and posts packets to the hub;
/// sending is only done from the hub's loop.
/// </summary>
public sealed class GameServerConnection : IDisposable
{
    private readonly Socket _socket;
    private readonly FrameDecoder _decoder = new();
    private int _closed;

    public GameServerConnection(int slot, Socket socket)
    {
        Slot = slot;
        _socket = socket;
        _socket.NoDelay = true;
        _socket.SendTimeout = 5000;
        RemoteAddress = socket.RemoteEndPoint?.ToString() ?? "unknown";
    }

    public int Slot { get; }

    public string RemoteAddress { get; }

    public bool IsOpen => Volatile.Read(ref _closed) == 0;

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
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException or OperationCanceledException or InvalidDataException)
        {
            // Connection ended, was closed locally, or sent a corrupt stream. The caller handles cleanup.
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
