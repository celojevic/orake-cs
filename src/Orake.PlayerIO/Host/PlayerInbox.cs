using Orake.Common.Networking;
using Orake.GameServer.Networking;

namespace Orake.PlayerIO.Host;

/// <summary>
/// What one player sends: the stream data of its messages goes in, and the packets come out for its game session.
/// Until the session is open (the room is still loading the world, or checking the address) the data waits here.
/// </summary>
public sealed class PlayerInbox
{
    /// <summary>
    /// The most that may wait for the session to open: room for a login sent early (and sent again), not for a flood
    /// while a new room loads the world.
    /// </summary>
    public const int MaxHeldBytes = 64 * 1024;

    private readonly FrameDecoder _decoder = new(() => FrameDecoder.DefaultMaxFrameLength);
    private int _held;

    /// <summary>The client said it listens (the "join" message), so it gets a game session.</summary>
    public bool Joined { get; set; }

    /// <summary>The player's game session, once it is open.</summary>
    public ClientSession? Session { get; set; }

    /// <summary>Takes the stream data of one message.</summary>
    /// <exception cref="InvalidDataException">The player may not send this (now): it should be dropped.</exception>
    public void Append(byte[] data)
    {
        if (!Joined)
        {
            // No session will ever take it, so it would pile up here.
            throw new InvalidDataException("Game data from a connection that has not joined the game.");
        }

        if (Session is null && (_held += data.Length) > MaxHeldBytes)
        {
            throw new InvalidDataException("Too much sent before the game session opened.");
        }

        _decoder.Append(data);
    }

    /// <summary>The next whole packet for the session; false when there is none yet, or no session to take it.</summary>
    /// <exception cref="InvalidDataException">The stream is not the game's: the player should be dropped.</exception>
    public bool TryRead(out byte[] payload)
    {
        if (Session is null)
        {
            payload = new byte[0];
            return false;
        }

        return _decoder.TryReadFrame(out payload);
    }
}
