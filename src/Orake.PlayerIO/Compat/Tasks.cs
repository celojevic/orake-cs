// Single-threaded stand-ins for the framework's task types. In this assembly they take precedence over mscorlib's
// (CS0436), so the shared async/await code compiles against types the Player.IO code checker accepts.
//
// Everything runs on the room's thread: a task completes when its result is set (by a BigDB callback, a timer or
// directly), and its continuations run right then, inline.

using System.Runtime.CompilerServices;

namespace System.Threading.Tasks
{
    public enum TaskCreationOptions
    {
        None = 0,
        RunContinuationsAsynchronously = 64,
    }

    public class Task
    {
        private List<Action>? _continuations;
        private Exception? _exception;

        public Task()
        {
        }

        public bool IsCompleted { get; private set; }

        public bool IsCompletedSuccessfully => IsCompleted && _exception == null && !IsCanceled;

        public bool IsFaulted => _exception != null && !IsCanceled;

        public bool IsCanceled { get; private set; }

        public Exception? Exception => _exception;

        public static Task CompletedTask
        {
            get
            {
                var task = new Task();
                task.TrySetCompleted(null);
                return task;
            }
        }

        public static Task<T> FromResult<T>(T value)
        {
            var task = new Task<T>();
            task.TrySetResult(value);
            return task;
        }

        public static Task FromException(Exception exception)
        {
            var task = new Task();
            task.TrySetCompleted(exception);
            return task;
        }

        public static Task<T> FromException<T>(Exception exception)
        {
            var task = new Task<T>();
            task.TrySetCompleted(exception);
            return task;
        }

        /// <summary>Runs the work right away: there is no thread pool here.</summary>
        public static Task Run(Action action)
        {
            try
            {
                action();
                return CompletedTask;
            }
            catch (Exception ex)
            {
                return FromException(ex);
            }
        }

        public static Task Run(Func<Task> work)
        {
            try
            {
                return work();
            }
            catch (Exception ex)
            {
                return FromException(ex);
            }
        }

        public static Task<T> Run<T>(Func<T> work)
        {
            try
            {
                return FromResult(work());
            }
            catch (Exception ex)
            {
                return FromException<T>(ex);
            }
        }

        public static Task<T> Run<T>(Func<Task<T>> work)
        {
            try
            {
                return work();
            }
            catch (Exception ex)
            {
                return FromException<T>(ex);
            }
        }

        public static Task WhenAll(params Task[] tasks) => WhenAll((IEnumerable<Task>)tasks);

        public static Task WhenAll(IEnumerable<Task> tasks)
        {
            var all = new Task();
            var list = tasks.ToList();
            var remaining = list.Count;
            if (remaining == 0)
            {
                all.TrySetCompleted(null);
                return all;
            }

            Exception? first = null;
            foreach (var task in list)
            {
                var t = task;
                t.OnCompleted(() =>
                {
                    first ??= t._exception;
                    if (--remaining == 0)
                    {
                        all.TrySetCompleted(first);
                    }
                });
            }

            return all;
        }

        public static Task<T[]> WhenAll<T>(params Task<T>[] tasks)
        {
            var all = new Task<T[]>();
            WhenAll((IEnumerable<Task>)tasks).OnCompleted(() =>
            {
                var failed = tasks.FirstOrDefault(t => t._exception != null);
                if (failed != null)
                {
                    all.TrySetCompleted(failed._exception);
                }
                else
                {
                    all.TrySetResult(tasks.Select(t => t.Result).ToArray());
                }
            });
            return all;
        }

        public TaskAwaiter GetAwaiter() => new(this);

        public ConfiguredTaskAwaitable ConfigureAwait(bool continueOnCapturedContext) => new(this);

        /// <summary>Waits by spinning: only valid once the task has completed (nothing else can run meanwhile).</summary>
        public void Wait()
        {
            if (!IsCompleted)
            {
                throw new InvalidOperationException("A task on the room thread can't be waited for before it completes.");
            }

            ThrowIfFailed();
        }

        public Task ContinueWith(Action<Task> continuation)
        {
            var next = new Task();
            OnCompleted(() =>
            {
                try
                {
                    continuation(this);
                    next.TrySetCompleted(null);
                }
                catch (Exception ex)
                {
                    next.TrySetCompleted(ex);
                }
            });
            return next;
        }

        /// <summary>Key of <see cref="System.Exception.Data"/> where the stack traces of an awaited exception collect.</summary>
        public const string AsyncTraceKey = "AsyncTrace";

        internal bool TrySetCompleted(Exception? exception)
        {
            if (IsCompleted)
            {
                return false;
            }

            IsCanceled = exception is OperationCanceledException;
            _exception = exception;
            if (exception?.StackTrace is { } trace)
            {
                // Awaiting rethrows the exception, which resets its stack trace: keep each hop's for the log.
                exception.Data[AsyncTraceKey] = exception.Data[AsyncTraceKey] + trace + "\n--- awaited ---\n";
            }

            IsCompleted = true;
            var continuations = _continuations;
            _continuations = null;
            if (continuations != null)
            {
                foreach (var continuation in continuations)
                {
                    continuation();
                }
            }

            return true;
        }

        internal void OnCompleted(Action continuation)
        {
            if (IsCompleted)
            {
                continuation();
            }
            else
            {
                (_continuations ??= new List<Action>()).Add(continuation);
            }
        }

        internal void ThrowIfFailed()
        {
            if (_exception != null)
            {
                throw _exception;
            }
        }
    }

    public class Task<TResult> : Task
    {
        private TResult _result = default!;

        public TResult Result
        {
            get
            {
                if (!IsCompleted)
                {
                    throw new InvalidOperationException("The task has not completed.");
                }

                ThrowIfFailed();
                return _result;
            }
        }

        public new TaskAwaiter<TResult> GetAwaiter() => new(this);

        public new ConfiguredTaskAwaitable<TResult> ConfigureAwait(bool continueOnCapturedContext) => new(this);

        internal bool TrySetResult(TResult result)
        {
            if (IsCompleted)
            {
                return false;
            }

            _result = result;
            return TrySetCompleted(null);
        }
    }

    public class TaskCompletionSource
    {
        public TaskCompletionSource()
        {
        }

        public TaskCompletionSource(TaskCreationOptions options)
        {
        }

        public Task Task { get; } = new();

        public void SetResult() => TrySetResult();

        public bool TrySetResult() => Task.TrySetCompleted(null);

        public void SetException(Exception exception) => Task.TrySetCompleted(exception);

        public bool TrySetException(Exception exception) => Task.TrySetCompleted(exception);

        public bool TrySetCanceled() => Task.TrySetCompleted(new OperationCanceledException());
    }

    public class TaskCompletionSource<TResult>
    {
        public TaskCompletionSource()
        {
        }

        public TaskCompletionSource(TaskCreationOptions options)
        {
        }

        public Task<TResult> Task { get; } = new();

        public void SetResult(TResult result) => Task.TrySetResult(result);

        public bool TrySetResult(TResult result) => Task.TrySetResult(result);

        public void SetException(Exception exception) => Task.TrySetCompleted(exception);

        public bool TrySetException(Exception exception) => Task.TrySetCompleted(exception);

        public bool TrySetCanceled() => Task.TrySetCompleted(new OperationCanceledException());
    }

    [AsyncMethodBuilder(typeof(AsyncValueTaskMethodBuilder))]
    public readonly struct ValueTask
    {
        private readonly Task? _task;

        public ValueTask(Task task)
        {
            _task = task;
        }

        public static ValueTask CompletedTask => default;

        public Task AsTask() => _task ?? Task.CompletedTask;

        public TaskAwaiter GetAwaiter() => AsTask().GetAwaiter();
    }

    [AsyncMethodBuilder(typeof(AsyncValueTaskMethodBuilder<>))]
    public readonly struct ValueTask<TResult>
    {
        private readonly Task<TResult>? _task;
        private readonly TResult _result;

        public ValueTask(TResult result)
        {
            _task = null;
            _result = result;
        }

        public ValueTask(Task<TResult> task)
        {
            _task = task;
            _result = default!;
        }

        public Task<TResult> AsTask() => _task ?? Task.FromResult(_result);

        public TaskAwaiter<TResult> GetAwaiter() => AsTask().GetAwaiter();
    }
}

namespace System.Runtime.CompilerServices
{
    using System.Threading.Tasks;

    public interface IAsyncStateMachine
    {
        void MoveNext();

        void SetStateMachine(IAsyncStateMachine stateMachine);
    }

    public interface INotifyCompletion
    {
        void OnCompleted(Action continuation);
    }

    public interface ICriticalNotifyCompletion : INotifyCompletion
    {
        void UnsafeOnCompleted(Action continuation);
    }

    // No [AttributeUsage]: the code checker rejects attribute types that carry it.
    public sealed class AsyncStateMachineAttribute : Attribute
    {
        public AsyncStateMachineAttribute(Type stateMachineType)
        {
            StateMachineType = stateMachineType;
        }

        public Type StateMachineType { get; }
    }

    public sealed class AsyncMethodBuilderAttribute : Attribute
    {
        public AsyncMethodBuilderAttribute(Type builderType)
        {
            BuilderType = builderType;
        }

        public Type BuilderType { get; }
    }

    public struct AsyncTaskMethodBuilder
    {
        private Task? _task;

        public static AsyncTaskMethodBuilder Create() => new() { _task = new Task() };

        public Task Task => _task ??= new Task();

        public void Start<TStateMachine>(ref TStateMachine stateMachine) where TStateMachine : IAsyncStateMachine =>
            stateMachine.MoveNext();

        public void SetStateMachine(IAsyncStateMachine stateMachine)
        {
        }

        public void SetResult() => Task.TrySetCompleted(null);

        public void SetException(Exception exception) => Task.TrySetCompleted(exception);

        public void AwaitOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine)
            where TAwaiter : INotifyCompletion
            where TStateMachine : IAsyncStateMachine
        {
            _ = Task;
            IAsyncStateMachine boxed = stateMachine;
            awaiter.OnCompleted(boxed.MoveNext);
        }

        public void AwaitUnsafeOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine)
            where TAwaiter : ICriticalNotifyCompletion
            where TStateMachine : IAsyncStateMachine
        {
            _ = Task;
            IAsyncStateMachine boxed = stateMachine;
            awaiter.OnCompleted(boxed.MoveNext);
        }
    }

    public struct AsyncTaskMethodBuilder<TResult>
    {
        private Task<TResult>? _task;

        public static AsyncTaskMethodBuilder<TResult> Create() => new() { _task = new Task<TResult>() };

        public Task<TResult> Task => _task ??= new Task<TResult>();

        public void Start<TStateMachine>(ref TStateMachine stateMachine) where TStateMachine : IAsyncStateMachine =>
            stateMachine.MoveNext();

        public void SetStateMachine(IAsyncStateMachine stateMachine)
        {
        }

        public void SetResult(TResult result) => Task.TrySetResult(result);

        public void SetException(Exception exception) => Task.TrySetCompleted(exception);

        public void AwaitOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine)
            where TAwaiter : INotifyCompletion
            where TStateMachine : IAsyncStateMachine
        {
            _ = Task;
            IAsyncStateMachine boxed = stateMachine;
            awaiter.OnCompleted(boxed.MoveNext);
        }

        public void AwaitUnsafeOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine)
            where TAwaiter : ICriticalNotifyCompletion
            where TStateMachine : IAsyncStateMachine
        {
            _ = Task;
            IAsyncStateMachine boxed = stateMachine;
            awaiter.OnCompleted(boxed.MoveNext);
        }
    }

    /// <summary><c>async void</c>: a failure has nowhere to go, so it is rethrown to whoever completed the awaited task.</summary>
    public struct AsyncVoidMethodBuilder
    {
        public static AsyncVoidMethodBuilder Create() => default;

        public void Start<TStateMachine>(ref TStateMachine stateMachine) where TStateMachine : IAsyncStateMachine =>
            stateMachine.MoveNext();

        public void SetStateMachine(IAsyncStateMachine stateMachine)
        {
        }

        public void SetResult()
        {
        }

        public void SetException(Exception exception) => throw exception;

        public void AwaitOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine)
            where TAwaiter : INotifyCompletion
            where TStateMachine : IAsyncStateMachine
        {
            IAsyncStateMachine boxed = stateMachine;
            awaiter.OnCompleted(boxed.MoveNext);
        }

        public void AwaitUnsafeOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine)
            where TAwaiter : ICriticalNotifyCompletion
            where TStateMachine : IAsyncStateMachine
        {
            IAsyncStateMachine boxed = stateMachine;
            awaiter.OnCompleted(boxed.MoveNext);
        }
    }

    public struct AsyncValueTaskMethodBuilder
    {
        private AsyncTaskMethodBuilder _inner;

        public static AsyncValueTaskMethodBuilder Create() => new() { _inner = AsyncTaskMethodBuilder.Create() };

        public ValueTask Task => new(_inner.Task);

        public void Start<TStateMachine>(ref TStateMachine stateMachine) where TStateMachine : IAsyncStateMachine =>
            stateMachine.MoveNext();

        public void SetStateMachine(IAsyncStateMachine stateMachine)
        {
        }

        public void SetResult() => _inner.SetResult();

        public void SetException(Exception exception) => _inner.SetException(exception);

        public void AwaitOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine)
            where TAwaiter : INotifyCompletion
            where TStateMachine : IAsyncStateMachine => _inner.AwaitOnCompleted(ref awaiter, ref stateMachine);

        public void AwaitUnsafeOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine)
            where TAwaiter : ICriticalNotifyCompletion
            where TStateMachine : IAsyncStateMachine => _inner.AwaitUnsafeOnCompleted(ref awaiter, ref stateMachine);
    }

    public struct AsyncValueTaskMethodBuilder<TResult>
    {
        private AsyncTaskMethodBuilder<TResult> _inner;

        public static AsyncValueTaskMethodBuilder<TResult> Create() => new() { _inner = AsyncTaskMethodBuilder<TResult>.Create() };

        public ValueTask<TResult> Task => new(_inner.Task);

        public void Start<TStateMachine>(ref TStateMachine stateMachine) where TStateMachine : IAsyncStateMachine =>
            stateMachine.MoveNext();

        public void SetStateMachine(IAsyncStateMachine stateMachine)
        {
        }

        public void SetResult(TResult result) => _inner.SetResult(result);

        public void SetException(Exception exception) => _inner.SetException(exception);

        public void AwaitOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine)
            where TAwaiter : INotifyCompletion
            where TStateMachine : IAsyncStateMachine => _inner.AwaitOnCompleted(ref awaiter, ref stateMachine);

        public void AwaitUnsafeOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine)
            where TAwaiter : ICriticalNotifyCompletion
            where TStateMachine : IAsyncStateMachine => _inner.AwaitUnsafeOnCompleted(ref awaiter, ref stateMachine);
    }

    public readonly struct TaskAwaiter : ICriticalNotifyCompletion
    {
        private readonly Task _task;

        public TaskAwaiter(Task task)
        {
            _task = task;
        }

        public bool IsCompleted => _task.IsCompleted;

        public void GetResult() => _task.ThrowIfFailed();

        public void OnCompleted(Action continuation) => _task.OnCompleted(continuation);

        public void UnsafeOnCompleted(Action continuation) => _task.OnCompleted(continuation);
    }

    public readonly struct TaskAwaiter<TResult> : ICriticalNotifyCompletion
    {
        private readonly Task<TResult> _task;

        public TaskAwaiter(Task<TResult> task)
        {
            _task = task;
        }

        public bool IsCompleted => _task.IsCompleted;

        public TResult GetResult() => _task.Result;

        public void OnCompleted(Action continuation) => _task.OnCompleted(continuation);

        public void UnsafeOnCompleted(Action continuation) => _task.OnCompleted(continuation);
    }

    public readonly struct ConfiguredTaskAwaitable
    {
        private readonly Task _task;

        public ConfiguredTaskAwaitable(Task task)
        {
            _task = task;
        }

        public TaskAwaiter GetAwaiter() => new(_task);
    }

    public readonly struct ConfiguredTaskAwaitable<TResult>
    {
        private readonly Task<TResult> _task;

        public ConfiguredTaskAwaitable(Task<TResult> task)
        {
            _task = task;
        }

        public TaskAwaiter<TResult> GetAwaiter() => new(_task);
    }
}
