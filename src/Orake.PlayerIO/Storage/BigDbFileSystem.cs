using Microsoft.Extensions.Logging;
using Orake.Storage.LegacyFiles;
using Orake.PlayerIO.Host;
using PlayerIO.GameLibrary;

namespace Orake.PlayerIO.Storage;

/// <summary>
/// The legacy data folder on Player.IO: files players change live in BigDB (one object per file in
/// <see cref="FilesTable"/>), and the game content packed into the assembly shows through where BigDB has no copy.
/// </summary>
/// <remarks>
/// <see cref="Exists"/> must answer at once, so the paths stored in BigDB are listed in index objects (one per top
/// folder, in <see cref="IndexTable"/>) that <see cref="LoadIndexAsync"/> reads when the room starts. Operations on the
/// same path run one after another, as on disk.
/// </remarks>
public sealed class BigDbFileSystem : ILegacyFileSystem
{
    public const string FilesTable = "Files";
    public const string IndexTable = "FileIndex";

    /// <summary>The index object listing the folders that have an index object.</summary>
    private const string FoldersKey = "_folders";

    /// <summary>Marks a content path deleted in the index.</summary>
    private const string Deleted = "-";

    private readonly BigDB _db;
    private readonly ContentArchive _content;
    private readonly RoomScheduler _scheduler;
    private readonly Action<Action> _onRoom;
    private readonly ILogger _logger;
    private readonly HashSet<string> _stored = new(StringComparer.Ordinal);
    private readonly HashSet<string> _deletedContent = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DatabaseObject> _objects = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Task> _tails = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DatabaseObject> _indexes = new(StringComparer.Ordinal);
    private DatabaseObject? _folders;

    /// <param name="onRoom">Runs a BigDB callback the way the room runs its events (locked, then drained).</param>
    public BigDbFileSystem(BigDB db, ContentArchive content, RoomScheduler scheduler, Action<Action> onRoom, ILogger logger)
    {
        _db = db;
        _content = content;
        _scheduler = scheduler;
        _onRoom = onRoom;
        _logger = logger;
    }

    public int StoredCount => _stored.Count;

    public async Task LoadIndexAsync()
    {
        _folders = await LoadOrCreateAsync(IndexTable, FoldersKey);
        var folders = Lines(_folders.GetString("names", string.Empty));
        if (folders.Length > 0)
        {
            foreach (var index in await LoadKeysAsync(IndexTable, folders.Select(IndexKey).ToArray()))
            {
                if (index is null)
                {
                    continue;
                }

                var folder = folders.First(f => IndexKey(f) == index.Key);
                _indexes[folder] = index;
                foreach (var line in Lines(index.GetString("names", string.Empty)))
                {
                    if (line.StartsWith(Deleted, StringComparison.Ordinal))
                    {
                        _deletedContent.Add(line.Substring(Deleted.Length));
                    }
                    else
                    {
                        _stored.Add(line);
                    }
                }
            }
        }
    }

    public bool Exists(string path)
    {
        var key = RoomPaths.Normalize(path);
        return _stored.Contains(key) || (_content.Contains(key) && !_deletedContent.Contains(key));
    }

    public Task<byte[]> ReadAllBytesAsync(string path, CancellationToken cancellationToken = default)
    {
        var key = RoomPaths.Normalize(path);
        return Serialize(key, () => ReadCoreAsync(key));
    }

    public Task WriteAllBytesAsync(string path, byte[] data, CancellationToken cancellationToken = default)
    {
        var key = RoomPaths.Normalize(path);
        return Serialize(key, async () =>
        {
            await WriteCoreAsync(key, data);
            return true;
        });
    }

    public Task AppendAllBytesAsync(string path, byte[] data, CancellationToken cancellationToken = default)
    {
        var key = RoomPaths.Normalize(path);
        return Serialize(key, async () =>
        {
            var existing = Exists(key) ? await ReadCoreAsync(key) : new byte[0];
            var joined = new byte[existing.Length + data.Length];
            Array.Copy(existing, joined, existing.Length);
            Array.Copy(data, 0, joined, existing.Length, data.Length);
            await WriteCoreAsync(key, joined);
            return true;
        });
    }

    public Task DeleteAsync(string path, CancellationToken cancellationToken = default)
    {
        var key = RoomPaths.Normalize(path);
        return Serialize(key, async () =>
        {
            if (_stored.Remove(key))
            {
                _objects.Remove(key);
                await DeleteKeyAsync(RoomPaths.Key(key));
            }

            if (_content.Contains(key))
            {
                _deletedContent.Add(key);
            }

            await SaveIndexAsync(RoomPaths.Folder(key));
            return true;
        });
    }

    private async Task<byte[]> ReadCoreAsync(string key)
    {
        if (_stored.Contains(key))
        {
            if (!_objects.TryGetValue(key, out var stored))
            {
                stored = await LoadOrCreateAsync(FilesTable, RoomPaths.Key(key));
                _objects[key] = stored;
            }

            return stored.GetBytes("data", new byte[0]);
        }

        if (_content.Contains(key) && !_deletedContent.Contains(key))
        {
            // Unpacking content is the slow part of loading the world; spread it over room events.
            if (_scheduler.ShouldYield)
            {
                await _scheduler.YieldAsync();
            }

            return _content.Read(key);
        }

        throw new InvalidOperationException($"Could not find file '{key}'.");
    }

    private async Task WriteCoreAsync(string key, byte[] data)
    {
        if (!_objects.TryGetValue(key, out var stored))
        {
            stored = await LoadOrCreateAsync(FilesTable, RoomPaths.Key(key));
            _objects[key] = stored;
        }

        stored.Set("data", data);
        await SaveAsync(stored);
        if (_stored.Add(key) | _deletedContent.Remove(key))
        {
            await SaveIndexAsync(RoomPaths.Folder(key));
        }
    }

    /// <summary>Writes the index object of a folder, creating it (and listing it) the first time.</summary>
    private async Task SaveIndexAsync(string folder)
    {
        var names = _stored.Where(p => RoomPaths.Folder(p) == folder)
            .Concat(_deletedContent.Where(p => RoomPaths.Folder(p) == folder).Select(p => Deleted + p))
            .OrderBy(p => p, StringComparer.Ordinal);
        if (!_indexes.TryGetValue(folder, out var index))
        {
            index = await LoadOrCreateAsync(IndexTable, IndexKey(folder));
            _indexes[folder] = index;
            var folders = Lines(_folders!.GetString("names", string.Empty)).Concat(new[] { folder }).Distinct().ToArray();
            _folders.Set("names", string.Join("\n", folders));
            await SaveAsync(_folders);
        }

        index.Set("names", string.Join("\n", names));
        await SaveAsync(index);
    }

    private static string IndexKey(string folder) => "f" + RoomPaths.Key(folder);

    private static string[] Lines(string text) => text.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Runs operations on one path in order.</summary>
    private Task<T> Serialize<T>(string key, Func<Task<T>> operation)
    {
        var previous = _tails.TryGetValue(key, out var tail) ? tail : Task.CompletedTask;
        var task = RunAfterAsync(previous, operation);
        _tails[key] = task;
        task.ContinueWith(_ =>
        {
            if (_tails.TryGetValue(key, out var current) && current == task)
            {
                _tails.Remove(key);
            }
        });
        return task;
    }

    private static async Task<T> RunAfterAsync<T>(Task previous, Func<Task<T>> operation)
    {
        try
        {
            await previous;
        }
        catch (Exception)
        {
            // The earlier operation's caller sees its failure; this one still runs.
        }

        return await operation();
    }

    // ----- BigDB calls as tasks. Callbacks come back through the room so game code stays on one thread. -----

    private Task<DatabaseObject> LoadOrCreateAsync(string table, string key)
    {
        var result = new TaskCompletionSource<DatabaseObject>();
        _db.LoadOrCreate(table, key, o => _onRoom(() => result.TrySetResult(o)), e => _onRoom(() => result.TrySetException(Fail("load", table, key, e))));
        return result.Task;
    }

    private Task<DatabaseObject[]> LoadKeysAsync(string table, string[] keys)
    {
        var result = new TaskCompletionSource<DatabaseObject[]>();
        _db.LoadKeys(table, keys, o => _onRoom(() => result.TrySetResult(o)), e => _onRoom(() => result.TrySetException(Fail("load", table, string.Join(",", keys), e))));
        return result.Task;
    }

    private Task SaveAsync(DatabaseObject o)
    {
        var result = new TaskCompletionSource<bool>();
        o.Save(false, true, () => _onRoom(() => result.TrySetResult(true)), e => _onRoom(() => result.TrySetException(Fail("save", o.Table, o.Key, e))));
        return result.Task;
    }

    private Task DeleteKeyAsync(string key)
    {
        var result = new TaskCompletionSource<bool>();
        _db.DeleteKeys(FilesTable, new[] { key }, () => _onRoom(() => result.TrySetResult(true)), e => _onRoom(() => result.TrySetException(Fail("delete", FilesTable, key, e))));
        return result.Task;
    }

    private Exception Fail(string what, string table, string key, PlayerIOError error)
    {
        _logger.LogError(null, "BigDB {What} of {Table}/{Key} failed: {Error}", what, table, key, error.Message);
        return new InvalidOperationException($"BigDB {what} of {table}/{key} failed: {error.Message}");
    }
}
