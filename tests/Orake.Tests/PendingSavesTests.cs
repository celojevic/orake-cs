using Microsoft.Extensions.Logging.Abstractions;
using Orake.GameServer.World;

namespace Orake.Tests;

/// <summary>Fire-and-forget saves finish after the game loop stops, and shutdown waits for them.</summary>
public sealed class PendingSavesTests
{
    [Fact]
    public async Task ASaveStartedOnTheLoopFinishesAfterTheLoopHasStopped()
    {
        var saves = new PendingSaves(NullLogger<PendingSaves>.Instance);
        var write = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var written = false;

        // Start the save the way game code does: on the loop's thread, with the loop's context current. This
        // context drops every callback, like a loop that has stopped.
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new StoppedLoopContext());
        try
        {
            saves.Start(async () =>
            {
                await write.Task; // the file write
                written = true; // runs only if the save doesn't resume on the loop's context
            }, "a test record");
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }

        var idle = saves.WhenIdleAsync(CancellationToken.None);
        await Task.Delay(50);
        Assert.False(idle.IsCompleted); // shutdown waits while the save is still writing
        Assert.Equal(1, saves.Count);

        write.SetResult();
        await idle.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(written);
        Assert.Equal(0, saves.Count);
    }

    [Fact]
    public async Task AFailedSaveIsLoggedAndStillCountsAsFinished()
    {
        var saves = new PendingSaves(NullLogger<PendingSaves>.Instance);
        saves.Start(() => Task.FromException(new IOException("disk full")), "a test record");
        saves.Start(async () =>
        {
            await Task.Yield();
            throw new IOException("disk full");
        }, "another test record");

        await saves.WhenIdleAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(0, saves.Count);
    }

    [Fact]
    public void TheStoreTakesItsSnapshotBeforeStartReturns()
    {
        var saves = new PendingSaves(NullLogger<PendingSaves>.Instance);
        var record = new List<int> { 1 };
        int[]? snapshot = null;

        saves.Start(() =>
        {
            snapshot = record.ToArray(); // stores copy the live object synchronously, before their first await
            return Task.Delay(10);
        }, "a test record");
        record.Add(2); // the game keeps changing the live object

        Assert.Equal([1], snapshot);
    }

    /// <summary>A game loop that has stopped: callbacks posted to it never run.</summary>
    private sealed class StoppedLoopContext : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state)
        {
        }

        public override void Send(SendOrPostCallback d, object? state)
        {
        }
    }
}
