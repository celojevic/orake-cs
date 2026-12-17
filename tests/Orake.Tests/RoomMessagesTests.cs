using Orake.PlayerIO.Host;

namespace Orake.Tests;

/// <summary>What the Player.IO room reads from the messages clients and operator tools send it.</summary>
public sealed class RoomMessagesTests
{
    [Fact]
    public void StreamDataIsTheMessagesByteArray()
    {
        var data = new byte[] { 1, 2, 3 };
        Assert.Same(data, RoomMessages.StreamData(data));
    }

    [Fact]
    public void OperatorRequestsAreReadWithTheirArguments()
    {
        var status = OpsRequest.Parse(["secret", "status"])!;
        Assert.Equal(("secret", "status"), (status.Key, status.Command));

        Assert.Equal(OpsRequest.DefaultLogLines, OpsRequest.Parse(["secret", "log"])!.Lines);
        Assert.Equal(50, OpsRequest.Parse(["secret", "log", 50])!.Lines);

        var data = new byte[] { 9 };
        var put = OpsRequest.Parse(["secret", "put", "accounts/bob.bin", data])!;
        Assert.Equal("accounts/bob.bin", put.Path);
        Assert.Same(data, put.Data);

        Assert.Equal("bob", OpsRequest.Parse(["secret", "register", "bob"])!.Name);

        var warp = OpsRequest.Parse(["secret", "warp", "Bob", 3, 10, 12])!;
        Assert.Equal(("Bob", 3, 10, 12), (warp.Name, warp.Map, warp.X, warp.Y));

        // A command the room doesn't know is answered by the room ("unknown command"), not refused here.
        Assert.Equal("dance", OpsRequest.Parse(["secret", "dance", 1])!.Command);
    }

    [Fact]
    public void AnOperatorMessageWithoutKeyAndCommandIsNoRequest()
    {
        Assert.Null(OpsRequest.Parse([]));
        Assert.Null(OpsRequest.Parse(["secret"]));
    }
}
