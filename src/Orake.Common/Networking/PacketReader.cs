using System.Buffers.Binary;
using Orake.Common.Text;

namespace Orake.Common.Networking;

/// <summary>
/// Reads packet bodies in the legacy wire format. A read past the end returns a default value
/// and sets <see cref="HasFailed"/>, so a handler can drop a malformed packet after parsing it.
/// </summary>
public sealed class PacketReader
{
    private readonly ReadOnlyMemory<byte> _data;
    private int _position;

    public PacketReader(ReadOnlyMemory<byte> data)
    {
        _data = data;
    }

    public int Remaining => _data.Length - _position;

    public bool HasFailed { get; private set; }

    public byte ReadByte()
    {
        if (!Ensure(1))
        {
            return 0;
        }

        return _data.Span[_position++];
    }

    public bool ReadBool() => ReadByte() != 0;

    public short ReadInt16()
    {
        if (!Ensure(2))
        {
            return 0;
        }

        var value = BinaryPrimitives.ReadInt16LittleEndian(_data.Span.Slice(_position));
        _position += 2;
        return value;
    }

    public int ReadInt32()
    {
        if (!Ensure(4))
        {
            return 0;
        }

        var value = BinaryPrimitives.ReadInt32LittleEndian(_data.Span.Slice(_position));
        _position += 4;
        return value;
    }

    /// <summary>Reads a length-prefixed string. A zero or negative length yields an empty string.</summary>
    public string ReadString()
    {
        var length = ReadInt32();
        if (length <= 0 || !Ensure(length))
        {
            return string.Empty;
        }

        var value = VbString.Ansi.GetString(_data.Span.Slice(_position, length));
        _position += length;
        return value;
    }

    /// <summary>
    /// Reads a string into a VB6 <c>String * N</c> field. As in VB6, an empty string on the wire leaves
    /// the field at its declared default (N null chars); anything else is space-padded or truncated.
    /// </summary>
    public string ReadFixedString(int length)
    {
        var value = ReadString();
        return value.Length == 0 ? VbString.NewFixed(length) : VbString.ToFixed(value, length);
    }

    /// <summary>The bytes not read yet; reading then stops at the end.</summary>
    public ReadOnlyMemory<byte> ReadToEnd()
    {
        var rest = _data.Slice(_position);
        _position = _data.Length;
        return rest;
    }

    private bool Ensure(int count)
    {
        if (_data.Length - _position >= count)
        {
            return true;
        }

        HasFailed = true;
        _position = _data.Length;
        return false;
    }
}
