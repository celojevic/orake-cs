using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace Orake.GameServer;

/// <summary>
/// The game loop inside a Player.IO room. The room calls <see cref="RunTick"/> from its timer and
/// <see cref="Drain"/> after every event, all on the room's thread; work posted from game code is queued and run
/// in order by the next drain, like the socket server's loop runs posted work after the current item.
/// </summary>
public sealed class GameLoop
{
    private readonly Queue<Func<Task>> _work = new();
    private readonly ILogger _logger;
    private readonly TaskCompletionSource<bool> _started = new();
    private readonly CancellationTokenSource _stopping = new();
    private IGameTicker[] _tickers = new IGameTicker[0];

    public GameLoop(ILogger<GameLoop> logger)
    {
        _logger = logger;
    }

    /// <summary>How often <see cref="IGameTicker.Tick"/> runs.</summary>
    public static TimeSpan TickInterval => TimeSpan.FromMilliseconds(25);

    /// <summary>Milliseconds on a steady clock (replaces VB6 <c>GetTick</c>; never wraps).</summary>
    public static long Now => Stopwatch.GetTimestamp() / (Stopwatch.Frequency / 1000);

    public CancellationToken StoppingToken => _stopping.Token;

    public Task Started => _started.Task;

    /// <summary>Everything in a room runs on its thread.</summary>
    public bool IsOnLoopThread => true;

    public void Start(IEnumerable<IGameTicker> tickers)
    {
        _tickers = tickers.ToArray();
        _started.TrySetResult(true);
    }

    public void Stop() => _stopping.Cancel();

    public void Post(Action action) => Post(() =>
    {
        action();
        return Task.CompletedTask;
    });

    public void Post(Func<Task> work) => _work.Enqueue(work);

    /// <summary>Runs a function on the loop and returns its result. The room is the loop, so it runs now.</summary>
    public Task<T> InvokeAsync<T>(Func<T> function)
    {
        try
        {
            return Task.FromResult(function());
        }
        catch (Exception ex)
        {
            return Task.FromException<T>(ex);
        }
    }

    /// <summary>Runs queued work, including work queued by that work.</summary>
    public void Drain()
    {
        while (_work.Count > 0)
        {
            var work = _work.Dequeue();
            Run(work);
        }
    }

    /// <summary>Runs one piece of work and logs a failure, now or when it completes later.</summary>
    public void Run(Func<Task> work)
    {
        try
        {
            var task = work();
            if (task.IsCompleted)
            {
                LogIfFailed(task);
            }
            else
            {
                task.ContinueWith(LogIfFailed);
            }
        }
        catch (Exception ex)
        {
            LogFailure(ex);
        }
    }

    public void RunTick()
    {
        var now = Now;
        foreach (var ticker in _tickers)
        {
            try
            {
                ticker.Tick(now);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unhandled error in {Ticker}", Orake.Common.Text.TypeNames.Short(ticker.GetType()));
            }
        }

        Drain();
    }

    private void LogIfFailed(Task task)
    {
        if (task.Exception is { } ex && !task.IsCanceled)
        {
            LogFailure(ex);
        }
    }

    private void LogFailure(Exception ex) => _logger.LogError(ex, "Unhandled error in game loop work item");
}

/// <summary>Periodic game logic (the VB6 <c>ServerLoop</c> timers). Runs on the game loop.</summary>
public interface IGameTicker
{
    void Tick(long now);
}
