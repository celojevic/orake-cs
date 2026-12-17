using Orake.PlayerIO.Host;

namespace Orake.Tests;

/// <summary>Connections that sit in the Player.IO room without becoming players are dropped.</summary>
public sealed class IdleWatchTests
{
    private const long Start = 1000; // the room's clock when the connection is first seen

    [Fact]
    public void AConnectionThatNeverJoinsIsDropped()
    {
        var watch = new IdleWatch();
        Assert.Null(watch.Overdue(Start, joined: false, loggedIn: false));
        Assert.Null(watch.Overdue(Start + IdleWatch.JoinWithinMs - 1, joined: false, loggedIn: false));
        Assert.NotNull(watch.Overdue(Start + IdleWatch.JoinWithinMs, joined: false, loggedIn: false));

        // Said once: the room disconnects it then, and it is gone a moment later.
        Assert.Null(watch.Overdue(Start + IdleWatch.JoinWithinMs + 1000, joined: false, loggedIn: false));
    }

    [Fact]
    public void AConnectionThatJoinedButNeverLogsInIsDropped()
    {
        var watch = new IdleWatch();
        Assert.Null(watch.Overdue(Start, joined: false, loggedIn: false));

        // Joined: the short limit no longer applies, the long one does.
        Assert.Null(watch.Overdue(Start + IdleWatch.JoinWithinMs, joined: true, loggedIn: false));
        Assert.Null(watch.Overdue(Start + IdleWatch.LoginWithinMs - 1, joined: true, loggedIn: false));
        Assert.NotNull(watch.Overdue(Start + IdleWatch.LoginWithinMs, joined: true, loggedIn: false));
    }

    [Fact]
    public void APlayerWhoIsLoggedInStays()
    {
        var watch = new IdleWatch();
        Assert.Null(watch.Overdue(Start, joined: true, loggedIn: false));
        Assert.Null(watch.Overdue(Start + 60000, joined: true, loggedIn: true));
        Assert.Null(watch.Overdue(Start + (100 * IdleWatch.LoginWithinMs), joined: true, loggedIn: true));
    }

    [Fact]
    public void APlayerBackAtTheLoginHasTheFullTimeAgain()
    {
        var watch = new IdleWatch();
        Assert.Null(watch.Overdue(Start, joined: true, loggedIn: false));
        var loggedInUntil = Start + (10 * IdleWatch.LoginWithinMs);
        Assert.Null(watch.Overdue(loggedInUntil, joined: true, loggedIn: true));

        Assert.Null(watch.Overdue(loggedInUntil + IdleWatch.LoginWithinMs - 1, joined: true, loggedIn: false));
        Assert.NotNull(watch.Overdue(loggedInUntil + IdleWatch.LoginWithinMs, joined: true, loggedIn: false));
    }

    [Fact]
    public void AnOperatorToolStaysOnlyOnceItGaveTheKey()
    {
        // It never joins the game. Without the key it is a connection like any other.
        var withoutKey = new IdleWatch();
        Assert.Null(withoutKey.Overdue(Start, joined: false, loggedIn: false));
        Assert.NotNull(withoutKey.Overdue(Start + IdleWatch.JoinWithinMs, joined: false, loggedIn: false));

        var withKey = new IdleWatch();
        Assert.Null(withKey.Overdue(Start, joined: false, loggedIn: false));
        withKey.OperatorKeyAccepted();
        Assert.Null(withKey.Overdue(Start + (100 * IdleWatch.LoginWithinMs), joined: false, loggedIn: false));
    }

    [Fact]
    public void TheLimitsLeaveAPersonAtTheMenuAlone()
    {
        // The clients connect at the Login/Register click and join at once; what is left is typing.
        Assert.True(IdleWatch.JoinWithinMs >= 30000);
        Assert.True(IdleWatch.LoginWithinMs >= 5 * 60000);
    }
}
