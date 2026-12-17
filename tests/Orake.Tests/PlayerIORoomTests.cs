using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.GameServer.Networking;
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

    // What the game answers to a message should not wait for the next tick (up to 25 ms) when the player's
    // allowance for this tick isn't used up: it leaves when the room event ends (NextNow). A tick (Next) starts a new
    // allowance, so a player still gets no more than MaxMessageBytes per tick.

    [Fact]
    public void WhatIsQueuedLeavesAtTheEventsEndWhenTheTicksAllowanceIsNotUsedUp()
    {
        var output = new PacedOutput();
        Assert.Null(output.Next()); // a tick with nothing to send
        output.Add([1, 2, 3]);
        Assert.Equal(new byte[] { 1, 2, 3 }, output.NextNow());
        Assert.False(output.HasPending);
        Assert.Null(output.NextNow());
        Assert.Null(output.Next());
    }

    [Fact]
    public void TheTickAndTheEventsAfterItShareOneAllowance()
    {
        var output = new PacedOutput();
        output.Add(new byte[3000]);
        Assert.Equal(3000, output.Next()!.Length); // the tick

        // Two events later in the same tick: what is left of the allowance goes, the rest waits.
        output.Add(Counting(4000));
        Assert.Equal(4000, output.NextNow()!.Length);
        output.Add(Counting(4000));
        var rest = output.NextNow()!;
        Assert.Equal(PacedOutput.MaxMessageBytes - 7000, rest.Length);
        Assert.Null(output.NextNow());
        Assert.Equal(4000 - rest.Length, output.PendingBytes);

        // The next tick: a new allowance, and the packet that was cut goes on where it stopped.
        var tail = output.Next()!;
        Assert.Equal(Counting(4000), rest.Concat(tail));
        Assert.False(output.HasPending);
    }

    [Fact]
    public void NothingLeavesBetweenTicksOnceATickSentAFullMessage()
    {
        var output = new PacedOutput();
        output.Add(new byte[3 * PacedOutput.MaxMessageBytes]);
        Assert.Equal(PacedOutput.MaxMessageBytes, output.Next()!.Length);
        Assert.Null(output.NextNow());
        Assert.Null(output.NextNow());
        Assert.Equal(PacedOutput.MaxMessageBytes, output.Next()!.Length);
        Assert.Null(output.NextNow());
    }

    [Fact]
    public void EventsBetweenTwoTicksNeverSendMoreThanOneAllowance()
    {
        var output = new PacedOutput();
        output.Next();
        var sent = 0;
        for (var i = 0; i < 50; i++)
        {
            output.Add(new byte[1000]);
            sent += output.NextNow()?.Length ?? 0;
        }

        Assert.Equal(PacedOutput.MaxMessageBytes, sent);
    }

    private static byte[] Counting(int length) => Enumerable.Range(0, length).Select(i => (byte)i).ToArray();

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

    [Fact]
    public void PacketsWaitForTheSessionAndThenComeOutInOrder()
    {
        var inbox = new PlayerInbox { Joined = true };
        var stream = Frame(1, 10).Concat(Frame(2, 300)).ToArray();

        // Messages cut the stream anywhere.
        inbox.Append(stream[..7]);
        inbox.Append(stream[7..]);
        Assert.False(inbox.TryRead(out _));

        inbox.Session = Session();
        Assert.True(inbox.TryRead(out var first));
        Assert.Equal(Enumerable.Repeat((byte)1, 10), first);
        Assert.True(inbox.TryRead(out var second));
        Assert.Equal(Enumerable.Repeat((byte)2, 300), second);
        Assert.False(inbox.TryRead(out _));

        inbox.Append(Frame(3, 5));
        Assert.True(inbox.TryRead(out var third));
        Assert.Equal(Enumerable.Repeat((byte)3, 5), third);
    }

    [Fact]
    public void GameDataFromAConnectionThatNeverJoinedIsRefused()
    {
        // An operator tool's connection, or a client that skips "join": it gets no session, so its data would wait for ever.
        var inbox = new PlayerInbox();
        Assert.Throws<InvalidDataException>(() => inbox.Append(Frame(1, 10)));
    }

    [Fact]
    public void OnlyALittleMayWaitForTheSession()
    {
        // The world can take a while to load in a new room. A login sent meanwhile waits; a flood does not.
        var inbox = new PlayerInbox { Joined = true };
        inbox.Append(Frame(1, 200));
        Assert.Throws<InvalidDataException>(() =>
        {
            for (var i = 0; i < 1000; i++)
            {
                inbox.Append(Frame(2, 900));
            }
        });

        // With a session open, packets are taken as they come and nothing piles up.
        var open = new PlayerInbox { Joined = true, Session = Session() };
        for (var i = 0; i < 1000; i++)
        {
            open.Append(Frame(2, 900));
            Assert.True(open.TryRead(out _));
        }
    }

    [Fact]
    public void ThePacketSizeLimitIsThePlayersOwn()
    {
        // As on the socket server: 999 bytes, and the 8 MB of map saves only for staff of mapper level who are in
        // the game. The length comes first, so a packet over the limit is refused before any of it is kept.
        var announced = Frame(1, 5000)[..4];

        var player = new PlayerInbox { Joined = true, Session = Session() };
        player.Append(announced);
        Assert.Throws<InvalidDataException>(() => player.TryRead(out _));

        var playing = new PlayerInbox { Joined = true, Session = Session(AccessLevel.Player) };
        playing.Append(announced);
        Assert.Throws<InvalidDataException>(() => playing.TryRead(out _));

        var mapper = new PlayerInbox { Joined = true, Session = Session(AccessLevel.Mapper) };
        mapper.Append(Frame(1, 5000));
        Assert.True(mapper.TryRead(out var mapSave));
        Assert.Equal(5000, mapSave.Length);

        var ordinary = new PlayerInbox { Joined = true, Session = Session() };
        ordinary.Append(Frame(1, ClientListener.MaxClientPacketLength));
        Assert.True(ordinary.TryRead(out _));
    }

    private static byte[] Frame(byte fill, int length) => FrameDecoder.Frame(Enumerable.Repeat(fill, length).ToArray());

    /// <summary>A session as the room opens it: connected, not logged in. With an access level, in the game with it.</summary>
    private static ClientSession Session(AccessLevel? playingWithAccess = null)
    {
        var session = new ClientSession(new PacketConnection(1, new NoTransport(), () => ClientListener.MaxClientPacketLength));
        if (playingWithAccess is { } access)
        {
            session.Account = new Account { Login = "staff".PadRight(12), Access = (byte)access };
            session.CurrentCharacter = 1;
            session.InGame = true;
        }

        return session;
    }

    private sealed class NoTransport : IPacketTransport
    {
        public string RemoteAddress => "test";

        public string RemoteIp => "test";

        public ValueTask<int> ReceiveAsync(Memory<byte> buffer, CancellationToken cancellationToken) => new(0);

        public bool Send(byte[] framedPacket) => true;

        public void Dispose()
        {
        }
    }
}
