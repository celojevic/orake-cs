using System.Diagnostics;

namespace Orake.PlayerIO.Host;

/// <summary>
/// Keeps each room event short. Player.IO aborts an event (a message, a timer, a join) that runs too long, so long
/// work such as loading the content awaits <see cref="YieldAsync"/> once the event has used its budget and carries
/// on in the next timer event.
/// </summary>
public sealed class RoomScheduler
{
    /// <summary>Player.IO aborted events of about half a second; stay well under it.</summary>
    private const long BudgetMs = 120;

    private readonly Stopwatch _event = Stopwatch.StartNew();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly List<Delayed> _delayed = new();
    private Queue<TaskCompletionSource<bool>> _waiting = new();
    private bool _closed;

    public bool ShouldYield => _event.ElapsedMilliseconds >= BudgetMs;

    /// <summary>Completes in a later event.</summary>
    public Task YieldAsync()
    {
        var resume = new TaskCompletionSource<bool>();
        _waiting.Enqueue(resume);
        return resume.Task;
    }

    /// <summary>
    /// Completes in the first event at least this long from now. The room has no other way to wait: its timer events
    /// (every 25 ms) are what resume the work. Once the room is closing it completes at once.
    /// </summary>
    public Task DelayAsync(int milliseconds)
    {
        if (_closed)
        {
            return Task.CompletedTask;
        }

        var resume = new TaskCompletionSource<bool>();
        _delayed.Add(new Delayed(_clock.ElapsedMilliseconds + milliseconds, resume));
        return resume.Task;
    }

    /// <summary>
    /// The room is closing. Nothing says its timer runs from here on, so delays end now and later ones don't wait:
    /// what was pausing before another try (a save BigDB refused) tries at once.
    /// </summary>
    public void Close()
    {
        _closed = true;
        var delayed = _delayed.ToArray();
        _delayed.Clear();
        foreach (var delay in delayed)
        {
            delay.Resume.TrySetResult(true);
        }
    }

    /// <summary>Called as each room event starts.</summary>
    public void BeginEvent() => _event.Restart();

    /// <summary>Continues work that yielded before this event, until the budget is used again.</summary>
    public void ResumeWaiting()
    {
        // Delays that are over join the queue in the order they were asked for.
        var now = _clock.ElapsedMilliseconds;
        for (var i = 0; i < _delayed.Count;)
        {
            if (_delayed[i].DueMs <= now)
            {
                _waiting.Enqueue(_delayed[i].Resume);
                _delayed.RemoveAt(i);
            }
            else
            {
                i++;
            }
        }

        var waiting = _waiting;
        _waiting = new Queue<TaskCompletionSource<bool>>();
        while (waiting.Count > 0)
        {
            if (ShouldYield)
            {
                // Out of time: what is left waits for the next event, ahead of anything queued since.
                while (_waiting.Count > 0)
                {
                    waiting.Enqueue(_waiting.Dequeue());
                }

                _waiting = waiting;
                return;
            }

            waiting.Dequeue().TrySetResult(true);
        }
    }

    private sealed class Delayed
    {
        public Delayed(long dueMs, TaskCompletionSource<bool> resume)
        {
            DueMs = dueMs;
            Resume = resume;
        }

        public long DueMs { get; }

        public TaskCompletionSource<bool> Resume { get; }
    }
}
