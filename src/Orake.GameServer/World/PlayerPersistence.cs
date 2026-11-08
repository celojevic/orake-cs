using Microsoft.Extensions.Logging;
using Orake.Common.Storage;
using Orake.GameServer.Networking;

namespace Orake.GameServer.World;

/// <summary>
/// Saving a player (VB6 <c>SavePlayer</c>/<c>SaveBank</c>/<c>SaveBankMember</c>): store the data and relay it to the
/// other game servers through the main server. Saves are fire-and-forget so the game loop never waits on storage;
/// stores take their snapshot synchronously (see <see cref="IAccountStore"/>).
/// </summary>
public sealed class PlayerPersistence
{
    private readonly IAccountStore _accounts;
    private readonly MainServerLink _mainServer;
    private readonly ILogger<PlayerPersistence> _logger;
    private int _pendingSaves;

    public PlayerPersistence(IAccountStore accounts, MainServerLink mainServer, ILogger<PlayerPersistence> logger)
    {
        _accounts = accounts;
        _mainServer = mainServer;
        _logger = logger;
    }

    public void SaveAccount(ClientSession session)
    {
        if (session.Account is not { } account || account.LoginName.Length == 0)
        {
            return;
        }

        Observe(() => _accounts.SaveAsync(account), account.LoginName);
        _mainServer.SendPlayerData(account);
    }

    public void SaveBanks(ClientSession session)
    {
        if (session.Account is not { } account || account.LoginName.Length == 0)
        {
            return;
        }

        Observe(() => _accounts.SaveBanksAsync(account.LoginName, session.Banks), account.LoginName);
        foreach (var tab in new[] { 1, 3, 2, 4 })
        {
            _mainServer.SendBankTab(account.LoginName, tab, session.Banks.Tabs[tab]);
        }
    }

    /// <summary>Waits for the saves already started (on shutdown, so the last saves aren't cut off).</summary>
    public async Task WhenIdleAsync(CancellationToken cancellationToken)
    {
        while (Volatile.Read(ref _pendingSaves) > 0)
        {
            await Task.Delay(10, cancellationToken);
        }
    }

    /// <summary>
    /// Starts a save without the game loop's synchronization context. The store still takes its snapshot right away on
    /// this thread, but its file writes continue on the thread pool, so a save started just before shutdown can finish
    /// after the loop has stopped (on the loop's context it would never resume).
    /// </summary>
    private void Observe(Func<Task> startSave, string login)
    {
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        try
        {
            Interlocked.Increment(ref _pendingSaves);
            _ = ObserveAsync(startSave, login);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    private async Task ObserveAsync(Func<Task> startSave, string login)
    {
        try
        {
            await startSave();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to save account {Login}", login);
        }
        finally
        {
            Interlocked.Decrement(ref _pendingSaves);
        }
    }
}

/// <summary>
/// Registered before the other hosted services so it stops after them: by then the listener has disconnected
/// everyone, and this waits (up to the host's shutdown timeout) for those players' saves to reach storage.
/// </summary>
internal sealed class PendingSavesDrain(PlayerPersistence persistence) : Microsoft.Extensions.Hosting.IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken) => persistence.WhenIdleAsync(cancellationToken);
}
