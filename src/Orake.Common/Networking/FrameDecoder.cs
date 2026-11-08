using System.Buffers.Binary;

namespace Orake.Common.Networking;

/// <summary>
/// Splits a TCP byte stream into packets. Each packet on the wire is an Int32 length followed by that many bytes.
/// </summary>
public sealed class FrameDecoder
{
    public const int DefaultMaxFrameLength = 8 * 1024 * 1024;

    private readonly Func<int> _maxFrameLength;
    private byte[] _buffer = new byte[8192];
    private int _start;
    private int _count;

    public FrameDecoder(int maxFrameLength = DefaultMaxFrameLength)
        : this(() => maxFrameLength)
    {
    }

    /// <summary>The limit is read for every packet, so it can depend on who is connected (e.g. staff).</summary>
    public FrameDecoder(Func<int> maxFrameLength)
    {
        _maxFrameLength = maxFrameLength;
    }

    public void Append(ReadOnlySpan<byte> data)
    {
        if (_start + _count + data.Length > _buffer.Length)
        {
            if (_count + data.Length > _buffer.Length)
            {
                var grown = new byte[Math.Max(_buffer.Length * 2, _count + data.Length)];
                _buffer.AsSpan(_start, _count).CopyTo(grown);
                _buffer = grown;
            }
            else
            {
                _buffer.AsSpan(_start, _count).CopyTo(_buffer);
            }

            _start = 0;
        }

        data.CopyTo(_buffer.AsSpan(_start + _count));
        _count += data.Length;
    }

    /// <summary>Returns the next complete packet body, if one has fully arrived.</summary>
    /// <exception cref="InvalidDataException">The stream announced an invalid length; the connection should be dropped.</exception>
    public bool TryReadFrame(out byte[] payload)
    {
        payload = [];
        if (_count < 4)
        {
            return false;
        }

        var length = BinaryPrimitives.ReadInt32LittleEndian(_buffer.AsSpan(_start, 4));
        if (length <= 0 || length > _maxFrameLength())
        {
            throw new InvalidDataException($"Invalid packet length {length}.");
        }

        if (_count - 4 < length)
        {
            return false;
        }

        payload = _buffer.AsSpan(_start + 4, length).ToArray();
        _start += 4 + length;
        _count -= 4 + length;
        if (_count == 0)
        {
            _start = 0;
        }

        return true;
    }

    /// <summary>Wraps a packet body with its Int32 length prefix.</summary>
    public static byte[] Frame(ReadOnlySpan<byte> payload)
    {
        var framed = new byte[4 + payload.Length];
        BinaryPrimitives.WriteInt32LittleEndian(framed, payload.Length);
        payload.CopyTo(framed.AsSpan(4));
        return framed;
    }
}
