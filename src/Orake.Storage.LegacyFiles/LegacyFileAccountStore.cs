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
    private readonly Dictionary<string, LoginSaves> _saving = new(StringComparer.OrdinalIgnoreCase);

    public LegacyFileAccountStore(LegacyFileLayout layout)
    {
        _layout = layout;
    }

    public async Task<bool> ExistsAsync(string login, CancellationToken cancellationToken = default)
    {
        var path = _layout.AccountFile(login);
        await SavesOfAsync(login);
        return _layout.Files.Exists(path);
    }

    public async Task<Account?> LoadAsync(string login, CancellationToken cancellationToken = default)
    {
        var path = _layout.AccountFile(login);
        await SavesOfAsync(login);
        if (!_layout.Files.Exists(path))
        {
            return null;
        }

        var data = await _layout.Files.ReadAllBytesAsync(path, cancellationToken);
        return AccountFileFormat.Detect(data) switch
        {
            AccountFileFormat.Kind.Current => Vb6Binary.Read<Account>(data),
            AccountFileFormat.Kind.Pre210 => Vb6Binary.Read<Account>(AccountFileFormat.ConvertPre210(data)), // saved in the current layout next time
            // Reading it anyway would load zeros and the next save would overwrite the real data.
            _ => throw new InvalidDataException($"The account file of {login} ({data.Length} bytes) is in a layout this server doesn't know."),
        };
    }

    public Task SaveAsync(Account account, CancellationToken cancellationToken = default)
    {
        var login = account.LoginName;
        var data = Vb6Binary.Write(account);
        return Newest(login, banks: false, data, data, job => WriteAccountAsync(login, job.First, cancellationToken), cancellationToken);
    }

    private async Task WriteAccountAsync(string login, byte[] data, CancellationToken cancellationToken)
    {
        await _layout.Files.WriteAllBytesAsync(_layout.AccountFile(login), data, cancellationToken);
        await _layout.Files.WriteAllBytesAsync(_layout.AccountBackupFile(login), data, cancellationToken);
    }

    public async Task<PlayerBanks> LoadBanksAsync(string login, CancellationToken cancellationToken = default)
    {
        await SavesOfAsync(login);
        var banks = new PlayerBanks();
        await ReadPairAsync(_layout.BankFile(login), banks.Tabs[1], banks.Tabs[3], cancellationToken);
        await ReadPairAsync(_layout.MemberBankFile(login), banks.Tabs[2], banks.Tabs[4], cancellationToken);
        return banks;
    }

    public Task SaveBanksAsync(string login, PlayerBanks banks, CancellationToken cancellationToken = default)
    {
        var regular = Vb6Binary.Write(banks.Tabs[1], banks.Tabs[3]);
        var member = Vb6Binary.Write(banks.Tabs[2], banks.Tabs[4]);
        return Newest(login, banks: true, regular, member, job => WriteBanksAsync(login, job.First, job.Second, cancellationToken), cancellationToken);
    }

    private async Task WriteBanksAsync(string login, byte[] regular, byte[] member, CancellationToken cancellationToken)
    {
        await _layout.Files.WriteAllBytesAsync(_layout.BankFile(login), regular, cancellationToken);
        await _layout.Files.WriteAllBytesAsync(_layout.MemberBankFile(login), member, cancellationToken);
    }

    public Task SaveBankTabAsync(string login, int tab, Bank bank, CancellationToken cancellationToken = default)
    {
        if (tab is < 1 or > GameConstants.MaxBankTabs)
        {
            return Task.FromException(new ArgumentOutOfRangeException(nameof(tab), tab, "Bank tab must be 1-4."));
        }

        var tabData = Vb6Binary.Write(bank);
        // It changes part of the bank files: a whole save of the banks asked for after it must be written after it.
        return Saving(login, () => WriteBankTabAsync(login, tab, tabData, cancellationToken), cancellationToken, pending => pending.Banks = null);
    }

    private async Task WriteBankTabAsync(string login, int tab, byte[] tabData, CancellationToken cancellationToken)
    {
        var isMember = PlayerBanks.IsMemberTab(tab);
        var path = isMember ? _layout.MemberBankFile(login) : _layout.BankFile(login);
        var first = new Bank();
        var second = new Bank();
        await ReadPairAsync(path, first, second, cancellationToken);

        // Tabs 1/2 are the first record in their file, tabs 3/4 the second.
        byte[] data = tab <= 2 ? [.. tabData, .. Vb6Binary.Write(second)] : [.. Vb6Binary.Write(first), .. tabData];
        await _layout.Files.WriteAllBytesAsync(path, data, cancellationToken);
    }

    /// <summary>
    /// Runs a save of a login after the saves of that login asked for before it; saves of other logins don't wait
    /// for it (one may take long: a database that refused it and is asked again). The save is noted from now until
    /// it is written, so that a load of that login waits for it: a player back in before their last save has landed
    /// would otherwise get the data from before it.
    /// </summary>
    private Task Saving(string login, Func<Task> write, CancellationToken cancellationToken, Action<LoginSaves>? queued = null)
    {
        try
        {
            login = LegacyFileLayout.SafeName(login);
        }
        catch (ArgumentException)
        {
            return write(); // no such file can exist: the save fails on the name itself
        }

        LoginSaves pending;
        lock (_saving)
        {
            if (!_saving.TryGetValue(login, out pending!))
            {
                pending = new LoginSaves();
                _saving[login] = pending;
            }

            pending.Count++;
            queued?.Invoke(pending);
        }

        var save = InTurnAsync(pending, write, cancellationToken);
        if (save.IsCompleted)
        {
            Finished();
        }
        else
        {
            save.ContinueWith(_ => Finished());
        }

        return save;

        void Finished()
        {
            lock (_saving)
            {
                if (--pending.Count > 0)
                {
                    return;
                }

                _saving.Remove(login);
            }

            pending.Done.TrySetResult(true);
        }
    }

    /// <summary>
    /// A save of the whole account, or of the whole banks. While one of a login waits for its turn (the storage is
    /// slow, saves pile up), a newer one takes its place instead of waiting behind it: only the newest is written,
    /// where the older would have been, and both callers hear how that went. One that is being written is left alone.
    /// </summary>
    private Task Newest(string login, bool banks, byte[] first, byte[] second, Func<QueuedSave, Task> write, CancellationToken cancellationToken)
    {
        string? key;
        try
        {
            key = LegacyFileLayout.SafeName(login);
        }
        catch (ArgumentException)
        {
            key = null; // the save fails on the name itself
        }

        lock (_saving)
        {
            if (key is not null
                && _saving.TryGetValue(key, out var pending)
                && (banks ? pending.Banks : pending.Account) is { Task: { } waiting } queuedSave)
            {
                queuedSave.First = first;
                queuedSave.Second = second;
                return waiting;
            }
        }

        var job = new QueuedSave { First = first, Second = second };
        LoginSaves? mine = null;
        var save = Saving(login, Started, cancellationToken, pending =>
        {
            mine = pending;
            if (banks)
            {
                pending.Banks = job;
            }
            else
            {
                pending.Account = job;
            }
        });
        lock (_saving)
        {
            job.Task = save;
        }

        return save;

        Task Started()
        {
            // Its turn: from here on a newer save waits behind it.
            lock (_saving)
            {
                if (mine is not null && mine.Account == job)
                {
                    mine.Account = null;
                }

                if (mine is not null && mine.Banks == job)
                {
                    mine.Banks = null;
                }
            }

            return write(job);
        }
    }

    private static async Task InTurnAsync(LoginSaves pending, Func<Task> write, CancellationToken cancellationToken)
    {
        await pending.Turn.WaitAsync(cancellationToken);
        try
        {
            await write();
        }
        finally
        {
            pending.Turn.Release();
        }
    }

    /// <summary>Completes once no save of this login is queued or being written. A save's failure is its caller's to see.</summary>
    private async Task SavesOfAsync(string login)
    {
        login = LegacyFileLayout.SafeName(login);
        while (true)
        {
            LoginSaves? pending;
            lock (_saving)
            {
                if (!_saving.TryGetValue(login, out pending))
                {
                    return;
                }
            }

            await pending.Done.Task;
        }
    }

    /// <summary>A save that may still wait for its turn: what it will write (the newest asked for) and its task.</summary>
    private sealed class QueuedSave
    {
        public byte[] First = new byte[0];

        public byte[] Second = new byte[0];

        public Task? Task;
    }

    private sealed class LoginSaves
    {
        public int Count;

        /// <summary>The save of the account that waits for its turn, if one does.</summary>
        public QueuedSave? Account;

        /// <summary>The save of the banks that waits for its turn with no bank tab saved after it, if one does.</summary>
        public QueuedSave? Banks;

        /// <summary>One save of the login at a time, in the order they were asked for.</summary>
        public SemaphoreSlim Turn { get; } = new(1, 1);

        public TaskCompletionSource<bool> Done { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private async Task ReadPairAsync(string path, Bank first, Bank second, CancellationToken cancellationToken)
    {
        if (!_layout.Files.Exists(path))
        {
            return;
        }

        var reader = new Vb6Reader(await _layout.Files.ReadAllBytesAsync(path, cancellationToken));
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
            await _layout.AppendTextAsync(_layout.CharacterListFile, name + "\r\n", cancellationToken);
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
            await _layout.WriteTextAsync(_layout.CharacterListFile, string.Concat(remaining), cancellationToken);
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task<List<string>> ReadNamesAsync(CancellationToken cancellationToken)
    {
        var text = await _layout.ReadTextAsync(_layout.CharacterListFile, cancellationToken);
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
            return _layout.Files.Exists(path) ? Vb6Binary.Read<Guild>(await _layout.Files.ReadAllBytesAsync(path, cancellationToken)) : null;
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
            await _layout.Files.WriteAllBytesAsync(path, data, cancellationToken);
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
            await _layout.Files.DeleteAsync(_layout.GuildFile(fileId), cancellationToken);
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
                if (!reserved.Contains(id) && !_layout.Files.Exists(_layout.GuildFile(id)))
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
    private readonly ILegacyFileSystem _files;
    private readonly Func<int, string> _pathFor;

    public LegacyFileContentStore(ILegacyFileSystem files, int capacity, Func<int, string> pathFor)
    {
        _files = files;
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
            entries[i] = _files.Exists(path)
                ? Vb6Binary.Read<T>(await _files.ReadAllBytesAsync(path, cancellationToken))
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

        return _files.WriteAllBytesAsync(_pathFor(index), Vb6Binary.Write(value), cancellationToken);
    }
}
