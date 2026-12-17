using Microsoft.Extensions.Logging;
using PlayerIO.GameLibrary;

namespace Orake.PlayerIO.Storage;

/// <summary>
/// Player.IO's BigDB as tasks. Its callbacks come back through the room, so the code that awaits them stays on the
/// room's one thread.
/// </summary>
public sealed class BigDbStore : IRoomDb
{
    private readonly BigDB _db;
    private readonly Action<Action> _onRoom;
    private readonly ILogger _logger;

    /// <param name="onRoom">Runs a BigDB callback the way the room runs its events (locked, then drained).</param>
    public BigDbStore(BigDB db, Action<Action> onRoom, ILogger logger)
    {
        _db = db;
        _onRoom = onRoom;
        _logger = logger;
    }

    public Task<IRoomDbObject> LoadOrCreateAsync(string table, string key)
    {
        var result = new TaskCompletionSource<IRoomDbObject>();
        _db.LoadOrCreate(table, key, o => _onRoom(() => result.TrySetResult(new Stored(o))), e => _onRoom(() => result.TrySetException(Fail("load", table, key, e))));
        return result.Task;
    }

    public Task<IRoomDbObject?[]> LoadKeysAsync(string table, string[] keys)
    {
        var result = new TaskCompletionSource<IRoomDbObject?[]>();
        _db.LoadKeys(
            table,
            keys,
            found => _onRoom(() => result.TrySetResult(found.Select(o => o is null ? null : (IRoomDbObject)new Stored(o)).ToArray())),
            e => _onRoom(() => result.TrySetException(Fail("load", table, string.Join(",", keys), e))));
        return result.Task;
    }

    public Task SaveAsync(IRoomDbObject value)
    {
        var o = ((Stored)value).Object;
        var result = new TaskCompletionSource<bool>();
        o.Save(false, true, () => _onRoom(() => result.TrySetResult(true)), e => _onRoom(() => result.TrySetException(Fail("save", o.Table, o.Key, e))));
        return result.Task;
    }

    public Task DeleteAsync(string table, string key)
    {
        var result = new TaskCompletionSource<bool>();
        _db.DeleteKeys(table, new[] { key }, () => _onRoom(() => result.TrySetResult(true)), e => _onRoom(() => result.TrySetException(Fail("delete", table, key, e))));
        return result.Task;
    }

    private Exception Fail(string what, string table, string key, PlayerIOError error)
    {
        _logger.LogError(null, "BigDB {What} of {Table}/{Key} failed: {Error}", what, table, key, error.Message);
        return new InvalidOperationException($"BigDB {what} of {table}/{key} failed: {error.Message}");
    }

    private sealed class Stored(DatabaseObject o) : IRoomDbObject
    {
        public DatabaseObject Object { get; } = o;

        public string Table => Object.Table;

        public string Key => Object.Key;

        public string GetString(string name, string defaultValue) => Object.GetString(name, defaultValue);

        public byte[] GetBytes(string name, byte[] defaultValue) => Object.GetBytes(name, defaultValue);

        public void Set(string name, string value) => Object.Set(name, value);

        public void Set(string name, byte[] value) => Object.Set(name, value);
    }
}
