namespace Orake.PlayerIO.Host;

/// <summary>
/// What waits to be sent to one player: framed packets go in, and come out as messages of at most
/// <see cref="MaxMessageBytes"/>, one per room tick, cutting packets where a message is full (the stream is put
/// together again on the other side).
/// </summary>
public sealed class PacedOutput
{
    public const int MaxMessageBytes = 8 * 1024;

    private readonly Queue<byte[]> _pending = new();
    private int _pendingBytes;
    private byte[]? _partial;
    private int _partialOffset;

    /// <summary>Bytes queued and not yet sent.</summary>
    public int PendingBytes => _pendingBytes;

    public bool HasPending => _partial is not null || _pending.Count > 0;

    public void Add(byte[] framedPacket)
    {
        _pending.Enqueue(framedPacket);
        _pendingBytes += framedPacket.Length;
    }

    /// <summary>The next message: up to <see cref="MaxMessageBytes"/> of what is queued, or null when nothing is.</summary>
    public byte[]? Next()
    {
        if (!HasPending)
        {
            return null;
        }

        if (_partial is null && _pending.Count == 1 && _pendingBytes <= MaxMessageBytes)
        {
            _pendingBytes = 0;
            return _pending.Dequeue(); // one whole packet: it is the message
        }

        var message = new byte[Math.Min(_pendingBytes, MaxMessageBytes)];
        var length = 0;
        while (length < message.Length)
        {
            if (_partial is null)
            {
                _partial = _pending.Dequeue();
                _partialOffset = 0;
            }

            var count = Math.Min(_partial.Length - _partialOffset, message.Length - length);
            Array.Copy(_partial, _partialOffset, message, length, count);
            _partialOffset += count;
            length += count;
            if (_partialOffset == _partial.Length)
            {
                _partial = null;
            }
        }

        _pendingBytes -= message.Length;
        return message;
    }
}
