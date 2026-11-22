using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Orake.GameServer.World;

/// <summary>
/// Runs fire-and-forget saves (players, guilds, the market, content, reports, ...) so the game loop never waits on
/// storage, and lets shutdown wait for the ones still writing.
/// </summary>
/// <remarks>
/// A save is started without the game loop's synchronization context. The store still takes its snapshot right
/// away on the loop's thread, but its file writes continue on the thread pool, so a save started just before
/// shutdown can finish after the loop has stopped (on the loop's context it would never resume). Only use this for
/// work that doesn't need to come back to the loop afterwards.
/// </remarks>
public sealed class PendingSaves
{
    private readonly ILogger<PendingSaves> _logger;
    private int _pending;

    public PendingSaves(ILogger<PendingSaves> logger)
    {
        _logger = logger;
    }

    /// <summary>Saves started and not finished yet.</summary>
    public int Count => Volatile.Read(ref _pending);

    /// <summary>Starts a save; a failure is logged as "Failed to save {what}".</summary>
    public void Start(Func<Task> save, string what)
    {
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        try
        {
            Interlocked.Increment(ref _pending);
            _ = RunAsync(save, what);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    /// <summary>Waits until every save started so far has finished.</summary>
    public async Task WhenIdleAsync(CancellationToken cancellationToken)
    {
        while (Count > 0)
        {
            await Task.Delay(10, cancellationToken);
        }
    }

    private async Task RunAsync(Func<Task> save, string what)
    {
        try
        {
            await save();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to save {What}", what);
        }
        finally
        {
            Interlocked.Decrement(ref _pending);
        }
    }
}

/// <summary>
/// Registered before the other hosted services so it stops after them: by then the listener has disconnected
/// everyone and auto-save has run, and this waits (up to the host's shutdown timeout) for those saves to reach
/// storage.
/// </summary>
internal sealed class PendingSavesDrain(PendingSaves saves) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken) => saves.WhenIdleAsync(cancellationToken);
}
