namespace Orake.PlayerIO.Host;

/// <summary>
/// Tells when a connection has sat in the room too long without becoming a player. The room holds 45 connections;
/// without this, 45 that connect and do nothing keep everyone else out.
/// <para>
/// The game clients (desktop and browser) connect when Login or Register is clicked, not at the title screen, and say
/// "join" at once; so a connection that hasn't joined after <see cref="JoinWithinMs"/> is no client. One that joined
/// has <see cref="LoginWithinMs"/> to log in to an account, counted again from whenever it was last logged in: time
/// enough to register and then type the login, or to retype a wrong password. A client dropped at its menu connects
/// again with the next click.
/// </para>
/// </summary>
public sealed class IdleWatch
{
    public const long JoinWithinMs = 30000;

    public const long LoginWithinMs = 5 * 60000;

    private bool _started;
    private bool _operator;
    private bool _reported;
    private long _sinceMs;

    /// <summary>
    /// The connection gave the room's operator key: an operator tool, which stays as long as it likes. Saying it is
    /// one (the "ops" join data) is not enough.
    /// </summary>
    public void OperatorKeyAccepted() => _operator = true;

    /// <summary>Why the connection should be dropped now (said once), or null. Call it from time to time.</summary>
    /// <param name="nowMs">The room's clock.</param>
    /// <param name="joined">The connection said "join".</param>
    /// <param name="loggedIn">Its game session is logged in to an account.</param>
    public string? Overdue(long nowMs, bool joined, bool loggedIn)
    {
        if (!_started || loggedIn)
        {
            // The time runs from when the connection is first seen, and again from when it was last logged in.
            _started = true;
            _sinceMs = nowMs;
        }

        if (_operator || loggedIn || _reported)
        {
            return null;
        }

        var waited = nowMs - _sinceMs;
        var reason = joined
            ? (waited >= LoginWithinMs ? "it did not log in" : null)
            : (waited >= JoinWithinMs ? "it did not join the game" : null);
        _reported = reason is not null;
        return reason;
    }
}
