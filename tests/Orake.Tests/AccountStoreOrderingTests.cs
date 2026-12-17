using Orake.Common.Game;
using Orake.Common.Storage;
using Orake.Storage.LegacyFiles;

namespace Orake.Tests;

/// <summary>
/// Loads against saves that are still on their way to storage. Where a write takes a while (a database instead of the
/// disk), a player who logs out and straight back in must get what the logout saved, not what was stored before.
/// </summary>
public sealed class AccountStoreOrderingTests
{
    private readonly SlowFiles _files = new();
    private readonly LegacyFileAccountStore _store;

    public AccountStoreOrderingTests()
    {
        _store = new LegacyFileAccountStore(new LegacyFileLayout(Path.Combine(Path.GetTempPath(), "orake-tests", "slow"), _files));
    }

    [Fact]
    public async Task LoadingAnAccountWaitsForItsSaveQueuedBehindAnother()
    {
        await _store.SaveAsync(new Account { Login = "bob".PadRight(12), Access = 1 });

        _files.HoldWrites();
        var other = _store.SaveAsync(new Account { Login = "amy".PadRight(12) }); // being written
        var save = _store.SaveAsync(new Account { Login = "bob".PadRight(12), Access = 2 }); // waits for amy's
        var load = _store.LoadAsync("bob");
        _files.ReleaseWrites();

        Assert.Equal(2, (await load)!.Access);
        await Task.WhenAll(other, save);
    }

    [Fact]
    public async Task LoadingBanksWaitsForTheirSaveQueuedBehindTheAccount()
    {
        var account = new Account { Login = "bob".PadRight(12) };
        var banks = new PlayerBanks();
        banks.Tabs[1].Items[1].ItemNum = 500;

        _files.HoldWrites();
        var saveAccount = _store.SaveAsync(account); // being written
        var saveBanks = _store.SaveBanksAsync("bob", banks); // waits for the account
        var load = _store.LoadBanksAsync("Bob");
        _files.ReleaseWrites();

        Assert.Equal(500, (await load).Tabs[1].Items[1].ItemNum);
        await Task.WhenAll(saveAccount, saveBanks);
    }

    [Fact]
    public async Task AnAccountExistsWhileItsFirstSaveIsBeingWritten()
    {
        _files.HoldWrites();
        var save = _store.SaveAsync(new Account { Login = "new".PadRight(12) });
        var exists = _store.ExistsAsync("new");
        _files.ReleaseWrites();

        Assert.True(await exists);
        await save;
    }

    [Fact]
    public async Task ALoadStillWorksAfterASaveFailed()
    {
        await _store.SaveAsync(new Account { Login = "bob".PadRight(12), Access = 1 });

        _files.FailWrites = true;
        await Assert.ThrowsAsync<IOException>(() => _store.SaveAsync(new Account { Login = "bob".PadRight(12), Access = 2 }));
        _files.FailWrites = false;

        Assert.Equal(1, (await _store.LoadAsync("bob"))!.Access);
    }

    [Fact]
    public async Task OneLoginsSlowSaveDoesNotHoldUpAnotherLogin()
    {
        // Amy's save is stuck (a database that refused it and is being asked again).
        _files.HoldWrites(onlyOf: "amy");
        var stuck = _store.SaveAsync(new Account { Login = "amy".PadRight(12) });

        var save = _store.SaveAsync(new Account { Login = "bob".PadRight(12), Access = 2 });
        await save.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(2, (await _store.LoadAsync("bob").WaitAsync(TimeSpan.FromSeconds(2)))!.Access);
        await _store.SaveBanksAsync("bob", new PlayerBanks()).WaitAsync(TimeSpan.FromSeconds(2));
        Assert.False(stuck.IsCompleted);

        _files.ReleaseWrites();
        await stuck;
    }

    /// <summary>Files in memory whose writes can be held back, like writes that wait for a database.</summary>
    private sealed class SlowFiles : ILegacyFileSystem
    {
        private readonly Dictionary<string, byte[]> _files = new(StringComparer.OrdinalIgnoreCase);
        private TaskCompletionSource _writes = Completed();

        public bool FailWrites { get; set; }

        private string? _heldOnly;

        /// <summary>Every path written, in the order the writes landed.</summary>
        public List<string> Written { get; } = new();

        /// <param name="onlyOf">Hold only the files with this in their path.</param>
        public void HoldWrites(string? onlyOf = null)
        {
            _heldOnly = onlyOf;
            _writes = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        public void ReleaseWrites() => _writes.TrySetResult();

        public bool Exists(string path)
        {
            lock (_files)
            {
                return _files.ContainsKey(path);
            }
        }

        public Task<byte[]> ReadAllBytesAsync(string path, CancellationToken cancellationToken = default)
        {
            lock (_files)
            {
                return Task.FromResult(_files[path]);
            }
        }

        public async Task WriteAllBytesAsync(string path, byte[] data, CancellationToken cancellationToken = default)
        {
            if (_heldOnly is null || path.Contains(_heldOnly, StringComparison.OrdinalIgnoreCase))
            {
                await _writes.Task;
            }

            if (FailWrites)
            {
                throw new IOException("The storage is away.");
            }

            lock (_files)
            {
                _files[path] = data;
                Written.Add(path.Replace('\\', '/'));
            }
        }

        public Task AppendAllBytesAsync(string path, byte[] data, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task DeleteAsync(string path, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        private static TaskCompletionSource Completed()
        {
            var done = new TaskCompletionSource();
            done.SetResult();
            return done;
        }
    }
}
