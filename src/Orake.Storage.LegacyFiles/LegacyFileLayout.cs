namespace Orake.Storage.LegacyFiles;

/// <summary>
/// Paths of the VB6 data folder. Names keyed by player input (logins) are validated so they can never
/// escape the data folder.
/// </summary>
public sealed class LegacyFileLayout
{
    public LegacyFileLayout(string dataDirectory)
    {
        DataDirectory = Path.GetFullPath(dataDirectory);
    }

    public string DataDirectory { get; }

    public string Combine(params string[] parts) => Path.Combine([DataDirectory, .. parts]);

    public string AccountFile(string login) => Combine("accounts", SafeName(login) + ".bin");

    public string AccountBackupFile(string login) => Combine("temp_accounts", SafeName(login) + ".bin");

    /// <summary>Bank tabs 1 and 3.</summary>
    public string BankFile(string login) => Combine("banks", SafeName(login) + ".bin");

    /// <summary>Member bank tabs 2 and 4.</summary>
    public string MemberBankFile(string login) => Combine("banks_m", SafeName(login) + ".bin");

    public string CharacterListFile => Combine("accounts", "charlist.txt");

    public string GuildFile(int fileId) => Combine("guilds", $"Guild{fileId}.dat");

    /// <summary>Validates a login or name used as a file name.</summary>
    public static string SafeName(string name)
    {
        var trimmed = (name ?? string.Empty).Trim(' ', '\0');
        if (trimmed.Length == 0
            || trimmed is "." or ".."
            || trimmed.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            || trimmed.Contains('/') || trimmed.Contains('\\') || trimmed.Contains(':'))
        {
            throw new ArgumentException($"'{name}' is not a valid account name.", nameof(name));
        }

        return trimmed;
    }

    /// <summary>Writes a file atomically (temp file + replace), so a crash never leaves a half-written save.</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, SemaphoreSlim> PathLocks =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Writes a temp file and swaps it in. Writes to the same file are serialised (two saves of one account used to
    /// collide on the shared temp file), and the swap is retried briefly while a reader still has the file open.
    /// </summary>
    /// <summary>Reads a whole file, waiting for a write of the same file to finish first.</summary>
    public static async Task<byte[]> ReadAllBytesAsync(string path, CancellationToken cancellationToken)
    {
        var gate = PathLocks.GetOrAdd(Path.GetFullPath(path), _ => new SemaphoreSlim(1, 1));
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

    public static async Task WriteAtomicAsync(string path, byte[] data, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var gate = PathLocks.GetOrAdd(Path.GetFullPath(path), _ => new SemaphoreSlim(1, 1));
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
}
