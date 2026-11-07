using Orake.Common.Networking;
using Orake.Common.Text;

namespace Orake.Tests;

public class WireFormatTests
{
    [Fact]
    public void WriterUsesLegacyLittleEndianLayout()
    {
        var writer = new PacketWriter();
        writer.WriteByte(7);
        writer.WriteInt16(-2);
        writer.WriteInt32(0x01020304);
        writer.WriteString("Hi");
        writer.WriteString("");

        Assert.Equal(
            new byte[] { 7, 0xFE, 0xFF, 4, 3, 2, 1, 2, 0, 0, 0, (byte)'H', (byte)'i', 0, 0, 0, 0 },
            writer.ToArray());
    }

    [Fact]
    public void StringsRoundTripEveryByteValue()
    {
        var allBytes = Enumerable.Range(0, 256).Select(b => (byte)b).ToArray();
        var text = VbString.Ansi.GetString(allBytes);
        var writer = new PacketWriter();
        writer.WriteString(text);

        var reader = new PacketReader(writer.ToArray());
        Assert.Equal(allBytes, VbString.Ansi.GetBytes(reader.ReadString()));
    }

    [Fact]
    public void ReaderFlagsOverRead()
    {
        var reader = new PacketReader(new byte[] { 1, 2 });
        Assert.Equal(0, reader.ReadInt32());
        Assert.True(reader.HasFailed);
    }

    [Fact]
    public void FixedStringFieldsBehaveLikeVb6()
    {
        Assert.Equal("ab  ", VbString.ToFixed("ab", 4));
        Assert.Equal("abcd", VbString.ToFixed("abcdef", 4));
        Assert.Equal("ab", VbString.TrimToNull("  ab\0\0  "));
        Assert.Equal("ab\0", VbString.Trim(" ab\0 "));

        var writer = new PacketWriter();
        writer.WriteString("Bob");
        writer.WriteString("");
        var reader = new PacketReader(writer.ToArray());
        Assert.Equal("Bob         ", reader.ReadFixedString(12));
        Assert.Equal(new string('\0', 12), reader.ReadFixedString(12));
    }

    [Fact]
    public void DecoderHandlesSplitAndCoalescedFrames()
    {
        var first = FrameDecoder.Frame(new byte[] { 1, 2, 3 });
        var second = FrameDecoder.Frame(new byte[] { 4 });
        var stream = first.Concat(second).ToArray();
        var decoder = new FrameDecoder();

        decoder.Append(stream.AsSpan(0, 2));
        Assert.False(decoder.TryReadFrame(out _));

        decoder.Append(stream.AsSpan(2));
        Assert.True(decoder.TryReadFrame(out var a));
        Assert.True(decoder.TryReadFrame(out var b));
        Assert.False(decoder.TryReadFrame(out _));
        Assert.Equal(new byte[] { 1, 2, 3 }, a);
        Assert.Equal(new byte[] { 4 }, b);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(int.MaxValue)]
    public void DecoderRejectsInvalidLengths(int length)
    {
        var decoder = new FrameDecoder();
        decoder.Append(BitConverter.GetBytes(length));
        Assert.Throws<InvalidDataException>(() => decoder.TryReadFrame(out _));
    }
}
