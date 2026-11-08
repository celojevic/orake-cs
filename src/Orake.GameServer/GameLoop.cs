using Microsoft.Extensions.DependencyInjection;
using System.Threading.Channels;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Orake.GameServer;

/// <summary>
/// The game server's single-threaded event loop. All game state is touched only from here: network threads,
/// the main-server link and the admin console post work into it, matching the VB6 server's single-threaded model.
/// <para>
/// Work may <c>await</c> I/O (e.g. loading an account from PlayFab) without stalling the server: the loop
/// installs its own <see cref="SynchronizationContext"/>, so the code after an <c>await</c> is queued back onto
/// the loop and other work runs meanwhile. Because other work can run during an await, handlers must re-check
/// state they depend on (e.g. that the client is still connected) after awaiting.
/// </para>
/// </summary>
public sealed class GameLoop : BackgroundService
{
    private readonly Channel<Func<Task>> _work = Channel.CreateUnbounded<Func<Task>>(new UnboundedChannelOptions { SingleReader = true });
    private readonly ILogger<GameLoop> _logger;
    private readonly IServiceProvider _services;
    private IGameTicker[] _tickers = [];
    private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly LoopSynchronizationContext _context;
    private int _loopThreadId;

    /// <summary>
    /// Tickers are resolved when the loop starts rather than injected, because most game services depend on the
    /// loop (directly or through the network services) and many tickers depend on those services.
    /// </summary>
    public GameLoop(IServiceProvider services, ILogger<GameLoop> logger)
    {
        _services = services;
        _logger = logger;
        _context = new LoopSynchronizationContext(this);
    }

    /// <summary>How often <see cref="IGameTicker.Tick"/> runs.</summary>
    public static readonly TimeSpan TickInterval = TimeSpan.FromMilliseconds(25);

    /// <summary>Milliseconds since startup (replaces VB6 <c>GetTick</c>; never wraps).</summary>
    public static long Now => Environment.TickCount64;

    /// <summary>Stops the loop when cancelled; set once the loop is running.</summary>
    public CancellationToken StoppingToken { get; private set; }

    public Task Started => _started.Task;

    public bool IsOnLoopThread => Environment.CurrentManagedThreadId == Volatile.Read(ref _loopThreadId);

    public void Post(Action action) => Post(() =>
    {
        action();
        return Task.CompletedTask;
    });

    public void Post(Func<Task> work)
    {
        if (!_work.Writer.TryWrite(work))
        {
            _logger.LogDebug("Dropped work posted after shutdown");
        }
    }

    /// <summary>Runs a function on the loop and returns its result to the caller.</summary>
    public Task<T> InvokeAsync<T>(Func<T> function)
    {
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(() =>
        {
            try
            {
                completion.SetResult(function());
            }
            catch (Exception ex)
            {
                completion.SetException(ex);
            }
        });
        return completion.Task;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        StoppingToken = stoppingToken;
        _tickers = _services.GetServices<IGameTicker>().ToArray();
        _started.TrySetResult();
        var nextTick = Now;

        while (!stoppingToken.IsCancellationRequested)
        {
            var wait = nextTick - Now;
            if (wait <= 0)
            {
                RunOnLoop(RunTickers);
                nextTick = Now + (long)TickInterval.TotalMilliseconds;
                continue;
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
            timeout.CancelAfter(TimeSpan.FromMilliseconds(wait));
            try
            {
                if (!await _work.Reader.WaitToReadAsync(timeout.Token).ConfigureAwait(false))
                {
                    return;
                }
            }
            catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
            {
                continue;
            }
            catch (OperationCanceledException)
            {
                break;
            }

            while (_work.Reader.TryRead(out var work))
            {
                RunOnLoop(() =>
                {
                    var task = work();
                    if (!task.IsCompleted)
                    {
                        _ = ObserveAsync(task);
                    }
                    else if (task.IsFaulted)
                    {
                        LogFailure(task.Exception!.GetBaseException());
                    }
                });
            }
        }

        _work.Writer.TryComplete();
    }

    /// <summary>Runs synchronously with the loop's context installed, so awaits inside resume on the loop.</summary>
    private void RunOnLoop(Action action)
    {
        var previous = SynchronizationContext.Current;
        Volatile.Write(ref _loopThreadId, Environment.CurrentManagedThreadId);
        SynchronizationContext.SetSynchronizationContext(_context);
        try
        {
            action();
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !StoppingToken.IsCancellationRequested)
        {
            LogFailure(ex);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
            Volatile.Write(ref _loopThreadId, 0);
        }
    }

    private async Task ObserveAsync(Task task)
    {
        try
        {
            await task;
        }
        catch (OperationCanceledException) when (StoppingToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            LogFailure(ex);
        }
    }

    private void LogFailure(Exception ex) => _logger.LogError(ex, "Unhandled error in game loop work item");

    private void RunTickers()
    {
        foreach (var ticker in _tickers)
        {
            try
            {
                ticker.Tick(Now);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unhandled error in {Ticker}", ticker.GetType().Name);
            }
        }
    }

    /// <summary>Queues await continuations back onto the loop.</summary>
    private sealed class LoopSynchronizationContext(GameLoop loop) : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) => loop.Post(() => d(state));

        public override void Send(SendOrPostCallback d, object? state)
        {
            if (loop.IsOnLoopThread)
            {
                d(state);
                return;
            }

            loop.InvokeAsync(() =>
            {
                d(state);
                return true;
            }).GetAwaiter().GetResult();
        }

        public override SynchronizationContext CreateCopy() => this;
    }
}

/// <summary>Periodic game logic (the VB6 <c>ServerLoop</c> timers). Runs on the game loop.</summary>
public interface IGameTicker
{
    void Tick(long now);
}
