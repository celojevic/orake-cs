using Orake.PlayerIO.Host;

namespace Orake.Tests;

/// <summary>The parts of the Player.IO room that don't need Player.IO to run.</summary>
public sealed class PlayerIORoomTests
{
    [Fact]
    public void SmallPacketsGoOutTogetherInOrder()
    {
        var output = new PacedOutput();
        Assert.Null(output.Next());

        output.Add([1, 2, 3]);
        output.Add([4, 5]);
        Assert.Equal(5, output.PendingBytes);

        Assert.Equal(new byte[] { 1, 2, 3, 4, 5 }, output.Next());
        Assert.False(output.HasPending);
        Assert.Equal(0, output.PendingBytes);
        Assert.Null(output.Next());

        output.Add([9]);
        Assert.Equal(new byte[] { 9 }, output.Next());
        Assert.False(output.HasPending);
        Assert.Equal(0, output.PendingBytes);
    }

    [Fact]
    public void ALargePacketIsCutIntoOneMessagePerTick()
    {
        var output = new PacedOutput();
        var large = Enumerable.Range(0, 20_000).Select(i => (byte)i).ToArray();
        output.Add(large);
        output.Add([7, 7, 7]);

        var messages = new List<byte[]>();
        while (output.Next() is { } message)
        {
            messages.Add(message);
        }

        Assert.Equal([PacedOutput.MaxMessageBytes, PacedOutput.MaxMessageBytes, 20_003 - 2 * PacedOutput.MaxMessageBytes], messages.Select(m => m.Length));
        Assert.Equal(large.Concat(new byte[] { 7, 7, 7 }), messages.SelectMany(m => m));
        Assert.Equal(0, output.PendingBytes);
    }

    [Fact]
    public void AQueueThatOnlyGrowsIsCutOff()
    {
        // A client that keeps asking for more than can be sent (maps, say) must not fill the room's memory.
        var output = new PacedOutput();
        var packet = new byte[64 * 1024];
        for (var i = 0; i < 1000; i++)
        {
            output.Add(packet);
        }

        Assert.True(output.PendingBytes <= 4 * 1024 * 1024, $"{output.PendingBytes} bytes are queued.");

        // Once cut off, the queue is gone and stays closed: the player is being disconnected.
        Assert.False(output.Add([1]));
        Assert.Null(output.Next());
    }
}
