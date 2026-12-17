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
    public void StreamDataThatIsNoByteArrayIsRefused()
    {
        Assert.Null(RoomMessages.StreamData(null)); // a "p" without arguments
        Assert.Null(RoomMessages.StreamData("text"));
        Assert.Null(RoomMessages.StreamData(5));
    }

    public static TheoryData<object?[]> MalformedOperatorMessages => new()
    {
        new object?[] { 5, "status" },
        new object?[] { null, "status" },
        new object?[] { "secret", 5 },
        new object?[] { "secret", "log", "many" },
        new object?[] { "secret", "put" },
        new object?[] { "secret", "put", "accounts/bob.bin" },
        new object?[] { "secret", "put", "accounts/bob.bin", "text" },
        new object?[] { "secret", "put", 1, new byte[] { 9 } },
        new object?[] { "secret", "register" },
        new object?[] { "secret", "register", 7 },
        new object?[] { "secret", "delete-account" },
        new object?[] { "secret", "delete-account", 7 },
        new object?[] { "secret", "warp", "Bob", 3, 10 },
        new object?[] { "secret", "warp", "Bob", 3, 10, "12" },
        new object?[] { "secret", "warp", 1, 3, 10, 12 },
    };

    /// <summary>The room disconnects the sender of a message that is no request; reading it must not throw.</summary>
    [Theory]
    [MemberData(nameof(MalformedOperatorMessages))]
    public void AMalformedOperatorMessageIsNoRequest(object?[] args) => Assert.Null(OpsRequest.Parse(args));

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
        Assert.Equal("bob", OpsRequest.Parse(["secret", "delete-account", "bob"])!.Name);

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

    [Fact]
    public void AnOperatorRequestIsRunOnlyWithTheRoomsKey()
    {
        var door = new OpsDoor();
        door.KeyLoaded("secret");
        var held = new List<OpsRequest>();
        Assert.Equal(OpsDoor.Run, door.Admit(OpsRequest.Parse(["secret", "status"]), held));
        Assert.Equal(OpsDoor.Refuse, door.Admit(OpsRequest.Parse(["Secret", "status"]), held));
        Assert.Equal(OpsDoor.Refuse, door.Admit(OpsRequest.Parse(["", "status"]), held));
        Assert.Equal(OpsDoor.Refuse, door.Admit(null, held)); // malformed
        Assert.Empty(held);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void ARoomWithoutAKeyRunsNoOperatorRequests(string? noKey)
    {
        var door = new OpsDoor();
        door.KeyLoaded(noKey);
        Assert.Equal(OpsDoor.Refuse, door.Admit(OpsRequest.Parse(["", "status"]), []));
        Assert.Equal(OpsDoor.Refuse, door.Admit(OpsRequest.Parse(["secret", "status"]), []));
    }

    // The room reads its key from the database as it starts. A tool that connects to a new room asks before that.

    [Fact]
    public void AnOperatorRequestBeforeTheKeyIsKnownWaitsForIt()
    {
        var door = new OpsDoor();
        var held = new List<OpsRequest>();
        var early = OpsRequest.Parse(["secret", "status"]);
        var wrong = OpsRequest.Parse(["guess", "status"]);
        Assert.Equal(OpsDoor.Hold, door.Admit(early, held));
        Assert.Equal(OpsDoor.Hold, door.Admit(wrong, held)); // nobody can tell yet
        Assert.Equal([early, wrong], held);

        // Once the key is known the room asks again for each: the key decides as ever.
        door.KeyLoaded("secret");
        Assert.Equal(OpsDoor.Run, door.Admit(early, []));
        Assert.Equal(OpsDoor.Refuse, door.Admit(wrong, []));
    }

    [Fact]
    public void OnlyAFewOperatorRequestsWaitForTheKey()
    {
        var door = new OpsDoor();
        var held = new List<OpsRequest>();
        for (var i = 0; i < OpsDoor.MaxHeld; i++)
        {
            Assert.Equal(OpsDoor.Hold, door.Admit(OpsRequest.Parse(["secret", "status"]), held));
        }

        Assert.Equal(OpsDoor.Refuse, door.Admit(OpsRequest.Parse(["secret", "status"]), held));
        Assert.Equal(OpsDoor.MaxHeld, held.Count);
        Assert.InRange(OpsDoor.MaxHeld, 1, 8);
    }

    [Fact]
    public void AMalformedOperatorMessageBeforeTheKeyIsKnownIsRefusedAtOnce()
    {
        var held = new List<OpsRequest>();
        Assert.Equal(OpsDoor.Refuse, new OpsDoor().Admit(null, held));
        Assert.Empty(held);
    }
}
