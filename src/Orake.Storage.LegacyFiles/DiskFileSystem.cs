using System.Collections.Concurrent;

namespace Orake.Storage.LegacyFiles;

/// <summary>The data folder on disk. Writes are atomic (temp file + replace), so a crash never leaves a half-written save.</summary>
public sealed class DiskFileSystem : ILegacyFileSystem
{
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _pathLocks = new(StringComparer.OrdinalIgnoreCase);

    public bool Exists(string path) => File.Exists(path);

    /// <summary>Reads a whole file, waiting for a write of the same file to finish first.</summary>
    public async Task<byte[]> ReadAllBytesAsync(string path, CancellationToken cancellationToken = default)
    {
        var gate = LockFor(path);
        await gate.WaitAsync(cancellationToken);
        try
        {
            return await File.ReadAllBytesAsync(path, cancellationToken);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// Writes a temp file and swaps it in. Writes to the same file are serialised (two saves of one account used to
    /// collide on the shared temp file), and the swap is retried briefly while a reader still has the file open.
    /// </summary>
    public async Task WriteAllBytesAsync(string path, byte[] data, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var gate = LockFor(path);
        await gate.WaitAsync(cancellationToken);
        var temp = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            await File.WriteAllBytesAsync(temp, data, cancellationToken);
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    File.Move(temp, path, overwrite: true);
                    return;
                }
                catch (IOException) when (attempt < 20)
                {
                    await Task.Delay(25, cancellationToken);
                }
                catch (UnauthorizedAccessException) when (attempt < 20)
                {
                    await Task.Delay(25, cancellationToken);
                }
            }
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }

            gate.Release();
        }
    }

    public async Task AppendAllBytesAsync(string path, byte[] data, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var gate = LockFor(path);
        await gate.WaitAsync(cancellationToken);
        try
        {
            await using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read);
            await stream.WriteAsync(data, cancellationToken);
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task DeleteAsync(string path, CancellationToken cancellationToken = default)
    {
        var gate = LockFor(path);
        await gate.WaitAsync(cancellationToken);
        try
        {
            File.Delete(path);
        }
        finally
        {
            gate.Release();
        }
    }

    private SemaphoreSlim LockFor(string path) => _pathLocks.GetOrAdd(Path.GetFullPath(path), _ => new SemaphoreSlim(1, 1));
}
