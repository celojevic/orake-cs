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

    // A player's account is saved often. While the storage is slow, saves of one login pile up; of those that haven't
    // started only the newest needs writing.

    [Fact]
    public async Task OfALoginsSavesStillWaitingOnlyTheNewestIsWritten()
    {
        _files.HoldWrites();
        var writing = _store.SaveAsync(new Account { Login = "bob".PadRight(12), Access = 1 }); // being written
        var waiting = _store.SaveAsync(new Account { Login = "bob".PadRight(12), Access = 2 });
        var newest = _store.SaveAsync(new Account { Login = "bob".PadRight(12), Access = 3 });
        var load = _store.LoadAsync("bob");
        _files.ReleaseWrites();

        Assert.Equal(3, (await load)!.Access);
        await Task.WhenAll(writing, waiting, newest);
        Assert.Equal(2, _files.Written.Count(path => path.EndsWith("/accounts/bob.bin", StringComparison.Ordinal)));
        Assert.Equal(2, _files.Written.Count(path => path.EndsWith("/temp_accounts/bob.bin", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task OfALoginsBankSavesStillWaitingOnlyTheNewestIsWritten()
    {
        _files.HoldWrites();
        var writing = _store.SaveAsync(new Account { Login = "bob".PadRight(12) }); // being written: the banks wait
        var waiting = _store.SaveBanksAsync("bob", Banks(firstTabItem: 1));
        var account = _store.SaveAsync(new Account { Login = "bob".PadRight(12), Access = 2 });
        var newest = _store.SaveBanksAsync("bob", Banks(firstTabItem: 2));
        var load = _store.LoadBanksAsync("bob");
        _files.ReleaseWrites();

        Assert.Equal(2, (await load).Tabs[1].Items[1].ItemNum);
        await Task.WhenAll(writing, waiting, account, newest);
        Assert.Equal(1, _files.Written.Count(path => path.EndsWith("/banks/bob.bin", StringComparison.Ordinal)));
        Assert.Equal(1, _files.Written.Count(path => path.EndsWith("/banks_m/bob.bin", StringComparison.Ordinal)));
        Assert.Equal(2, (await _store.LoadAsync("bob"))!.Access);
    }

    [Fact]
    public async Task ABankTabSavedBetweenTwoBankSavesKeepsItsPlace()
    {
        _files.HoldWrites();
        var writing = _store.SaveAsync(new Account { Login = "bob".PadRight(12) }); // being written: the rest waits
        var first = _store.SaveBanksAsync("bob", Banks(firstTabItem: 1, thirdTabItem: 10));
        var tab = new Bank();
        tab.Items[1].ItemNum = 5;
        var one = _store.SaveBankTabAsync("bob", 1, tab); // reads what the first wrote, keeps its third tab
        _files.ReleaseWrites();
        await Task.WhenAll(writing, first, one);
        var banks = await _store.LoadBanksAsync("bob");
        Assert.Equal((5, 10), (banks.Tabs[1].Items[1].ItemNum, banks.Tabs[3].Items[1].ItemNum));

        // A whole save after the tab's is not written in place of the one before it.
        _files.HoldWrites();
        writing = _store.SaveAsync(new Account { Login = "bob".PadRight(12) });
        first = _store.SaveBanksAsync("bob", Banks(firstTabItem: 1, thirdTabItem: 10));
        one = _store.SaveBankTabAsync("bob", 1, tab);
        var last = _store.SaveBanksAsync("bob", Banks(firstTabItem: 2, thirdTabItem: 20));
        _files.ReleaseWrites();
        await Task.WhenAll(writing, first, one, last);
        banks = await _store.LoadBanksAsync("bob");
        Assert.Equal((2, 20), (banks.Tabs[1].Items[1].ItemNum, banks.Tabs[3].Items[1].ItemNum));
    }

    [Fact]
    public async Task ASaveThatFollowsAFailedOneIsStillWritten()
    {
        _files.HoldWrites();
        _files.FailWrites = true;
        var failing = _store.SaveAsync(new Account { Login = "bob".PadRight(12), Access = 1 });
        var waiting = _store.SaveAsync(new Account { Login = "bob".PadRight(12), Access = 2 });
        var newest = _store.SaveAsync(new Account { Login = "bob".PadRight(12), Access = 3 });
        _files.ReleaseWrites();
        await Assert.ThrowsAsync<IOException>(() => failing);
        _files.FailWrites = false;
        await _store.SaveAsync(new Account { Login = "bob".PadRight(12), Access = 4 });

        Assert.Equal(4, (await _store.LoadAsync("bob"))!.Access);
        await Assert.ThrowsAnyAsync<IOException>(() => Task.WhenAll(waiting, newest)); // they were written while it failed
    }

    private static PlayerBanks Banks(int firstTabItem, int thirdTabItem = 0)
    {
        var banks = new PlayerBanks();
        banks.Tabs[1].Items[1].ItemNum = firstTabItem;
        banks.Tabs[3].Items[1].ItemNum = thirdTabItem;
        return banks;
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
