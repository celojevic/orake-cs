using Microsoft.Extensions.Logging;

namespace Orake.GameServer.World;

/// <summary>
/// Runs fire-and-forget saves (players, guilds, the market, content, reports, ...) without the caller waiting.
/// In a room the save starts right away and continues when BigDB answers; a failure is logged.
/// </summary>
public sealed class PendingSaves
{
    private readonly ILogger<PendingSaves> _logger;

    public PendingSaves(ILogger<PendingSaves> logger)
    {
        _logger = logger;
    }

    /// <summary>Saves started and not finished yet.</summary>
    public int Count { get; private set; }

    /// <summary>Starts a save; a failure is logged as "Failed to save {what}".</summary>
    public void Start(Func<Task> save, string what)
    {
        Count++;
        Task task;
        try
        {
            task = save();
        }
        catch (Exception ex)
        {
            task = Task.FromException(ex);
        }

        task.ContinueWith(done =>
        {
            Count--;
            if (done.Exception is { } ex)
            {
                _logger.LogError(ex, "Failed to save {What}", what);
            }

            NotifyIfIdle();
        });
    }

    /// <summary>Completes once every save started so far has finished.</summary>
    public Task WhenIdleAsync(CancellationToken cancellationToken)
    {
        var idle = new TaskCompletionSource<bool>();
        if (Count == 0)
        {
            idle.SetResult(true);
        }
        else
        {
            _idleWaiters.Add(idle);
        }

        return idle.Task;
    }

    private readonly List<TaskCompletionSource<bool>> _idleWaiters = new();

    /// <summary>Called by the room after work runs, to wake <see cref="WhenIdleAsync"/> callers.</summary>
    public void NotifyIfIdle()
    {
        if (Count != 0 || _idleWaiters.Count == 0)
        {
            return;
        }

        var waiters = _idleWaiters.ToList();
        _idleWaiters.Clear();
        foreach (var waiter in waiters)
        {
            waiter.TrySetResult(true);
        }
    }
}
