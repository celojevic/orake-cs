using Orake.Common.Persistence;
using Orake.Common.Text;

namespace Orake.Storage.LegacyFiles;

/// <summary>
/// Paths of the VB6 data folder. Names keyed by player input (logins) are validated so they can never
/// escape the data folder.
/// </summary>
public sealed class LegacyFileLayout
{
#if !NETFRAMEWORK
    public LegacyFileLayout(string dataDirectory)
        : this(dataDirectory, new DiskFileSystem())
    {
    }
#endif

    public LegacyFileLayout(string dataDirectory, ILegacyFileSystem files)
    {
        DataDirectory = Path.GetFullPath(dataDirectory);
        Files = files;
    }

    public string DataDirectory { get; }

    /// <summary>Where the files are kept: the disk, or a database on hosts without one.</summary>
    public ILegacyFileSystem Files { get; }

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

    /// <summary>A file's text in the ANSI code page VB6 used; empty if the file doesn't exist.</summary>
    public async Task<string> ReadTextAsync(string path, CancellationToken cancellationToken = default) =>
        Files.Exists(path) ? VbString.Ansi.GetString(await Files.ReadAllBytesAsync(path, cancellationToken)) : string.Empty;

    public Task WriteTextAsync(string path, string text, CancellationToken cancellationToken = default) =>
        Files.WriteAllBytesAsync(path, VbString.Ansi.GetBytes(text), cancellationToken);

    public Task AppendTextAsync(string path, string text, CancellationToken cancellationToken = default) =>
        Files.AppendAllBytesAsync(path, VbString.Ansi.GetBytes(text), cancellationToken);

    /// <summary>An INI file; empty if it doesn't exist.</summary>
    public async Task<IniFile> ReadIniAsync(string path, CancellationToken cancellationToken = default) =>
        IniFile.Parse(await ReadTextAsync(path, cancellationToken));

    public Task WriteIniAsync(string path, IniFile ini, CancellationToken cancellationToken = default) =>
        WriteTextAsync(path, ini.ToText(), cancellationToken);
}
