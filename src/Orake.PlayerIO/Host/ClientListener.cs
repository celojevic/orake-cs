using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Orake.Common.Networking;
using Orake.Common.Protocol;
using Orake.Common.Storage;

namespace Orake.GameServer.Networking;

/// <summary>
/// Client connections in a Player.IO room. The room hands over each player that joins, each packet message and each
/// player that leaves; the VB6 connection rules (bans, maintenance mode, flood limits) are applied as in the socket
/// server's listener.
/// </summary>
public sealed class ClientListener
{
    /// <summary>VB6 disconnects clients that send a packet of 1000 bytes or more (except in-game mappers and up).</summary>
    public const int MaxClientPacketLength = 999;

    private const string LostConnectionMessage = "You have lost connection to the server!";
    private const string BannedMessage = "You have been banned from Orake Classic and can no longer play.";
    private const string MaintenanceMessage = "The server is currently under maintenance. Please try again in a few minutes or visit orakeonline.com or the Orake Classic Discord for updates on the server's status.";
    private const string ServerFullMessage = "Server is currently full.";

    private readonly GameServerOptions _options;
    private readonly GameLoop _loop;
    private readonly ClientSessions _sessions;
    private readonly ClientPacketRouter _router;
    private readonly ISecurityList _security;
    private readonly ILogger<ClientListener> _logger;

    public ClientListener(
        IOptions<GameServerOptions> options,
        GameLoop loop,
        ClientSessions sessions,
        ClientPacketRouter router,
        ISecurityList security,
        ILogger<ClientListener> logger)
    {
        _options = options.Value;
        _loop = loop;
        _sessions = sessions;
        _router = router;
        _security = security;
        _logger = logger;
    }

    /// <summary>Raised on the game loop after a session is closed (for game logic such as LeftGame).</summary>
    public event Action<ClientSession>? SessionClosed;

    /// <summary>Checked before a client gets a slot; a blocked address is dropped without a message (VB6 FindBlockIP).</summary>
    public Func<string, CancellationToken, Task<bool>>? IsIpBlocked { get; set; }

    /// <summary>Sends an alert box to the client, optionally closing the connection (VB6 <c>AlertMsg</c>).</summary>
    public void AlertMsg(ClientSession session, string message, bool close = true)
    {
        var packet = ClientSessions.Packet(ServerPacket.AlertMsg, message.Length + 8);
        packet.WriteString(message);
        session.Connection.Send(packet);
        if (close)
        {
            Close(session);
        }
    }

    /// <summary>Closes a session and runs disconnect logic. Safe to call more than once.</summary>
    public void Close(ClientSession session)
    {
        if (_sessions[session.Slot] != session)
        {
            return;
        }

        _sessions.Remove(session);
        session.Connection.Dispose();
        _logger.LogInformation("Client {Slot} ({Address}) disconnected", session.Slot, session.Connection.RemoteAddress);

        try
        {
            SessionClosed?.Invoke(session);
        }
        finally
        {
            SendHighIndex();
        }
    }

    /// <summary>A player joined the room. Returns the session, or null if the connection was refused.</summary>
    public async Task<ClientSession?> ConnectAsync(IPacketTransport transport)
    {
        if (IsIpBlocked is { } isBlocked && await isBlocked(transport.RemoteIp, _loop.StoppingToken))
        {
            transport.Dispose();
            return null;
        }

        var slot = _sessions.FindFreeSlot();
        if (slot < 0)
        {
            using var rejected = new PacketConnection(0, transport, () => MaxClientPacketLength);
            var full = ClientSessions.Packet(ServerPacket.AlertMsg);
            full.WriteString(ServerFullMessage);
            rejected.Send(full);
            _logger.LogWarning("Rejected {Address}: server full", rejected.RemoteAddress);
            return null;
        }

        var session = new ClientSession(new PacketConnection(slot, transport, () => MaxClientPacketLength));
        _sessions.Add(session);
        _logger.LogInformation("Client {Slot} connected from {Address}", slot, session.Connection.RemoteAddress);

        // VB6 sent the ban message but forgot to close the socket, so banned players could keep playing.
        if (await _security.GetAsync(SecurityListKind.Ip, session.Connection.RemoteIp, _loop.StoppingToken) == "1")
        {
            AlertMsg(session, BannedMessage);
            return null;
        }

        if (_options.MaintenanceMode && !_options.MaintenanceAllowedIps.Contains(session.Connection.RemoteIp))
        {
            AlertMsg(session, MaintenanceMessage);
            return null;
        }

        var online = ClientSessions.Packet(ServerPacket.PlayersOnline, 8);
        online.WriteInt32(_sessions.Count - 1);
        session.Connection.Send(online);
        SendHighIndex();
        return session;
    }

    /// <summary>A packet (without its length prefix) from a player.</summary>
    public Task ReceiveAsync(ClientSession session, byte[] payload)
    {
        if (_sessions[session.Slot] != session)
        {
            return Task.CompletedTask;
        }

        // VB6 let in-game staff of mapper level and above send bigger packets (map saves, editors).
        var limit = session is { IsPlaying: true, Access: >= (byte)Orake.Common.Game.AccessLevel.Mapper }
            ? FrameDecoder.DefaultMaxFrameLength
            : MaxClientPacketLength;
        if (payload.Length > limit)
        {
            _logger.LogWarning("Client {Slot} ({Address}) sent a packet of {Length} bytes", session.Slot, session.Connection.RemoteAddress, payload.Length);
            Close(session);
            return Task.CompletedTask;
        }

        if (IsFlooding(session))
        {
            _logger.LogWarning("Client {Slot} ({Address}) kicked for packet flooding", session.Slot, session.Connection.RemoteAddress);
            AlertMsg(session, LostConnectionMessage);
            return Task.CompletedTask;
        }

        var reader = new PacketReader(payload);
        var id = reader.ReadInt32();
        if (reader.HasFailed || id < 1 || !typeof(ClientPacket).IsEnumDefined(id))
        {
            AlertMsg(session, LostConnectionMessage);
            return Task.CompletedTask;
        }

        return _router.DispatchAsync(session, (ClientPacket)id, reader);
    }

    /// <summary>VB6 limits: 120 packets/second before playing, 83 while playing (staff exempt).</summary>
    private static bool IsFlooding(ClientSession session)
    {
        var now = GameLoop.Now;
        if (now >= session.FloodWindowEnd)
        {
            session.FloodWindowEnd = now + 1000;
            session.PacketsInWindow = 0;
        }

        session.PacketsInWindow++;
        if (session.IsPlaying)
        {
            return session.Access <= 1 && session.PacketsInWindow > 83;
        }

        return session.PacketsInWindow > 120;
    }

    private void SendHighIndex()
    {
        var packet = ClientSessions.Packet(ServerPacket.HighIndex, 8);
        packet.WriteInt32(_sessions.HighIndex);
        _sessions.SendToAll(packet);
    }
}
