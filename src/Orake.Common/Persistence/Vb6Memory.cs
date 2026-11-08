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
    /// Fixed strings hold characters decoded from the ANSI file bytes. Latin-1 decoding makes each char the byte
    /// value; VB6 would map 0x80-0x9F through code page 1252 instead (e.g. 0x80 to U+20AC), the only difference.
    /// </summary>
    public void FixedString(ref string value, int length)
    {
        Align(2);
        var text = value ?? string.Empty;
        for (var i = 0; i < length; i++)
        {
            var c = i < text.Length ? text[i] : ' ';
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
    private static int AlignmentOf(IVb6Record record) =>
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
