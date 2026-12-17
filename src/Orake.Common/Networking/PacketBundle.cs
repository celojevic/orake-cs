using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using Orake.Common.Protocol;

namespace Orake.Common.Networking;

/// <summary>
/// Many packets sent as one: the id <see cref="ServerPacket.Bundle"/>, the Int32 length of the packets, then the
/// packets deflate-compressed, each with its Int32 length as on the wire.
/// </summary>
public static class PacketBundle
{
    /// <summary>The most a bundle may unpack to, so a bad length can't make the client allocate without limit.</summary>
    public const int MaxUnpackedLength = 32 * 1024 * 1024;

    /// <summary>Packs framed packets (<see cref="FrameDecoder.Frame"/>, back to back) into a bundle packet.</summary>
    public static PacketWriter Pack(byte[] frames, int length)
    {
        var compressed = new MemoryStream();
        using (var deflate = new DeflateStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
        {
            deflate.Write(frames, 0, length);
        }

        var p = PacketWriter.ForMessage(ServerPacket.Bundle, (int)compressed.Length + 12);
        p.WriteInt32(length);
        p.WriteBytes(new ReadOnlySpan<byte>(compressed.GetBuffer(), 0, (int)compressed.Length));
        return p;
    }

    /// <summary>The packet bodies in a bundle (read past its id).</summary>
    /// <exception cref="InvalidDataException">The bundle is damaged.</exception>
    public static List<byte[]> Unpack(PacketReader reader)
    {
        var length = reader.ReadInt32();
        if (reader.HasFailed || length < 0 || length > MaxUnpackedLength)
        {
            throw new InvalidDataException($"Bad bundle length {length}.");
        }

        var compressed = reader.ReadToEnd().ToArray();
        var frames = new byte[length];
        using (var deflate = new DeflateStream(new MemoryStream(compressed), CompressionMode.Decompress))
        {
            var read = 0;
            while (read < length)
            {
                var n = deflate.Read(frames, read, length - read);
                if (n == 0)
                {
                    throw new InvalidDataException("A bundle ended early.");
                }

                read += n;
            }
        }

        var packets = new List<byte[]>();
        var at = 0;
        while (at < length)
        {
            var size = length - at >= 4 ? BinaryPrimitives.ReadInt32LittleEndian(new ReadOnlySpan<byte>(frames, at, 4)) : -1;
            if (size <= 0 || size > length - at - 4)
            {
                throw new InvalidDataException("A bundle holds a bad packet length.");
            }

            packets.Add(new ReadOnlySpan<byte>(frames, at + 4, size).ToArray());
            at += 4 + size;
        }

        return packets;
    }
}
