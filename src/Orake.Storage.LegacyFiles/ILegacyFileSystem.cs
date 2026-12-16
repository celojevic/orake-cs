namespace Orake.Storage.LegacyFiles;

/// <summary>
/// The file access the legacy stores need. <see cref="DiskFileSystem"/> uses the real data folder; a host without a
/// disk (Player.IO) can keep the same files somewhere else, such as a database keyed by path.
/// </summary>
public interface ILegacyFileSystem
{
    bool Exists(string path);

    Task<byte[]> ReadAllBytesAsync(string path, CancellationToken cancellationToken = default);

    /// <summary>Replaces the file in one step, creating its folder if needed.</summary>
    Task WriteAllBytesAsync(string path, byte[] data, CancellationToken cancellationToken = default);

    /// <summary>Adds to the end of the file, creating it (and its folder) if needed.</summary>
    Task AppendAllBytesAsync(string path, byte[] data, CancellationToken cancellationToken = default);

    /// <summary>Does nothing if the file does not exist.</summary>
    Task DeleteAsync(string path, CancellationToken cancellationToken = default);
}
