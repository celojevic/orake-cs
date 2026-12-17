namespace Orake.PlayerIO.Storage;

/// <summary>
/// The database calls <see cref="BigDbFileSystem"/> makes, as tasks. In the room this is Player.IO's BigDB
/// (<c>BigDbStore</c>); the tests put a database in memory behind it.
/// </summary>
public interface IRoomDb
{
    /// <summary>The object with this key, made (empty, not saved yet) if there is none.</summary>
    Task<IRoomDbObject> LoadOrCreateAsync(string table, string key);

    /// <summary>The objects with these keys that exist; the others are missing from the result or null.</summary>
    Task<IRoomDbObject?[]> LoadKeysAsync(string table, string[] keys);

    /// <summary>Stores the object as it is now, replacing what the database has.</summary>
    Task SaveAsync(IRoomDbObject value);

    Task DeleteAsync(string table, string key);
}

/// <summary>One object of the database: named values, changed in memory and stored by <see cref="IRoomDb.SaveAsync"/>.</summary>
public interface IRoomDbObject
{
    string Table { get; }

    string Key { get; }

    string GetString(string name, string defaultValue);

    byte[] GetBytes(string name, byte[] defaultValue);

    void Set(string name, string value);

    void Set(string name, byte[] value);
}
