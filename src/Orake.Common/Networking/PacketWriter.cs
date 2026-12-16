using System.Buffers;
using System.Buffers.Binary;
using Orake.Common.Text;

namespace Orake.Common.Networking;

/// <summary>
/// Writes packet bodies in the legacy wire format (little-endian; VB6 Integer = Int16, Long = Int32;
/// strings are an Int32 byte count followed by ANSI bytes).
/// </summary>
public sealed class PacketWriter
{
    private readonly ArrayBufferWriter<byte> _buffer;

    public PacketWriter(int initialCapacity = 256)
    {
        _buffer = new ArrayBufferWriter<byte>(initialCapacity);
    }

    /// <summary>Starts a packet with its Int32 message id.</summary>
    public static PacketWriter ForMessage<TMessage>(TMessage messageId, int initialCapacity = 256)
        where TMessage : struct, IConvertible // an enum; System.Enum itself is off-limits to Player.IO room code
    {
        var writer = new PacketWriter(initialCapacity);
        writer.WriteInt32(Convert.ToInt32(messageId));
        return writer;
    }

    public int Length => _buffer.WrittenCount;

    public ReadOnlySpan<byte> WrittenSpan => _buffer.WrittenSpan;

    public void WriteByte(byte value)
    {
        _buffer.GetSpan(1)[0] = value;
        _buffer.Advance(1);
    }

    public void WriteBool(bool value) => WriteByte(value ? (byte)1 : (byte)0);

    public void WriteInt16(short value)
    {
        BinaryPrimitives.WriteInt16LittleEndian(_buffer.GetSpan(2), value);
        _buffer.Advance(2);
    }

    public void WriteInt32(int value)
    {
        BinaryPrimitives.WriteInt32LittleEndian(_buffer.GetSpan(4), value);
        _buffer.Advance(4);
    }

    public void WriteBytes(ReadOnlySpan<byte> bytes) => _buffer.Write(bytes);

    public void WriteString(string? value)
    {
        value ??= string.Empty;
        var byteCount = VbString.Ansi.GetByteCount(value);
        WriteInt32(byteCount);
        if (byteCount == 0)
        {
            return;
        }

        VbString.Ansi.GetBytes(value, _buffer.GetSpan(byteCount));
        _buffer.Advance(byteCount);
    }

    public byte[] ToArray() => _buffer.WrittenSpan.ToArray();
}
