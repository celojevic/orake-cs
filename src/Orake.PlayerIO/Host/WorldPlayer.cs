using Orake.Common.Networking;
using Orake.GameServer.Networking;
using PlayerIO.GameLibrary;

namespace Orake.PlayerIO.Host;

/// <summary>A client in the world room. Its byte stream is the socket server's: length-prefixed packets.</summary>
public sealed class WorldPlayer : BasePlayer
{
    /// <summary>Message type of game traffic: one byte array of stream data, either way.</summary>
    public const string StreamMessage = "p";

    /// <summary>Sent by a game client once it handles messages: the room then opens its game session.</summary>
    public const string JoinMessage = "join";

    /// <summary>What the client sends, on its way to the game session.</summary>
    public PlayerInbox Inbox { get; } = new();

    public bool Joined
    {
        get => Inbox.Joined;
        set => Inbox.Joined = value;
    }

    public ClientSession? Session
    {
        get => Inbox.Session;
        set => Inbox.Session = value;
    }

    /// <summary>Drops the connection if it never becomes a player.</summary>
    public IdleWatch Idle { get; } = new();

    /// <summary>Operator requests of this connection that wait for the room to know its operator key.</summary>
    public List<OpsRequest> HeldOps { get; } = new();

    public bool HasLeft { get; set; }

    public RoomTransport? Transport { get; set; }
}

/// <summary>
/// A room player as the game server's packet transport. Sent packets are queued and go out from the room's timer
/// (<see cref="Flush"/>), at most <see cref="PacedOutput.MaxMessageBytes"/> per tick: Player.IO drops a client when
/// too much is sent to it at once (entering a map sends ~150 KB).
/// </summary>
public sealed class RoomTransport : IPacketTransport
{
    private readonly WorldPlayer _player;
    private readonly RoomStats _stats;
    private readonly PacedOutput _output = new();
    private bool _closed;

    public RoomTransport(WorldPlayer player, RoomStats stats)
    {
        _player = player;
        _stats = stats;
        RemoteIp = player.IPAddress?.ToString() ?? "0.0.0.0";
    }

    public string RemoteAddress => $"{RemoteIp} ({_player.ConnectUserId})";

    public string RemoteIp { get; }

    /// <summary>The room pushes received data into the session; nothing reads from the transport.</summary>
    public ValueTask<int> ReceiveAsync(Memory<byte> buffer, CancellationToken cancellationToken) =>
        throw new NotSupportedException("Room players are fed by the room.");

    public bool Send(byte[] framedPacket)
    {
        if (_closed || _player.HasLeft)
        {
            return false;
        }

        // False when the player is too far behind: the connection then closes (PacketConnection.Send).
        return _output.Add(framedPacket);
    }

    /// <summary>The room's tick: sends the next message of what is queued, if anything is.</summary>
    public void Flush() => SendMessage(_player.HasLeft ? null : _output.Next());

    /// <summary>The end of a room event: sends what is queued as far as this tick's allowance isn't used up.</summary>
    public void FlushNow() => SendMessage(_player.HasLeft || _closed ? null : _output.NextNow());

    private void SendMessage(byte[]? message)
    {
        if (message is null)
        {
            return;
        }

        _stats.Sent(message.Length);
        _player.Send(WorldPlayer.StreamMessage, message);
    }

    /// <summary>Bytes queued and not yet sent.</summary>
    public int PendingBytes => _output.PendingBytes;

    public bool HasPending => _output.HasPending;

    public void Dispose()
    {
        if (_closed)
        {
            return;
        }

        // What was sent before closing (an alert box, say) still goes out.
        while (HasPending && !_player.HasLeft)
        {
            Flush();
        }

        _closed = true;
        if (!_player.HasLeft)
        {
            _player.Disconnect();
        }
    }
}
