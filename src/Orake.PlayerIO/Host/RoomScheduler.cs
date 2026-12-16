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
    private Queue<TaskCompletionSource<bool>> _waiting = new();

    public bool ShouldYield => _event.ElapsedMilliseconds >= BudgetMs;

    /// <summary>Completes in a later event.</summary>
    public Task YieldAsync()
    {
        var resume = new TaskCompletionSource<bool>();
        _waiting.Enqueue(resume);
        return resume.Task;
    }

    /// <summary>Called as each room event starts.</summary>
    public void BeginEvent() => _event.Restart();

    /// <summary>Continues work that yielded before this event, until the budget is used again.</summary>
    public void ResumeWaiting()
    {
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
}
