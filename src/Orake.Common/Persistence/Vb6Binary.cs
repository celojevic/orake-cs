using System.Buffers;
using System.Buffers.Binary;
using Orake.Common.Text;

namespace Orake.Common.Persistence;

/// <summary>
/// A record stored with VB6 <c>Put</c>/<c>Get</c> in Binary mode. <see cref="Visit"/> lists the fields once,
/// in file order; the same method is used for reading and writing, so the two can never disagree.
/// </summary>
public interface IVb6Record
{
    void Visit(IVb6Visitor visitor);
}

/// <summary>
/// Reads or writes one field at a time using VB6 Binary-mode layout: packed (no alignment), little-endian.
/// </summary>
public interface IVb6Visitor
{
    bool IsReading { get; }

    void Byte(ref byte value);

    /// <summary>VB6 Boolean: 2 bytes, True = -1.</summary>
    void Boolean(ref bool value);

    /// <summary>VB6 Integer.</summary>
    void Int16(ref short value);

    /// <summary>VB6 Long (also enums).</summary>
    void Int32(ref int value);

    /// <summary>VB6 Single.</summary>
    void Single(ref float value);

    /// <summary>VB6 Double.</summary>
    void Double(ref double value);

    /// <summary>VB6 <c>String * length</c>: exactly <paramref name="length"/> ANSI bytes, no prefix.</summary>
    void FixedString(ref string value, int length);

    /// <summary>A variable-length String inside a UDT: UInt16 byte count, then ANSI bytes.</summary>
    void String(ref string value);

    /// <summary>
    /// Descriptor VB6 writes for a dynamic array inside a UDT: Int16 dimension count, then per dimension an
    /// Int32 element count and an Int32 lower bound. Only 1-dimensional arrays are supported.
    /// </summary>
    void ArrayDescriptor(ref int lowerBound, ref int count);

    /// <summary>
    /// A nested UDT. Always use this instead of calling <c>record.Visit</c> directly: the in-memory layout
    /// (<see cref="Vb6MemoryWriter"/>) aligns and pads nested records.
    /// </summary>
    void Record(IVb6Record record);
}

public static class Vb6Binary
{
    public static T Read<T>(ReadOnlySpan<byte> data) where T : IVb6Record, new()
    {
        var record = new T();
        Read(data, record);
        return record;
    }

    public static void Read(ReadOnlySpan<byte> data, IVb6Record record)
    {
        var reader = new Vb6Reader(data.ToArray());
        record.Visit(reader);
    }

    public static byte[] Write(IVb6Record record)
    {
        var writer = new Vb6Writer();
        record.Visit(writer);
        return writer.ToArray();
    }

    public static byte[] Write(params IVb6Record[] records)
    {
        var writer = new Vb6Writer();
        foreach (var record in records)
        {
            record.Visit(writer);
        }

        return writer.ToArray();
    }

    // Helpers for arrays (VB6 writes fixed-size arrays inside a UDT as consecutive elements).

    public static void Bytes(this IVb6Visitor visitor, byte[] values, int from, int to)
    {
        for (var i = from; i <= to; i++)
        {
            visitor.Byte(ref values[i]);
        }
    }

    public static void Int16s(this IVb6Visitor visitor, short[] values, int from, int to)
    {
        for (var i = from; i <= to; i++)
        {
            visitor.Int16(ref values[i]);
        }
    }

    public static void Int32s(this IVb6Visitor visitor, int[] values, int from, int to)
    {
        for (var i = from; i <= to; i++)
        {
            visitor.Int32(ref values[i]);
        }
    }

    public static void Doubles(this IVb6Visitor visitor, double[] values, int from, int to)
    {
        for (var i = from; i <= to; i++)
        {
            visitor.Double(ref values[i]);
        }
    }

    public static void FixedStrings(this IVb6Visitor visitor, string[] values, int length, int from, int to)
    {
        for (var i = from; i <= to; i++)
        {
            visitor.FixedString(ref values[i], length);
        }
    }

    /// <summary>Visits records in place. Classes only: a struct element would be visited as a copy and never filled.</summary>
    public static void Records<T>(this IVb6Visitor visitor, T[] values, int from, int to) where T : class, IVb6Record
    {
        for (var i = from; i <= to; i++)
        {
            visitor.Record(values[i]);
        }
    }
}

/// <summary>
/// Reads VB6 Binary-mode data. Like VB6 <c>Get</c>, reading past the end of the file yields zeros
/// (so short or empty files load as cleared records).
/// </summary>
public sealed class Vb6Reader : IVb6Visitor
{
    private readonly byte[] _data;
    private int _position;

    public Vb6Reader(byte[] data)
    {
        _data = data;
    }

    public bool IsReading => true;

    public bool IsAtEnd => _position >= _data.Length;

    public void Byte(ref byte value) => value = Take(1)[0];

    public void Boolean(ref bool value) => value = BinaryPrimitives.ReadInt16LittleEndian(Take(2)) != 0;

    public void Int16(ref short value) => value = BinaryPrimitives.ReadInt16LittleEndian(Take(2));

    public void Int32(ref int value) => value = BinaryPrimitives.ReadInt32LittleEndian(Take(4));

    public void Single(ref float value) => value = BinaryPrimitives.ReadSingleLittleEndian(Take(4));

    public void Double(ref double value) => value = BinaryPrimitives.ReadDoubleLittleEndian(Take(8));

    public void FixedString(ref string value, int length) => value = VbString.Ansi.GetString(Take(length));

    public void String(ref string value)
    {
        var length = BinaryPrimitives.ReadUInt16LittleEndian(Take(2));
        value = VbString.Ansi.GetString(Take(length));
    }

    public void Record(IVb6Record record) => record.Visit(this);

    public void ArrayDescriptor(ref int lowerBound, ref int count)
    {
        var dimensions = BinaryPrimitives.ReadInt16LittleEndian(Take(2));
        if (dimensions == 0)
        {
            lowerBound = 0;
            count = 0;
            return;
        }

        if (dimensions != 1)
        {
            throw new InvalidDataException($"Only 1-dimensional dynamic arrays are supported (found {dimensions}).");
        }

        count = BinaryPrimitives.ReadInt32LittleEndian(Take(4));
        lowerBound = BinaryPrimitives.ReadInt32LittleEndian(Take(4));
        if (count < 0)
        {
            throw new InvalidDataException($"Invalid dynamic array length {count}.");
        }
    }

    /// <summary>Returns the next bytes, zero-filled past the end of the data.</summary>
    private ReadOnlySpan<byte> Take(int count)
    {
        if (count == 0)
        {
            return [];
        }

        var available = Math.Clamp(_data.Length - _position, 0, count);
        ReadOnlySpan<byte> result;
        if (available == count)
        {
            result = _data.AsSpan(_position, count);
        }
        else
        {
            var padded = new byte[count];
            if (available > 0)
            {
                _data.AsSpan(_position, available).CopyTo(padded);
            }

            result = padded;
        }

        _position += count;
        return result;
    }
}

public sealed class Vb6Writer : IVb6Visitor
{
    private readonly ArrayBufferWriter<byte> _buffer = new(1024);

    public bool IsReading => false;

    public void Byte(ref byte value)
    {
        _buffer.GetSpan(1)[0] = value;
        _buffer.Advance(1);
    }

    public void Boolean(ref bool value) => WriteInt16(value ? (short)-1 : (short)0);

    public void Int16(ref short value) => WriteInt16(value);

    public void Int32(ref int value) => WriteInt32(value);

    public void Single(ref float value)
    {
        BinaryPrimitives.WriteSingleLittleEndian(_buffer.GetSpan(4), value);
        _buffer.Advance(4);
    }

    public void Double(ref double value)
    {
        BinaryPrimitives.WriteDoubleLittleEndian(_buffer.GetSpan(8), value);
        _buffer.Advance(8);
    }

    public void FixedString(ref string value, int length)
    {
        var span = _buffer.GetSpan(length)[..length];
        span.Clear();
        var text = VbString.ToFixed(value, length);
        VbString.Ansi.GetBytes(text, span);
        _buffer.Advance(length);
    }

    public void String(ref string value)
    {
        value ??= string.Empty;
        var count = VbString.Ansi.GetByteCount(value);
        if (count > ushort.MaxValue)
        {
            throw new InvalidDataException("String is too long for the VB6 file format.");
        }

        BinaryPrimitives.WriteUInt16LittleEndian(_buffer.GetSpan(2), (ushort)count);
        _buffer.Advance(2);
        VbString.Ansi.GetBytes(value, _buffer.GetSpan(count));
        _buffer.Advance(count);
    }

    public void Record(IVb6Record record) => record.Visit(this);

    public void ArrayDescriptor(ref int lowerBound, ref int count)
    {
        WriteInt16(1);
        WriteInt32(count);
        WriteInt32(lowerBound);
    }

    public byte[] ToArray() => _buffer.WrittenSpan.ToArray();

    private void WriteInt16(short value)
    {
        BinaryPrimitives.WriteInt16LittleEndian(_buffer.GetSpan(2), value);
        _buffer.Advance(2);
    }

    private void WriteInt32(int value)
    {
        BinaryPrimitives.WriteInt32LittleEndian(_buffer.GetSpan(4), value);
        _buffer.Advance(4);
    }
}
