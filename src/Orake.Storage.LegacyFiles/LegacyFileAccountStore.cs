using Orake.Common.Game;
using Orake.Common.Persistence;
using Orake.Common.Storage;

namespace Orake.Storage.LegacyFiles;

/// <summary>
/// Accounts and banks as VB6 <c>Put</c> files: <c>accounts/&lt;login&gt;.bin</c> (with a copy in
/// <c>temp_accounts</c>), <c>banks/&lt;login&gt;.bin</c> (tabs 1+3) and <c>banks_m/&lt;login&gt;.bin</c> (tabs 2+4).
/// </summary>
public sealed class LegacyFileAccountStore : IAccountStore
{
    private readonly LegacyFileLayout _layout;
    private readonly SemaphoreSlim _lock = new(1, 1);

    public LegacyFileAccountStore(LegacyFileLayout layout)
    {
        _layout = layout;
    }

    public Task<bool> ExistsAsync(string login, CancellationToken cancellationToken = default) =>
        Task.FromResult(File.Exists(_layout.AccountFile(login)));

    public async Task<Account?> LoadAsync(string login, CancellationToken cancellationToken = default)
    {
        var path = _layout.AccountFile(login);
        if (!File.Exists(path))
        {
            return null;
        }

        var data = await LegacyFileLayout.ReadAllBytesAsync(path, cancellationToken);
        return AccountFileFormat.Detect(data) switch
        {
            AccountFileFormat.Kind.Current => Vb6Binary.Read<Account>(data),
            AccountFileFormat.Kind.Pre210 => Vb6Binary.Read<Account>(AccountFileFormat.ConvertPre210(data)), // saved in the current layout next time
            // Reading it anyway would load zeros and the next save would overwrite the real data.
            _ => throw new InvalidDataException($"The account file of {login} ({data.Length} bytes) is in a layout this server doesn't know."),
        };
    }

    public async Task SaveAsync(Account account, CancellationToken cancellationToken = default)
    {
        var login = account.LoginName;
        var data = Vb6Binary.Write(account);
        await _lock.WaitAsync(cancellationToken);
        try
        {
            await LegacyFileLayout.WriteAtomicAsync(_layout.AccountFile(login), data, cancellationToken);
            await LegacyFileLayout.WriteAtomicAsync(_layout.AccountBackupFile(login), data, cancellationToken);
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task<PlayerBanks> LoadBanksAsync(string login, CancellationToken cancellationToken = default)
    {
        var banks = new PlayerBanks();
        await ReadPairAsync(_layout.BankFile(login), banks.Tabs[1], banks.Tabs[3], cancellationToken);
        await ReadPairAsync(_layout.MemberBankFile(login), banks.Tabs[2], banks.Tabs[4], cancellationToken);
        return banks;
    }

    public async Task SaveBanksAsync(string login, PlayerBanks banks, CancellationToken cancellationToken = default)
    {
        var regular = Vb6Binary.Write(banks.Tabs[1], banks.Tabs[3]);
        var member = Vb6Binary.Write(banks.Tabs[2], banks.Tabs[4]);
        await _lock.WaitAsync(cancellationToken);
        try
        {
            await LegacyFileLayout.WriteAtomicAsync(_layout.BankFile(login), regular, cancellationToken);
            await LegacyFileLayout.WriteAtomicAsync(_layout.MemberBankFile(login), member, cancellationToken);
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task SaveBankTabAsync(string login, int tab, Bank bank, CancellationToken cancellationToken = default)
    {
        if (tab is < 1 or > GameConstants.MaxBankTabs)
        {
            throw new ArgumentOutOfRangeException(nameof(tab), tab, "Bank tab must be 1-4.");
        }

        var tabData = Vb6Binary.Write(bank);
        await _lock.WaitAsync(cancellationToken);
        try
        {
            var isMember = PlayerBanks.IsMemberTab(tab);
            var path = isMember ? _layout.MemberBankFile(login) : _layout.BankFile(login);
            var first = new Bank();
            var second = new Bank();
            await ReadPairAsync(path, first, second, cancellationToken);

            // Tabs 1/2 are the first record in their file, tabs 3/4 the second.
            byte[] data = tab <= 2 ? [.. tabData, .. Vb6Binary.Write(second)] : [.. Vb6Binary.Write(first), .. tabData];
            await LegacyFileLayout.WriteAtomicAsync(path, data, cancellationToken);
        }
        finally
        {
            _lock.Release();
        }
    }

    private static async Task ReadPairAsync(string path, Bank first, Bank second, CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            return;
        }

        var reader = new Vb6Reader(await LegacyFileLayout.ReadAllBytesAsync(path, cancellationToken));
        first.Visit(reader);
        second.Visit(reader);
    }
}

/// <summary>
/// <c>accounts/charlist.txt</c>: one name per line. Read with VB6 <c>Input #</c> semantics (comma-separated,
/// optionally quoted fields) and compared case-insensitively.
/// </summary>
public sealed class LegacyCharacterNameRegistry : ICharacterNameRegistry
{
    private readonly LegacyFileLayout _layout;
    private readonly SemaphoreSlim _lock = new(1, 1);

    public LegacyCharacterNameRegistry(LegacyFileLayout layout)
    {
        _layout = layout;
    }

    public async Task<bool> IsTakenAsync(string name, CancellationToken cancellationToken = default)
    {
        var wanted = name.Trim();
        var names = await ReadNamesAsync(cancellationToken);
        return names.Any(n => string.Equals(n, wanted, StringComparison.OrdinalIgnoreCase));
    }

    public async Task AddAsync(string name, CancellationToken cancellationToken = default)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_layout.CharacterListFile)!);
            await File.AppendAllTextAsync(_layout.CharacterListFile, name + "\r\n", Common.Text.VbString.Ansi, cancellationToken);
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task RemoveAsync(string name, CancellationToken cancellationToken = default)
    {
        var unwanted = name.Trim();
        await _lock.WaitAsync(cancellationToken);
        try
        {
            var remaining = (await ReadNamesAsync(cancellationToken))
                .Where(n => !string.Equals(n, unwanted, StringComparison.OrdinalIgnoreCase))
                .Select(n => n + "\r\n");
            await LegacyFileLayout.WriteAtomicAsync(
                _layout.CharacterListFile,
                Common.Text.VbString.Ansi.GetBytes(string.Concat(remaining)),
                cancellationToken);
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task<List<string>> ReadNamesAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(_layout.CharacterListFile))
        {
            return [];
        }

        var text = await File.ReadAllTextAsync(_layout.CharacterListFile, Common.Text.VbString.Ansi, cancellationToken);
        return text.Split('\n')
            .SelectMany(line => line.TrimEnd('\r').Split(','))
            .Select(field => field.Trim().Trim('"').Trim())
            .Where(field => field.Length > 0)
            .ToList();
    }
}

/// <summary>
/// <c>guilds/Guild{fileId}.dat</c>. Loads, saves and deletes run one at a time in call order, so a load or delete
/// never overtakes a save issued before it.
/// </summary>
public sealed class LegacyFileGuildStore : IGuildStore
{
    private readonly LegacyFileLayout _layout;
    private readonly SemaphoreSlim _lock = new(1, 1);

    public LegacyFileGuildStore(LegacyFileLayout layout)
    {
        _layout = layout;
    }

    public async Task<Guild?> LoadAsync(int fileId, CancellationToken cancellationToken = default)
    {
        if (fileId <= 0)
        {
            return null;
        }

        await _lock.WaitAsync(cancellationToken);
        try
        {
            var path = _layout.GuildFile(fileId);
            return File.Exists(path) ? Vb6Binary.Read<Guild>(await LegacyFileLayout.ReadAllBytesAsync(path, cancellationToken)) : null;
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>Like VB6, a guild without a file id is not saved.</summary>
    public async Task SaveAsync(Guild guild, CancellationToken cancellationToken = default)
    {
        if (guild.FileId <= 0)
        {
            return;
        }

        var path = _layout.GuildFile(guild.FileId);
        var data = Vb6Binary.Write(guild);
        await _lock.WaitAsync(cancellationToken);
        try
        {
            await LegacyFileLayout.WriteAtomicAsync(path, data, cancellationToken);
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task DeleteAsync(int fileId, CancellationToken cancellationToken = default)
    {
        if (fileId <= 0)
        {
            return;
        }

        await _lock.WaitAsync(cancellationToken);
        try
        {
            File.Delete(_layout.GuildFile(fileId));
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task<int> FindFreeFileIdAsync(int maxFileId, IReadOnlyCollection<int> reserved, CancellationToken cancellationToken = default)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            for (var id = 1; id <= maxFileId; id++)
            {
                if (!reserved.Contains(id) && !File.Exists(_layout.GuildFile(id)))
                {
                    return id;
                }
            }

            return 0;
        }
        finally
        {
            _lock.Release();
        }
    }
}

/// <summary>Numbered content files such as <c>items/Item{n}.dat</c>.</summary>
public sealed class LegacyFileContentStore<T> : IContentStore<T> where T : class, IVb6Record, new()
{
    private readonly Func<int, string> _pathFor;

    public LegacyFileContentStore(int capacity, Func<int, string> pathFor)
    {
        Capacity = capacity;
        _pathFor = pathFor;
    }

    public int Capacity { get; }

    public async Task<T[]> LoadAllAsync(CancellationToken cancellationToken = default)
    {
        var entries = new T[Capacity + 1];
        entries[0] = new T();
        for (var i = 1; i <= Capacity; i++)
        {
            var path = _pathFor(i);
            entries[i] = File.Exists(path)
                ? Vb6Binary.Read<T>(await LegacyFileLayout.ReadAllBytesAsync(path, cancellationToken))
                : new T();
        }

        return entries;
    }

    public Task SaveAsync(int index, T value, CancellationToken cancellationToken = default)
    {
        if (index < 1 || index > Capacity)
        {
            throw new ArgumentOutOfRangeException(nameof(index), index, $"Index must be 1-{Capacity}.");
        }

        return LegacyFileLayout.WriteAtomicAsync(_pathFor(index), Vb6Binary.Write(value), cancellationToken);
    }
}
