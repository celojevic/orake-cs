// Array-backed stand-ins for spans, memory and buffer writers. .NET Framework 4.5 has none of them and Player.IO
// allows no unsafe code, so these are plain structs over an array segment: enough for the packet and record readers.

namespace System
{
    using System.Text;

    public readonly struct Span<T>
    {
        private readonly T[] _array;
        private readonly int _start;

        public Span(T[]? array)
        {
            _array = array ?? new T[0];
            _start = 0;
            Length = _array.Length;
        }

        public Span(T[] array, int start, int length)
        {
            if ((uint)start > (uint)array.Length || (uint)length > (uint)(array.Length - start))
            {
                throw new ArgumentOutOfRangeException(nameof(start));
            }

            _array = array;
            _start = start;
            Length = length;
        }

        public int Length { get; }

        public bool IsEmpty => Length == 0;

        public T this[int index]
        {
            get
            {
                if ((uint)index >= (uint)Length)
                {
                    throw new IndexOutOfRangeException();
                }

                return _array[_start + index];
            }
            set
            {
                if ((uint)index >= (uint)Length)
                {
                    throw new IndexOutOfRangeException();
                }

                _array[_start + index] = value;
            }
        }

        internal T[] Array => _array ?? new T[0];

        internal int Start => _start;

        public Span<T> Slice(int start) => new(_array, _start + start, Length - start);

        public Span<T> Slice(int start, int length) => new(_array, _start + start, length);

        public T[] ToArray()
        {
            var copy = new T[Length];
            System.Array.Copy(Array, _start, copy, 0, Length);
            return copy;
        }

        public void CopyTo(Span<T> destination)
        {
            if (destination.Length < Length)
            {
                throw new ArgumentException("Destination is too short.");
            }

            System.Array.Copy(Array, _start, destination.Array, destination._start, Length);
        }

        public void Fill(T value)
        {
            for (var i = 0; i < Length; i++)
            {
                _array[_start + i] = value;
            }
        }

        public void Clear() => Fill(default!);

        public static implicit operator Span<T>(T[]? array) => new(array);

        public static implicit operator ReadOnlySpan<T>(Span<T> span) => new(span._array, span._start, span.Length);
    }

    public readonly struct ReadOnlySpan<T>
    {
        private readonly T[] _array;
        private readonly int _start;

        public ReadOnlySpan(T[]? array)
        {
            _array = array ?? new T[0];
            _start = 0;
            Length = _array.Length;
        }

        public ReadOnlySpan(T[] array, int start, int length)
        {
            if ((uint)start > (uint)array.Length || (uint)length > (uint)(array.Length - start))
            {
                throw new ArgumentOutOfRangeException(nameof(start));
            }

            _array = array;
            _start = start;
            Length = length;
        }

        public int Length { get; }

        public bool IsEmpty => Length == 0;

        public T this[int index]
        {
            get
            {
                if ((uint)index >= (uint)Length)
                {
                    throw new IndexOutOfRangeException();
                }

                return _array[_start + index];
            }
        }

        internal T[] Array => _array ?? new T[0];

        internal int Start => _start;

        public ReadOnlySpan<T> Slice(int start) => new(_array, _start + start, Length - start);

        public ReadOnlySpan<T> Slice(int start, int length) => new(_array, _start + start, length);

        public T[] ToArray()
        {
            var copy = new T[Length];
            System.Array.Copy(Array, _start, copy, 0, Length);
            return copy;
        }

        public void CopyTo(Span<T> destination)
        {
            if (destination.Length < Length)
            {
                throw new ArgumentException("Destination is too short.");
            }

            System.Array.Copy(Array, _start, destination.Array, destination.Start, Length);
        }

        public static implicit operator ReadOnlySpan<T>(T[]? array) => new(array);

        public static implicit operator ReadOnlySpan<T>(ArraySegment<T> segment) => new(segment.Array!, segment.Offset, segment.Count);
    }

    public readonly struct Memory<T>
    {
        private readonly T[] _array;
        private readonly int _start;

        public Memory(T[]? array)
        {
            _array = array ?? new T[0];
            _start = 0;
            Length = _array.Length;
        }

        public Memory(T[] array, int start, int length)
        {
            _array = array;
            _start = start;
            Length = length;
        }

        public int Length { get; }

        public bool IsEmpty => Length == 0;

        public Span<T> Span => new(_array, _start, Length);

        public Memory<T> Slice(int start) => new(_array, _start + start, Length - start);

        public Memory<T> Slice(int start, int length) => new(_array, _start + start, length);

        public T[] ToArray() => Span.ToArray();

        public static implicit operator Memory<T>(T[]? array) => new(array);

        public static implicit operator ReadOnlyMemory<T>(Memory<T> memory) => new(memory._array, memory._start, memory.Length);
    }

    public readonly struct ReadOnlyMemory<T>
    {
        private readonly T[] _array;
        private readonly int _start;

        public ReadOnlyMemory(T[]? array)
        {
            _array = array ?? new T[0];
            _start = 0;
            Length = _array.Length;
        }

        public ReadOnlyMemory(T[] array, int start, int length)
        {
            _array = array;
            _start = start;
            Length = length;
        }

        public int Length { get; }

        public bool IsEmpty => Length == 0;

        public ReadOnlySpan<T> Span => new(_array, _start, Length);

        public ReadOnlyMemory<T> Slice(int start) => new(_array, _start + start, Length - start);

        public ReadOnlyMemory<T> Slice(int start, int length) => new(_array, _start + start, length);

        public T[] ToArray() => Span.ToArray();

        public static implicit operator ReadOnlyMemory<T>(T[]? array) => new(array);
    }

    public static class MemoryExtensions
    {
        public static Span<T> AsSpan<T>(this T[]? array) => new(array);

        public static Span<T> AsSpan<T>(this T[] array, int start) => new(array, start, array.Length - start);

        public static Span<T> AsSpan<T>(this T[] array, int start, int length) => new(array, start, length);

        public static Memory<T> AsMemory<T>(this T[]? array) => new(array);

        public static Memory<T> AsMemory<T>(this T[] array, int start, int length) => new(array, start, length);

        public static ReadOnlySpan<char> AsSpan(this string? text) => new((text ?? string.Empty).ToCharArray());

        public static bool SequenceEqual<T>(this ReadOnlySpan<T> span, ReadOnlySpan<T> other) where T : IEquatable<T>
        {
            if (span.Length != other.Length)
            {
                return false;
            }

            for (var i = 0; i < span.Length; i++)
            {
                if (!span[i].Equals(other[i]))
                {
                    return false;
                }
            }

            return true;
        }

        public static bool SequenceEqual<T>(this Span<T> span, ReadOnlySpan<T> other) where T : IEquatable<T> =>
            ((ReadOnlySpan<T>)span).SequenceEqual(other);

        public static int IndexOf<T>(this ReadOnlySpan<T> span, T value) where T : IEquatable<T>
        {
            for (var i = 0; i < span.Length; i++)
            {
                if (span[i].Equals(value))
                {
                    return i;
                }
            }

            return -1;
        }
    }
}

namespace System
{
    using System.Text;

    public static class EncodingSpanExtensions
    {
        public static string GetString(this Encoding encoding, ReadOnlySpan<byte> bytes) =>
            encoding.GetString(bytes.Array, bytes.Start, bytes.Length);

        public static string GetString(this Encoding encoding, Span<byte> bytes) =>
            encoding.GetString(bytes.Array, bytes.Start, bytes.Length);

        public static int GetBytes(this Encoding encoding, string text, Span<byte> destination) =>
            encoding.GetBytes(text, 0, text.Length, destination.Array, destination.Start);
    }
}

namespace System.Buffers
{
    public interface IBufferWriter<T>
    {
        void Advance(int count);

        Span<T> GetSpan(int sizeHint = 0);

        Memory<T> GetMemory(int sizeHint = 0);
    }

    public sealed class ArrayBufferWriter<T> : IBufferWriter<T>
    {
        private T[] _buffer;

        public ArrayBufferWriter()
            : this(256)
        {
        }

        public ArrayBufferWriter(int initialCapacity)
        {
            _buffer = new T[Math.Max(1, initialCapacity)];
        }

        public int WrittenCount { get; private set; }

        public ReadOnlySpan<T> WrittenSpan => new(_buffer, 0, WrittenCount);

        public ReadOnlyMemory<T> WrittenMemory => new(_buffer, 0, WrittenCount);

        public void Advance(int count) => WrittenCount += count;

        public Span<T> GetSpan(int sizeHint = 0)
        {
            Ensure(sizeHint);
            return new Span<T>(_buffer, WrittenCount, _buffer.Length - WrittenCount);
        }

        public Memory<T> GetMemory(int sizeHint = 0)
        {
            Ensure(sizeHint);
            return new Memory<T>(_buffer, WrittenCount, _buffer.Length - WrittenCount);
        }

        public void Write(ReadOnlySpan<T> values)
        {
            values.CopyTo(GetSpan(values.Length));
            Advance(values.Length);
        }

        public void Clear() => WrittenCount = 0;

        private void Ensure(int sizeHint)
        {
            var needed = WrittenCount + Math.Max(1, sizeHint);
            if (needed > _buffer.Length)
            {
                var grown = new T[Math.Max(needed, _buffer.Length * 2)];
                Array.Copy(_buffer, grown, WrittenCount);
                _buffer = grown;
            }
        }
    }
}

namespace System.Buffers.Binary
{
    public static class BinaryPrimitives
    {
        public static short ReadInt16LittleEndian(ReadOnlySpan<byte> source) => (short)(source[0] | (source[1] << 8));

        public static ushort ReadUInt16LittleEndian(ReadOnlySpan<byte> source) => (ushort)(source[0] | (source[1] << 8));

        public static int ReadInt32LittleEndian(ReadOnlySpan<byte> source) =>
            source[0] | (source[1] << 8) | (source[2] << 16) | (source[3] << 24);

        public static uint ReadUInt32LittleEndian(ReadOnlySpan<byte> source) => (uint)ReadInt32LittleEndian(source);

        public static long ReadInt64LittleEndian(ReadOnlySpan<byte> source) =>
            (uint)ReadInt32LittleEndian(source) | ((long)ReadInt32LittleEndian(source.Slice(4)) << 32);

        public static float ReadSingleLittleEndian(ReadOnlySpan<byte> source) =>
            BitConverter.ToSingle(LittleEndianBytes(source, 4), 0);

        public static double ReadDoubleLittleEndian(ReadOnlySpan<byte> source) =>
            BitConverter.ToDouble(LittleEndianBytes(source, 8), 0);

        public static void WriteInt16LittleEndian(Span<byte> destination, short value)
        {
            destination[0] = (byte)value;
            destination[1] = (byte)(value >> 8);
        }

        public static void WriteUInt16LittleEndian(Span<byte> destination, ushort value) => WriteInt16LittleEndian(destination, (short)value);

        public static void WriteInt32LittleEndian(Span<byte> destination, int value)
        {
            destination[0] = (byte)value;
            destination[1] = (byte)(value >> 8);
            destination[2] = (byte)(value >> 16);
            destination[3] = (byte)(value >> 24);
        }

        public static void WriteUInt32LittleEndian(Span<byte> destination, uint value) => WriteInt32LittleEndian(destination, (int)value);

        public static void WriteSingleLittleEndian(Span<byte> destination, float value) => CopyLittleEndian(BitConverter.GetBytes(value), destination);

        public static void WriteDoubleLittleEndian(Span<byte> destination, double value) => CopyLittleEndian(BitConverter.GetBytes(value), destination);

        private static byte[] LittleEndianBytes(ReadOnlySpan<byte> source, int count)
        {
            var bytes = source.Slice(0, count).ToArray();
            if (!BitConverter.IsLittleEndian)
            {
                Array.Reverse(bytes);
            }

            return bytes;
        }

        private static void CopyLittleEndian(byte[] bytes, Span<byte> destination)
        {
            if (!BitConverter.IsLittleEndian)
            {
                Array.Reverse(bytes);
            }

            for (var i = 0; i < bytes.Length; i++)
            {
                destination[i] = bytes[i];
            }
        }
    }
}
