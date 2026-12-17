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

    public bool Joined { get; set; }

    /// <summary>Large enough for in-game mappers' map saves; the session applies the per-player limit.</summary>
    public FrameDecoder Decoder { get; } = new(() => FrameDecoder.DefaultMaxFrameLength);

    public ClientSession? Session { get; set; }

    /// <summary>Packets that arrived before the session was ready.</summary>
    public List<byte[]> Early { get; } = new();

    public bool HasLeft { get; set; }

    public RoomTransport? Transport { get; set; }
}

/// <summary>
/// A room player as the game server's packet transport. Sent packets are queued and go out from the room's timer
/// (<see cref="Flush"/>), at most <see cref="MaxMessageBytes"/> per tick: Player.IO drops a client when too much is
/// sent to it at once (entering a map sends ~150 KB).
/// </summary>
public sealed class RoomTransport : IPacketTransport
{
    public const int MaxMessageBytes = 8 * 1024;

    private readonly WorldPlayer _player;
    private readonly RoomStats _stats;
    private readonly Queue<byte[]> _pending = new();
    private int _pendingBytes;
    private byte[]? _partial;
    private int _partialOffset;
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

        _pending.Enqueue(framedPacket);
        _pendingBytes += framedPacket.Length;
        return true;
    }

    /// <summary>Sends up to <see cref="MaxMessageBytes"/> of what is queued, as one message.</summary>
    public void Flush()
    {
        if (_player.HasLeft || (_partial is null && _pending.Count == 0))
        {
            return;
        }

        var message = new MemoryStream();
        while (message.Length < MaxMessageBytes)
        {
            if (_partial is null)
            {
                if (_pending.Count == 0)
                {
                    break;
                }

                _partial = _pending.Dequeue();
                _partialOffset = 0;
            }

            var count = (int)Math.Min(_partial.Length - _partialOffset, MaxMessageBytes - message.Length);
            message.Write(_partial, _partialOffset, count);
            _partialOffset += count;
            _pendingBytes -= count;
            if (_partialOffset == _partial.Length)
            {
                _partial = null;
            }
        }

        _stats.Sent((int)message.Length);
        _player.Send(WorldPlayer.StreamMessage, message.ToArray());
    }

    /// <summary>Bytes queued and not yet sent.</summary>
    public int PendingBytes => _pendingBytes;

    public bool HasPending => _partial is not null || _pending.Count > 0;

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
