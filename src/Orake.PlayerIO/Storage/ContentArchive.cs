using System.IO.Compression;

namespace Orake.PlayerIO.Storage;

/// <summary>
/// The game content (maps, items, NPCs, ...) packed into this assembly, read-only. Each file is deflated on its own
/// so reading one doesn't unpack the rest.
/// </summary>
/// <remarks>
/// Layout, little-endian: <c>int32 count</c>, then per file <c>uint16 pathLength, path (ASCII), int32 length,
/// int32 offset, int32 packedLength</c>, then the packed files; offsets count from the end of the table.
/// Paths are as <see cref="RoomPaths.Normalize"/> makes them.
/// </remarks>
public sealed class ContentArchive
{
    private readonly byte[] _archive;
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);

    public ContentArchive(byte[] archive)
    {
        _archive = archive;
        if (archive.Length == 0)
        {
            return;
        }

        using var reader = new BinaryReader(new MemoryStream(archive));
        var count = reader.ReadInt32();
        var entries = new List<(string Path, int Length, int Offset, int Packed)>(count);
        for (var i = 0; i < count; i++)
        {
            var path = new string(reader.ReadChars(reader.ReadUInt16()));
            entries.Add((path, reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32()));
        }

        var start = (int)reader.BaseStream.Position;
        foreach (var (path, length, offset, packed) in entries)
        {
            _entries[path] = new Entry(length, start + offset, packed);
        }
    }

    public int Count => _entries.Count;

    public IEnumerable<string> Paths => _entries.Keys;

    public bool Contains(string normalizedPath) => _entries.ContainsKey(normalizedPath);

    public byte[] Read(string normalizedPath)
    {
        var entry = _entries[normalizedPath];
        var data = new byte[entry.Length];
        using var inflate = new DeflateStream(new MemoryStream(_archive, entry.Offset, entry.Packed), CompressionMode.Decompress);
        var read = 0;
        while (read < data.Length)
        {
            var n = inflate.Read(data, read, data.Length - read);
            if (n == 0)
            {
                throw new InvalidOperationException($"Content file {normalizedPath} is cut short.");
            }

            read += n;
        }

        return data;
    }

    private sealed class Entry(int length, int offset, int packed)
    {
        public int Length { get; } = length;

        public int Offset { get; } = offset;

        public int Packed { get; } = packed;
    }
}

public static class RoomPaths
{
    /// <summary>Paths compare like Windows paths: case-insensitive, either slash.</summary>
    public static string Normalize(string path) => path.Replace('\\', '/').TrimStart('/').ToLowerInvariant();

    /// <summary>The top folder of a path, or "" for a file at the top.</summary>
    public static string Folder(string normalizedPath)
    {
        var slash = normalizedPath.IndexOf('/');
        return slash < 0 ? string.Empty : normalizedPath.Substring(0, slash);
    }

    /// <summary>A BigDB key for a path: letters and digits stay, anything else becomes <c>_xx</c> (hex).</summary>
    public static string Key(string normalizedPath)
    {
        var key = new System.Text.StringBuilder(normalizedPath.Length + 8);
        foreach (var c in normalizedPath)
        {
            if (c is >= 'a' and <= 'z' or >= '0' and <= '9')
            {
                key.Append(c);
            }
            else
            {
                key.Append('_').Append(((int)c).ToString("x2"));
            }
        }

        return key.Length == 0 ? "_" : key.ToString();
    }
}
