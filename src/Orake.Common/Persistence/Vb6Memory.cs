using System.Buffers.Binary;
using System.Collections.Concurrent;

namespace Orake.Common.Persistence;

/// <summary>
/// Writes a record in the VB6 <b>in-memory</b> UDT layout: the bytes VB6 code produces with
/// <c>CopyMemory buf(0), ByVal VarPtr(udt), LenB(udt)</c>. The VB6 server sends items, NPCs, spells, shops,
/// resources, animations, quests and pet definitions to the client this way, so the client expects it exactly.
/// <para>
/// Layout rules (VB6 packs UDTs to 4 bytes): every field is aligned to its natural size, capped at 4
/// (so Doubles align to 4, not 8). Boolean and Integer are 2 bytes, aligned to 2. A <c>String * N</c> is stored
/// inline as N UTF-16 characters (2N bytes, aligned to 2). A nested UDT is aligned to its largest member alignment,
/// and every UDT is padded at the end to a multiple of that alignment.
/// </para>
/// Variable-length strings and dynamic arrays are pointers in memory and can't be sent this way.
/// </summary>
public sealed class Vb6MemoryWriter : IVb6Visitor
{
    private static readonly ConcurrentDictionary<Type, int> AlignmentCache = new();
    private readonly List<byte> _bytes = new(1024);

    public bool IsReading => false;

    public int Length => _bytes.Count;

    public static byte[] Write(IVb6Record record)
    {
        var writer = new Vb6MemoryWriter();
        writer.Record(record);
        return writer._bytes.ToArray();
    }

    /// <summary>The VB6 <c>LenB</c> of the record.</summary>
    public static int SizeOf(IVb6Record record) => Write(record).Length;

    public void Byte(ref byte value) => _bytes.Add(value);

    public void Boolean(ref bool value) => WriteInt16(value ? (short)-1 : (short)0);

    public void Int16(ref short value) => WriteInt16(value);

    public void Int32(ref int value)
    {
        Align(4);
        Span<byte> buffer = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(buffer, value);
        _bytes.AddRange(buffer);
    }

    public void Single(ref float value)
    {
        Align(4);
        Span<byte> buffer = stackalloc byte[4];
        BinaryPrimitives.WriteSingleLittleEndian(buffer, value);
        _bytes.AddRange(buffer);
    }

    public void Double(ref double value)
    {
        Align(4);
        Span<byte> buffer = stackalloc byte[8];
        BinaryPrimitives.WriteDoubleLittleEndian(buffer, value);
        _bytes.AddRange(buffer);
    }

    /// <summary>
    /// Fixed strings hold characters decoded from the ANSI file bytes (Latin-1, so each char is the byte value).
    /// VB6 keeps them as Unicode converted through code page 1252, so bytes 0x80-0x9F are mapped the same way
    /// (e.g. 0x80 to U+20AC).
    /// </summary>
    public void FixedString(ref string value, int length)
    {
        Align(2);
        var text = value ?? string.Empty;
        for (var i = 0; i < length; i++)
        {
            var c = Vb6Ansi.ToUnicode(i < text.Length ? text[i] : ' ');
            _bytes.Add((byte)c);
            _bytes.Add((byte)(c >> 8));
        }
    }

    public void String(ref string value) =>
        throw new NotSupportedException("Variable-length strings are pointers in VB6 memory and can't be sent as raw records.");

    public void ArrayDescriptor(ref int lowerBound, ref int count) =>
        throw new NotSupportedException("Dynamic arrays are pointers in VB6 memory and can't be sent as raw records.");

    public void Record(IVb6Record record)
    {
        var alignment = AlignmentOf(record);
        Align(alignment);
        var start = _bytes.Count;
        record.Visit(this);
        var size = _bytes.Count - start;
        var padded = (size + alignment - 1) / alignment * alignment;
        for (var i = size; i < padded; i++)
        {
            _bytes.Add(0);
        }
    }

    private void WriteInt16(short value)
    {
        Align(2);
        _bytes.Add((byte)value);
        _bytes.Add((byte)(value >> 8));
    }

    /// <summary>Pads to a multiple of <paramref name="alignment"/>, relative to the start of the outermost record.</summary>
    private void Align(int alignment)
    {
        while (_bytes.Count % alignment != 0)
        {
            _bytes.Add(0);
        }
    }

    /// <summary>The largest member alignment of a record type (1, 2 or 4).</summary>
    internal static int AlignmentOf(IVb6Record record) =>
        AlignmentCache.GetOrAdd(record.GetType(), _ =>
        {
            var probe = new AlignmentProbe();
            record.Visit(probe);
            return probe.Alignment;
        });

    private sealed class AlignmentProbe : IVb6Visitor
    {
        public int Alignment { get; private set; } = 1;

        public bool IsReading => false;

        public void Byte(ref byte value) => Use(1);

        public void Boolean(ref bool value) => Use(2);

        public void Int16(ref short value) => Use(2);

        public void Int32(ref int value) => Use(4);

        public void Single(ref float value) => Use(4);

        public void Double(ref double value) => Use(4);

        public void FixedString(ref string value, int length) => Use(2);

        public void String(ref string value) => Use(4);

        public void ArrayDescriptor(ref int lowerBound, ref int count) => Use(4);

        public void Record(IVb6Record record) => Use(AlignmentOf(record));

        private void Use(int alignment) => Alignment = Math.Max(Alignment, alignment);
    }
}

/// <summary>
/// Reads a record from the VB6 <b>in-memory</b> UDT layout, the reverse of <see cref="Vb6MemoryWriter"/>: what the
/// VB6 editors send when they save an item, NPC, spell... (<c>CopyMemory ByVal VarPtr(udt), data(0), LenB(udt)</c>).
/// </summary>
public sealed class Vb6MemoryReader : IVb6Visitor
{
    private readonly byte[] _data;
    private int _position;

    private Vb6MemoryReader(byte[] data)
    {
        _data = data;
    }

    public bool IsReading => true;

    /// <summary>Reads a record from exactly its <c>LenB</c> bytes; throws if <paramref name="data"/> has another length.</summary>
    public static T Read<T>(ReadOnlySpan<byte> data) where T : IVb6Record, new()
    {
        var record = new T();
        var size = Vb6MemoryWriter.SizeOf(record);
        if (data.Length != size)
        {
            throw new InvalidDataException($"{typeof(T).Name} needs {size} bytes, got {data.Length}.");
        }

        new Vb6MemoryReader(data.ToArray()).Record(record);
        return record;
    }

    public void Byte(ref byte value) => value = Take(1, 1)[0];

    public void Boolean(ref bool value) => value = BinaryPrimitives.ReadInt16LittleEndian(Take(2, 2)) != 0;

    public void Int16(ref short value) => value = BinaryPrimitives.ReadInt16LittleEndian(Take(2, 2));

    public void Int32(ref int value) => value = BinaryPrimitives.ReadInt32LittleEndian(Take(4, 4));

    public void Single(ref float value) => value = BinaryPrimitives.ReadSingleLittleEndian(Take(4, 4));

    public void Double(ref double value) => value = BinaryPrimitives.ReadDoubleLittleEndian(Take(8, 4));

    /// <summary>Unicode chars back to the ANSI byte values the rest of the code uses (code page 1252, as VB6).</summary>
    public void FixedString(ref string value, int length)
    {
        var bytes = Take(length * 2, 2);
        var chars = new char[length];
        for (var i = 0; i < length; i++)
        {
            chars[i] = Vb6Ansi.FromUnicode((char)BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(i * 2, 2)));
        }

        value = new string(chars);
    }

    public void String(ref string value) =>
        throw new NotSupportedException("Variable-length strings are pointers in VB6 memory and can't be received as raw records.");

    public void ArrayDescriptor(ref int lowerBound, ref int count) =>
        throw new NotSupportedException("Dynamic arrays are pointers in VB6 memory and can't be received as raw records.");

    public void Record(IVb6Record record)
    {
        var alignment = Vb6MemoryWriter.AlignmentOf(record);
        Align(alignment);
        var start = _position;
        record.Visit(this);
        var size = _position - start;
        _position = start + ((size + alignment - 1) / alignment * alignment);
    }

    private ReadOnlySpan<byte> Take(int count, int alignment)
    {
        Align(alignment);
        if (_position + count > _data.Length)
        {
            throw new InvalidDataException("The record ends early.");
        }

        var span = _data.AsSpan(_position, count);
        _position += count;
        return span;
    }

    private void Align(int alignment) => _position = (_position + alignment - 1) / alignment * alignment;
}

/// <summary>
/// VB6 converts strings between ANSI (code page 1252) and Unicode. The port keeps ANSI text as Latin-1 chars,
/// which differ from code page 1252 only in 0x80-0x9F.
/// </summary>
internal static class Vb6Ansi
{
    // Unicode for bytes 0x80-0x9F in code page 1252; the five undefined bytes map to themselves.
    private static readonly char[] HighControls = Array.ConvertAll(
        new ushort[]
        {
            0x20AC, 0x0081, 0x201A, 0x0192, 0x201E, 0x2026, 0x2020, 0x2021,
            0x02C6, 0x2030, 0x0160, 0x2039, 0x0152, 0x008D, 0x017D, 0x008F,
            0x0090, 0x2018, 0x2019, 0x201C, 0x201D, 0x2022, 0x2013, 0x2014,
            0x02DC, 0x2122, 0x0161, 0x203A, 0x0153, 0x009D, 0x017E, 0x0178,
        },
        c => (char)c);

    public static char ToUnicode(char ansi) => ansi is >= (char)0x80 and <= (char)0x9F ? HighControls[ansi - 0x80] : ansi;

    /// <summary>Characters outside code page 1252 become '?', as VB6's conversion does.</summary>
    public static char FromUnicode(char unicode)
    {
        if (unicode is < (char)0x80 or (> (char)0x9F and <= (char)0xFF))
        {
            return unicode;
        }

        var index = Array.IndexOf(HighControls, unicode);
        return index >= 0 ? (char)(0x80 + index) : '?';
    }
}
