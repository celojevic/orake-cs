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
    public static async Task WriteAtomicAsync(string path, byte[] data, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        await File.WriteAllBytesAsync(temp, data, cancellationToken);
        File.Move(temp, path, overwrite: true);
    }
}
