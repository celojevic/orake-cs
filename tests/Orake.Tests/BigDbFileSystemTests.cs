using Orake.PlayerIO.Host;
using Orake.PlayerIO.Storage;

namespace Orake.Tests;

/// <summary>The data folder kept in a database (Player.IO's BigDB in the room; one in memory here).</summary>
public sealed class BigDbFileSystemTests
{
    private readonly MemoryDb _db = new();

    private BigDbFileSystem Open() => new(_db, new ContentArchive([]), new RoomScheduler());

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

        public Task<IRoomDbObject> LoadOrCreateAsync(string table, string key) =>
            Run("load", table, key, () => (IRoomDbObject)new Obj(table, key, Copy(table, key)));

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
