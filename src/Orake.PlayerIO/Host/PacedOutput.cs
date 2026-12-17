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

        var message = new MemoryStream();
        while (message.Length < MaxMessageBytes)
        {
            if (_partial is null)
            {
                if (_pending.Count == 0)
                {
                    break;
                }

                _partial = _pending.Dequeue();
                _partialOffset = 0;
            }

            var count = (int)Math.Min(_partial.Length - _partialOffset, MaxMessageBytes - message.Length);
            message.Write(_partial, _partialOffset, count);
            _partialOffset += count;
            _pendingBytes -= count;
            if (_partialOffset == _partial.Length)
            {
                _partial = null;
            }
        }

        return message.ToArray();
    }
}
