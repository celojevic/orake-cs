using System.Net.WebSockets;
using System.Threading.Channels;

namespace Orake.Common.Networking;

/// <summary>
/// A WebSocket carrying the same byte stream as the TCP protocol: binary messages hold length-prefixed packets,
/// and packet boundaries don't have to line up with message boundaries. Each packet sent is one binary message.
/// Text messages are a protocol error.
/// </summary>
/// <remarks>
/// A WebSocket allows one send at a time, so sends go through a queue drained by a background task. A peer
/// that lets the queue fill up (stops reading) is disconnected, like a TCP send that times out.
/// </remarks>
public sealed class WebSocketTransport : IPacketTransport
{
    /// <summary>Packets that may wait to be sent before the peer counts as stuck.</summary>
    public const int MaxQueuedPackets = 4096;

    private readonly WebSocket _socket;
    private readonly Channel<byte[]> _outgoing = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(MaxQueuedPackets)
    {
        SingleReader = true,
        FullMode = BoundedChannelFullMode.Wait,
    });
    private readonly CancellationTokenSource _closing = new();
    private readonly Task _sendLoop;
    private int _disposed;

    public WebSocketTransport(WebSocket socket, string remoteAddress, string remoteIp)
    {
        _socket = socket;
        RemoteAddress = remoteAddress;
        RemoteIp = remoteIp;
        _sendLoop = Task.Run(SendLoopAsync);
    }

    public string RemoteAddress { get; }

    public string RemoteIp { get; }

    /// <summary>Completes once the transport is closed and the send loop has stopped.</summary>
    public Task Completion => _sendLoop;

    public async ValueTask<int> ReceiveAsync(Memory<byte> buffer, CancellationToken cancellationToken)
    {
        while (true)
        {
            var result = await _socket.ReceiveAsync(buffer, cancellationToken);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                return 0;
            }

            if (result.MessageType != WebSocketMessageType.Binary)
            {
                throw new InvalidDataException("WebSocket clients must send binary messages.");
            }

            if (result.Count > 0)
            {
                return result.Count;
            }
        }
    }

    public bool Send(byte[] framedPacket)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return false;
        }

        if (_outgoing.Writer.TryWrite(framedPacket))
        {
            return true;
        }

        Dispose(); // queue full: the peer stopped reading
        return false;
    }

    private async Task SendLoopAsync()
    {
        try
        {
            await foreach (var packet in _outgoing.Reader.ReadAllAsync(_closing.Token))
            {
                await _socket.SendAsync(packet, WebSocketMessageType.Binary, endOfMessage: true, _closing.Token);
            }
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or ObjectDisposedException)
        {
        }
        finally
        {
            await CloseSocketAsync();
        }
    }

    /// <summary>
    /// Sends the close frame and lets the connection end normally. Aborting after a successful close would reset
    /// the TCP connection, and a reset can discard the close frame before the peer reads it; so abort only when
    /// closing failed.
    /// </summary>
    private async Task CloseSocketAsync()
    {
        var closed = _socket.State is WebSocketState.Closed or WebSocketState.CloseSent;
        try
        {
            if (_socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await _socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, timeout.Token);
                closed = true;
            }
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or ObjectDisposedException)
        {
        }
        finally
        {
            if (!closed)
            {
                _socket.Abort();
            }

            _socket.Dispose();
        }
    }

    /// <summary>Stops accepting packets; packets already queued are still sent before the socket closes.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _outgoing.Writer.TryComplete();
        _closing.CancelAfter(TimeSpan.FromSeconds(5));
    }
}
