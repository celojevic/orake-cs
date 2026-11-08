using Orake.Common.Game;

namespace Orake.Common.Storage;

/// <summary>
/// Player account and bank persistence. Implementations must be thread-safe. Logins are case-insensitive
/// and are passed without padding (see <see cref="Account.LoginName"/>).
/// <para>
/// The game keeps mutating the live objects after a save call returns, so <c>Save*</c> methods must capture
/// (serialize or copy) the data synchronously, before their first <c>await</c>.
/// </para>
/// </summary>
public interface IAccountStore
{
    Task<bool> ExistsAsync(string login, CancellationToken cancellationToken = default);

    /// <summary>Returns null if the account does not exist.</summary>
    Task<Account?> LoadAsync(string login, CancellationToken cancellationToken = default);

    Task SaveAsync(Account account, CancellationToken cancellationToken = default);

    /// <summary>Loads all bank tabs; missing tabs come back empty.</summary>
    Task<PlayerBanks> LoadBanksAsync(string login, CancellationToken cancellationToken = default);

    Task SaveBanksAsync(string login, PlayerBanks banks, CancellationToken cancellationToken = default);

    /// <summary>Replaces one bank tab (1-4) and leaves the others untouched.</summary>
    Task SaveBankTabAsync(string login, int tab, Bank bank, CancellationToken cancellationToken = default);
}

/// <summary>The global list of character names in use, for preventing duplicates.</summary>
public interface ICharacterNameRegistry
{
    Task<bool> IsTakenAsync(string name, CancellationToken cancellationToken = default);

    Task AddAsync(string name, CancellationToken cancellationToken = default);

    Task RemoveAsync(string name, CancellationToken cancellationToken = default);
}

/// <summary>Guild persistence, keyed by the guild's file id.</summary>
public interface IGuildStore
{
    /// <summary>Returns null if there is no guild with this id.</summary>
    Task<Guild?> LoadAsync(int fileId, CancellationToken cancellationToken = default);

    Task SaveAsync(Guild guild, CancellationToken cancellationToken = default);

    /// <summary>Removes a disbanded guild. Runs after any save of that guild started before it.</summary>
    Task DeleteAsync(int fileId, CancellationToken cancellationToken = default);

    /// <summary>
    /// The lowest file id from 1 to <paramref name="maxFileId"/> with no guild and not in <paramref name="reserved"/>,
    /// or 0 if all are taken (VB6 <c>Find_Guild_Save</c>).
    /// </summary>
    Task<int> FindFreeFileIdAsync(int maxFileId, IReadOnlyCollection<int> reserved, CancellationToken cancellationToken = default);
}

/// <summary>
/// Persistence for one kind of numbered game content (items, NPCs, maps...). Entries are 1-based.
/// </summary>
public interface IContentStore<T> where T : class
{
    int Capacity { get; }

    /// <summary>Loads every entry; the result is 1-based (index 0 unused). Missing entries are cleared defaults.</summary>
    Task<T[]> LoadAllAsync(CancellationToken cancellationToken = default);

    Task SaveAsync(int index, T value, CancellationToken cancellationToken = default);
}
