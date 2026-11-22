using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Orake.Common.Networking;
using Orake.Common.Protocol;
using Orake.Common.Storage;

namespace Orake.GameServer.Networking;

/// <summary>
/// Accepts game clients, enforces the VB6 connection rules (bans, maintenance mode, packet size and flood limits),
/// and dispatches packets to handlers on the game loop.
/// </summary>
public sealed class ClientListener : BackgroundService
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
    private readonly TaskCompletionSource<int> _listening = new(TaskCreationOptions.RunContinuationsAsynchronously);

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

    public Task<int> ListeningPort => _listening.Task;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await _loop.Started.WaitAsync(stoppingToken);
        var listener = new TcpListener(IPAddress.Parse(_options.ListenAddress), _options.Port);
        try
        {
            listener.Start();
        }
        catch (Exception ex)
        {
            _listening.TrySetException(ex);
            throw;
        }

        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        _listening.TrySetResult(port);
        _logger.LogInformation("Server #{ServerNumber} listening for clients on port {Port}", _options.ServerNumber, port);

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                Socket socket;
                try
                {
                    socket = await listener.AcceptSocketAsync(stoppingToken);
                }
                catch (SocketException ex)
                {
                    _logger.LogWarning(ex, "Failed to accept a client");
                    continue;
                }

                var transport = new SocketTransport(socket);
                _loop.Post(() => OnConnectedAsync(transport, stoppingToken));
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            listener.Stop();
            await _loop.InvokeAsync(() =>
            {
                foreach (var session in _sessions.All.ToList())
                {
                    Close(session);
                }

                return true;
            }).WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None).ContinueWith(_ => { }, TaskScheduler.Default);
        }
    }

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
        _logger.LogInformation("Client {Slot} ({Address}) disconnected{Reason}", session.Slot, session.Connection.RemoteAddress,
            session.Connection.CloseReason is { } reason ? $": {reason}" : string.Empty);

        try
        {
            SessionClosed?.Invoke(session);
        }
        finally
        {
            SendHighIndex();
        }
    }

    /// <summary>
    /// Takes a client connection from another listener (the WebSocket endpoint) through the same connect rules
    /// as TCP clients, on the game loop.
    /// </summary>
    public void Accept(IPacketTransport transport, CancellationToken stoppingToken) =>
        _loop.Post(() => OnConnectedAsync(transport, stoppingToken));

    private async Task OnConnectedAsync(IPacketTransport transport, CancellationToken stoppingToken)
    {
        if (IsIpBlocked is { } isBlocked && await isBlocked(transport.RemoteIp, stoppingToken))
        {
            transport.Dispose();
            return;
        }

        var slot = _sessions.FindFreeSlot();
        if (slot < 0)
        {
            using var rejected = new PacketConnection(0, transport, () => MaxClientPacketLength);
            var full = ClientSessions.Packet(ServerPacket.AlertMsg);
            full.WriteString(ServerFullMessage);
            rejected.Send(full);
            _logger.LogWarning("Rejected {Address}: server full", rejected.RemoteAddress);
            return;
        }

        // VB6 let in-game staff of mapper level and above send bigger packets (map saves, editors).
        ClientSession? session = null;
        session = new ClientSession(new PacketConnection(slot, transport, () =>
            session is { IsPlaying: true, Access: >= (byte)Orake.Common.Game.AccessLevel.Mapper } ? FrameDecoder.DefaultMaxFrameLength : MaxClientPacketLength));
        _sessions.Add(session);
        _logger.LogInformation("Client {Slot} connected from {Address}", slot, session.Connection.RemoteAddress);

        // VB6 sent the ban message but forgot to close the socket, so banned players could keep playing.
        if (await _security.GetAsync(SecurityListKind.Ip, session.Connection.RemoteIp, stoppingToken) == "1")
        {
            AlertMsg(session, BannedMessage);
            return;
        }

        if (_options.MaintenanceMode && !_options.MaintenanceAllowedIps.Contains(session.Connection.RemoteIp))
        {
            AlertMsg(session, MaintenanceMessage);
            return;
        }

        _ = ReceiveAsync(session, stoppingToken);

        var online = ClientSessions.Packet(ServerPacket.PlayersOnline, 8);
        online.WriteInt32(_sessions.Count - 1);
        session.Connection.Send(online);
        SendHighIndex();
    }

    private async Task ReceiveAsync(ClientSession session, CancellationToken stoppingToken)
    {
        await session.Connection.ReceiveLoopAsync(
            payload =>
            {
                _loop.Post(() => DispatchAsync(session, payload));
                return ValueTask.CompletedTask;
            },
            stoppingToken);
        _loop.Post(() => Close(session));
    }

    private async Task DispatchAsync(ClientSession session, byte[] payload)
    {
        if (_sessions[session.Slot] != session)
        {
            return;
        }

        if (IsFlooding(session))
        {
            _logger.LogWarning("Client {Slot} ({Address}) kicked for packet flooding", session.Slot, session.Connection.RemoteAddress);
            AlertMsg(session, LostConnectionMessage);
            return;
        }

        var reader = new PacketReader(payload);
        var id = reader.ReadInt32();
        if (reader.HasFailed || id < 1 || !Enum.IsDefined((ClientPacket)id))
        {
            AlertMsg(session, LostConnectionMessage);
            return;
        }

        await _router.DispatchAsync(session, (ClientPacket)id, reader);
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

    /// <summary>Checked before a client gets a slot; a blocked address is dropped without a message (VB6 FindBlockIP).</summary>
    public Func<string, CancellationToken, Task<bool>>? IsIpBlocked { get; set; }
}

/// <summary>
/// Maps client packet ids to handlers. Game systems register their handlers at startup; packets without a
/// handler (not ported yet) are logged once per id.
/// </summary>
public sealed class ClientPacketRouter
{
    private readonly Dictionary<ClientPacket, Func<ClientSession, PacketReader, Task>> _handlers = [];
    private readonly HashSet<ClientPacket> _reportedMissing = [];
    private readonly ILogger<ClientPacketRouter> _logger;

    public ClientPacketRouter(ILogger<ClientPacketRouter> logger)
    {
        _logger = logger;
    }

    public IReadOnlyCollection<ClientPacket> Handled => _handlers.Keys;

    public void Register(ClientPacket id, Func<ClientSession, PacketReader, Task> handler)
    {
        if (!_handlers.TryAdd(id, handler))
        {
            throw new InvalidOperationException($"A handler for {id} is already registered.");
        }
    }

    public void Register(ClientPacket id, Action<ClientSession, PacketReader> handler) =>
        Register(id, (session, reader) =>
        {
            handler(session, reader);
            return Task.CompletedTask;
        });

    public Task DispatchAsync(ClientSession session, ClientPacket id, PacketReader reader)
    {
        if (_handlers.TryGetValue(id, out var handler))
        {
            return handler(session, reader);
        }

        if (_reportedMissing.Add(id))
        {
            _logger.LogWarning("Client packet {Packet} is not ported yet; ignoring", id);
        }

        return Task.CompletedTask;
    }
}
