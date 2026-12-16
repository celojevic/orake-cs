// Stand-ins for System.Threading types the Player.IO code checker rejects. A room runs one event at a time, so
// these only have to keep the same meaning for code on that one thread.

namespace System.Threading
{
    using System.Threading.Tasks;

    public readonly struct CancellationToken
    {
        private readonly CancellationTokenSource? _source;

        public CancellationToken(bool canceled)
        {
            _source = canceled ? CancellationTokenSource.Canceled() : null;
        }

        internal CancellationToken(CancellationTokenSource source)
        {
            _source = source;
        }

        public static CancellationToken None => default;

        public bool IsCancellationRequested => _source?.IsCancellationRequested == true;

        public bool CanBeCanceled => _source != null;

        public void ThrowIfCancellationRequested()
        {
            if (IsCancellationRequested)
            {
                throw new OperationCanceledException();
            }
        }
    }

    public sealed class CancellationTokenSource : IDisposable
    {
        public bool IsCancellationRequested { get; private set; }

        public CancellationToken Token => new(this);

        public void Cancel() => IsCancellationRequested = true;

        public void Dispose()
        {
        }

        internal static CancellationTokenSource Canceled() => new() { IsCancellationRequested = true };
    }

    /// <summary>An async lock: waiters are let in one at a time, in order, as the holder releases.</summary>
    public sealed class SemaphoreSlim : IDisposable
    {
        private readonly Queue<TaskCompletionSource<bool>> _waiters = new();
        private int _count;

        public SemaphoreSlim(int initialCount, int maxCount)
        {
            _count = initialCount;
        }

        public int CurrentCount => _count;

        public Task WaitAsync(CancellationToken cancellationToken = default)
        {
            if (_count > 0)
            {
                _count--;
                return Task.CompletedTask;
            }

            var waiter = new TaskCompletionSource<bool>();
            _waiters.Enqueue(waiter);
            return waiter.Task;
        }

        public bool Wait(int millisecondsTimeout)
        {
            if (_count > 0)
            {
                _count--;
                return true;
            }

            return false;
        }

        public void Wait()
        {
            if (!Wait(0))
            {
                throw new InvalidOperationException("The room thread can't block on a lock that is held.");
            }
        }

        public int Release()
        {
            var previous = _count;
            if (_waiters.Count > 0)
            {
                _waiters.Dequeue().SetResult(true);
            }
            else
            {
                _count++;
            }

            return previous;
        }

        public void Dispose()
        {
        }
    }

    public static class Volatile
    {
        public static int Read(ref int location) => location;

        public static long Read(ref long location) => location;

        public static bool Read(ref bool location) => location;

        public static T Read<T>(ref T location) where T : class? => location;

        public static void Write(ref int location, int value) => location = value;

        public static void Write(ref long location, long value) => location = value;

        public static void Write(ref bool location, bool value) => location = value;

        public static void Write<T>(ref T location, T value) where T : class? => location = value;
    }
}
