using Orake.Common.Networking;
using Orake.GameServer.Networking;
using PlayerIO.GameLibrary;

namespace Orake.PlayerIO.Host;

/// <summary>A client in the world room. Its byte stream is the socket server's: length-prefixed packets.</summary>
public sealed class WorldPlayer : BasePlayer
{
    /// <summary>Message type of game traffic: one byte array of stream data, either way.</summary>
    public const string StreamMessage = "p";

    /// <summary>Large enough for in-game mappers' map saves; the session applies the per-player limit.</summary>
    public FrameDecoder Decoder { get; } = new(() => FrameDecoder.DefaultMaxFrameLength);

    public ClientSession? Session { get; set; }

    /// <summary>Packets that arrived before the session was ready.</summary>
    public List<byte[]> Early { get; } = new();

    public bool HasLeft { get; set; }
}

/// <summary>A room player as the game server's packet transport.</summary>
public sealed class RoomTransport : IPacketTransport
{
    private readonly WorldPlayer _player;
    private bool _closed;

    public RoomTransport(WorldPlayer player)
    {
        _player = player;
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

        _player.Send(WorldPlayer.StreamMessage, framedPacket);
        return true;
    }

    public void Dispose()
    {
        if (_closed)
        {
            return;
        }

        _closed = true;
        if (!_player.HasLeft)
        {
            _player.Disconnect();
        }
    }
}
