using System.Threading.Channels;
using Orake.Common.Networking;

namespace Orake.Client.Core.Networking;

/// <summary>
/// The game's byte stream over a message service (Player.IO): the service hands received chunks to
/// <see cref="Receive"/>, and sends go out through the given function, one framed packet per message.
/// </summary>
public sealed class MessageTransport : IPacketTransport
{
    private readonly Channel<byte[]> _received = Channel.CreateUnbounded<byte[]>(new UnboundedChannelOptions { SingleReader = true });
    private readonly Func<byte[], bool> _send;
    private readonly Action _close;
    private byte[] _current = [];
    private int _offset;
    private int _closed;

    /// <param name="send">Sends one chunk; false once the connection is gone.</param>
    /// <param name="close">Closes the underlying connection.</param>
    public MessageTransport(string remoteAddress, Func<byte[], bool> send, Action close)
    {
        RemoteAddress = remoteAddress;
        RemoteIp = remoteAddress;
        _send = send;
        _close = close;
    }

    public string RemoteAddress { get; }

    public string RemoteIp { get; }

    /// <summary>Data from the server, in order.</summary>
    public void Receive(byte[] chunk) => _received.Writer.TryWrite(chunk);

    /// <summary>The service closed the connection; the reader sees the end of the stream.</summary>
    public void Disconnected() => _received.Writer.TryComplete();

    public async ValueTask<int> ReceiveAsync(Memory<byte> buffer, CancellationToken cancellationToken)
    {
        while (_offset >= _current.Length)
        {
            if (!await _received.Reader.WaitToReadAsync(cancellationToken) || !_received.Reader.TryRead(out var next))
            {
                return 0;
            }

            _current = next;
            _offset = 0;
        }

        var count = Math.Min(buffer.Length, _current.Length - _offset);
        _current.AsMemory(_offset, count).CopyTo(buffer);
        _offset += count;
        return count;
    }

    public bool Send(byte[] framedPacket) => Volatile.Read(ref _closed) == 0 && _send(framedPacket);

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _closed, 1) != 0)
        {
            return;
        }

        _received.Writer.TryComplete();
        _close();
    }
}
