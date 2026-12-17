using Orake.PlayerIO.Host;
using Orake.PlayerIO.Storage;

namespace Orake.Tests;

/// <summary>The data folder kept in a database (Player.IO's BigDB in the room; one in memory here).</summary>
public sealed class BigDbFileSystemTests
{
    private readonly MemoryDb _db = new();

    private readonly RoomScheduler _scheduler = new();

    private BigDbFileSystem Open() => new(_db, new ContentArchive([]), _scheduler) { RetryDelaysMs = [1, 2, 3] };

    /// <summary>Runs the room's timer ticks (which resume what waits in the scheduler) until the work is done.</summary>
    private async Task TickUntilDoneAsync(Task work)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!work.IsCompleted && DateTime.UtcNow < deadline)
        {
            _scheduler.BeginEvent();
            _scheduler.ResumeWaiting();
            await Task.Delay(1);
        }

        Assert.True(work.IsCompleted, "The work did not finish.");
    }

    /// <summary>The file system as a new room finds it: only what reached the database is there.</summary>
    private async Task<BigDbFileSystem> ReopenAsync()
    {
        var files = Open();
        await files.LoadIndexAsync();
        return files;
    }

    [Fact]
    public async Task FilesAreStoredReadAppendedAndDeleted()
    {
        var files = await ReopenAsync();
        Assert.False(files.Exists("accounts/bob.bin"));

        await files.WriteAllBytesAsync("accounts\\Bob.bin", [1, 2, 3]);
        await files.AppendAllBytesAsync("accounts/charlist.txt", [65]);
        await files.AppendAllBytesAsync("accounts/charlist.txt", [66]);
        Assert.True(files.Exists("accounts/bob.bin"));
        Assert.Equal(new byte[] { 1, 2, 3 }, await files.ReadAllBytesAsync("ACCOUNTS/bob.bin"));
        Assert.Equal(new byte[] { 65, 66 }, await files.ReadAllBytesAsync("accounts/charlist.txt"));

        // A new room knows the files from the index objects.
        var later = await ReopenAsync();
        Assert.Equal(2, later.StoredCount);
        Assert.Equal(new byte[] { 1, 2, 3 }, await later.ReadAllBytesAsync("accounts/bob.bin"));

        await later.DeleteAsync("accounts/bob.bin");
        Assert.False(later.Exists("accounts/bob.bin"));
        Assert.False((await ReopenAsync()).Exists("accounts/bob.bin"));
    }

    [Fact]
    public async Task TwoNewFilesInOneFolderAtOnceAreBothInTheIndex()
    {
        var files = await ReopenAsync();
        await files.WriteAllBytesAsync("guilds/guild1.dat", [1]); // the folder has its index object

        // Two stores write a new file each. BigDB answers the file saves, then the index saves the other way round
        // (answers don't have to come in the order of the calls).
        _db.Hold = true;
        var first = files.WriteAllBytesAsync("guilds/guild2.dat", [2]);
        var second = files.WriteAllBytesAsync("guilds/guild3.dat", [3]);
        await AnswerFilesFirstThenNewestAsync(Task.WhenAll(first, second));

        // A new room finds files by the index: a file missing from it is lost to the game.
        var later = await ReopenAsync();
        Assert.True(later.Exists("guilds/guild2.dat"), "guild2.dat is not in the index.");
        Assert.True(later.Exists("guilds/guild3.dat"), "guild3.dat is not in the index.");
    }

    [Fact]
    public async Task TwoNewFilesInANewFolderAtOnceShareOneIndexObject()
    {
        var files = await ReopenAsync();

        _db.Hold = true;
        var first = files.WriteAllBytesAsync("reports/a.txt", [1]);
        var second = files.WriteAllBytesAsync("reports/b.txt", [2]);
        await AnswerFilesFirstThenNewestAsync(Task.WhenAll(first, second));
        Assert.Equal(1, _db.Loads.Count(key => key.StartsWith(BigDbFileSystem.IndexTable + "/freports", StringComparison.Ordinal)));

        var later = await ReopenAsync();
        Assert.True(later.Exists("reports/a.txt"), "a.txt is not in the index.");
        Assert.True(later.Exists("reports/b.txt"), "b.txt is not in the index.");
    }

    [Fact]
    public async Task ASaveBigDbRefusedIsTriedAgain()
    {
        var files = await ReopenAsync();
        await files.WriteAllBytesAsync("accounts/bob.bin", [1]);

        _db.FailSaves = 2;
        var save = files.WriteAllBytesAsync("accounts/bob.bin", [2]);
        await TickUntilDoneAsync(save);
        await save;

        Assert.Equal(new byte[] { 2 }, await (await ReopenAsync()).ReadAllBytesAsync("accounts/bob.bin"));
    }

    [Fact]
    public async Task ASaveBigDbKeepsRefusingFailsAfterAFewTries()
    {
        var files = await ReopenAsync();
        await files.WriteAllBytesAsync("accounts/bob.bin", [1]);
        var savesBefore = _db.Saves;

        _db.FailSaves = 100;
        var save = files.WriteAllBytesAsync("accounts/bob.bin", [2]);
        await TickUntilDoneAsync(save);
        await Assert.ThrowsAsync<InvalidOperationException>(() => save);
        Assert.Equal(4, _db.Saves - savesBefore); // the save and three more tries

        // The next save of the file is not held up, and stores the newest data.
        _db.FailSaves = 0;
        await files.WriteAllBytesAsync("accounts/bob.bin", [3]);
        Assert.Equal(new byte[] { 3 }, await (await ReopenAsync()).ReadAllBytesAsync("accounts/bob.bin"));
    }

    // Once the room has closed, nothing says its timer still runs: a pause would never end, and the last player's
    // save would be lost with it. So the further tries come at once.

    [Fact]
    public async Task ASaveRefusedAfterTheRoomClosedIsTriedAgainAtOnce()
    {
        var files = await ReopenAsync();
        await files.WriteAllBytesAsync("accounts/bob.bin", [1]);

        _scheduler.Close();
        _db.FailSaves = 2;
        await files.WriteAllBytesAsync("accounts/bob.bin", [2]).WaitAsync(TimeSpan.FromSeconds(1)); // no timer ticks

        Assert.Equal(new byte[] { 2 }, await (await ReopenAsync()).ReadAllBytesAsync("accounts/bob.bin"));
    }

    [Fact]
    public async Task ASaveWaitingToBeTriedAgainIsTriedWhenTheRoomCloses()
    {
        var files = await ReopenAsync();
        files.RetryDelaysMs = [60000, 60000, 60000];
        await files.WriteAllBytesAsync("accounts/bob.bin", [1]);

        _db.FailSaves = 1;
        var save = files.WriteAllBytesAsync("accounts/bob.bin", [2]);
        Assert.False(save.IsCompleted);
        _scheduler.Close();
        await save.WaitAsync(TimeSpan.FromSeconds(1));

        Assert.Equal(new byte[] { 2 }, await (await ReopenAsync()).ReadAllBytesAsync("accounts/bob.bin"));
    }

    [Fact]
    public async Task ASaveKeptBeingRefusedAfterTheRoomClosedStillFailsAfterAFewTries()
    {
        var files = await ReopenAsync();
        await files.WriteAllBytesAsync("accounts/bob.bin", [1]);
        var savesBefore = _db.Saves;

        _scheduler.Close();
        _db.FailSaves = 100;
        var save = files.WriteAllBytesAsync("accounts/bob.bin", [2]);
        await Assert.ThrowsAsync<InvalidOperationException>(() => save.WaitAsync(TimeSpan.FromSeconds(1)));
        Assert.Equal(4, _db.Saves - savesBefore);
    }

    /// <summary>
    /// Answers the waiting calls until the work is done: those for files in the order they were made, then the others
    /// newest first.
    /// </summary>
    private async Task AnswerFilesFirstThenNewestAsync(Task work)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!work.IsCompleted)
        {
            Assert.True(DateTime.UtcNow < deadline, "The writes did not finish; waiting: " + string.Join(", ", _db.Waiting));
            if (_db.Waiting.Count > 0)
            {
                _db.Answer(_db.Waiting.FirstOrDefault(c => c.Table == BigDbFileSystem.FilesTable) ?? _db.Waiting[^1]);
            }

            // Let the code that awaited the answer run: it makes the next calls.
            await Task.Delay(1);
        }

        await work;
        _db.Hold = false;
    }

    /// <summary>
    /// A database in memory that answers like BigDB: every load gives a new copy of the object, a save stores the
    /// object as it was when the save was called, and (when held) answers come when the test lets them.
    /// </summary>
    internal sealed class MemoryDb : IRoomDb
    {
        private readonly Dictionary<string, Dictionary<string, object>> _stored = new();

        /// <summary>Calls waiting for their answer, oldest first.</summary>
        public List<Call> Waiting { get; } = new();

        /// <summary>While set, calls wait in <see cref="Waiting"/> for the test to answer them.</summary>
        public bool Hold { get; set; }

        /// <summary>How many of the next saves fail, as when BigDB is away for a moment.</summary>
        public int FailSaves { get; set; }

        public int Saves { get; private set; }

        /// <summary>Every object loaded on its own, as "table/key".</summary>
        public List<string> Loads { get; } = new();

        public Task<IRoomDbObject> LoadOrCreateAsync(string table, string key)
        {
            Loads.Add(table + "/" + key);
            return Run("load", table, key, () => (IRoomDbObject)new Obj(table, key, Copy(table, key)));
        }

        public Task<IRoomDbObject?[]> LoadKeysAsync(string table, string[] keys) =>
            Run("load", table, string.Join(",", keys), () => keys
                .Where(k => _stored.ContainsKey(table + "/" + k))
                .Select(k => (IRoomDbObject?)new Obj(table, k, Copy(table, k)))
                .ToArray());

        public Task SaveAsync(IRoomDbObject value)
        {
            var snapshot = new Dictionary<string, object>(((Obj)value).Values);
            return Run("save", value.Table, value.Key, () =>
            {
                Saves++;
                if (FailSaves > 0)
                {
                    FailSaves--;
                    throw new InvalidOperationException("BigDB is away.");
                }

                _stored[value.Table + "/" + value.Key] = snapshot;
                return true;
            });
        }

        public Task DeleteAsync(string table, string key) => Run("delete", table, key, () => _stored.Remove(table + "/" + key));

        private Dictionary<string, object> Copy(string table, string key) =>
            _stored.TryGetValue(table + "/" + key, out var values) ? new Dictionary<string, object>(values) : new Dictionary<string, object>();

        private Task<T> Run<T>(string what, string table, string key, Func<T> answer)
        {
            var result = new TaskCompletionSource<T>();
            var call = new Call(what, table, key, () =>
            {
                try
                {
                    result.SetResult(answer());
                }
                catch (Exception ex)
                {
                    result.SetException(ex);
                }
            });
            if (Hold)
            {
                Waiting.Add(call);
            }
            else
            {
                call.Answer();
            }

            return result.Task;
        }

        /// <summary>Answers one waiting call.</summary>
        public void Answer(Call call)
        {
            Assert.True(Waiting.Remove(call));
            call.Answer();
        }

        internal sealed class Call(string what, string table, string key, Action answer)
        {
            public string What { get; } = what;

            public string Table { get; } = table;

            public string Key { get; } = key;

            public Action Answer { get; } = answer;

            public override string ToString() => $"{What} {Table}/{Key}";
        }

        private sealed class Obj(string table, string key, Dictionary<string, object> values) : IRoomDbObject
        {
            public Dictionary<string, object> Values { get; } = values;

            public string Table { get; } = table;

            public string Key { get; } = key;

            public string GetString(string name, string defaultValue) => Values.TryGetValue(name, out var value) ? (string)value : defaultValue;

            public byte[] GetBytes(string name, byte[] defaultValue) => Values.TryGetValue(name, out var value) ? (byte[])value : defaultValue;

            public void Set(string name, string value) => Values[name] = value;

            public void Set(string name, byte[] value) => Values[name] = value;
        }
    }
}
