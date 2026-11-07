using System.Net;
using System.Net.Sockets;
using System.Threading.Channels;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Orake.Common.Networking;
using Orake.Common.Protocol;
using Orake.Common.Storage;
using Orake.MainServer.Networking;

namespace Orake.MainServer;

/// <summary>
/// The main server: accepts game server connections, tracks which player is online on which server,
/// relays account/bank/guild data between game servers, and redeems codes.
/// All state is owned by a single event loop, so handlers never need locks.
/// </summary>
public sealed class MainServerHub : BackgroundService
{
    private const string CodeRedeemedMessage = "Code successfull";
    private const string CodeInvalidMessage = "Code is invalid";
    private const string CodeUnavailableMessage = "Codes are unavailable right now, please try again later";

    private readonly MainServerOptions _options;
    private readonly IRedeemCodeStore _codes;
    private readonly ILogger<MainServerHub> _logger;
    private readonly Channel<HubEvent> _events = Channel.CreateUnbounded<HubEvent>(new UnboundedChannelOptions { SingleReader = true });
    private readonly TaskCompletionSource<int> _listening = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Dictionary<GameToMainPacket, Func<GameServerConnection, PacketReader, Task>> _handlers;
    private readonly GameServerConnection?[] _connections;
    private readonly OnlinePlayer[] _players;
    private CancellationToken _stoppingToken;

    public MainServerHub(IOptions<MainServerOptions> options, IRedeemCodeStore codes, ILogger<MainServerHub> logger)
    {
        _options = options.Value;
        _codes = codes;
        _logger = logger;
        _connections = new GameServerConnection?[_options.MaxGameServers + 1];
        _players = new OnlinePlayer[_options.MaxPlayers + 1];
        for (var i = 0; i < _players.Length; i++)
        {
            _players[i] = new OnlinePlayer();
        }

        _handlers = new()
        {
            [GameToMainPacket.PlayerOnline] = HandlePlayerOnline,
            [GameToMainPacket.RemovePlayerOnline] = HandleRemovePlayerOnline,
            [GameToMainPacket.CheckOnline] = HandleCheckOnline,
            [GameToMainPacket.PlayerDataToServer] = HandlePlayerDataToServer,
            [GameToMainPacket.PlayerBankToServer] = HandlePlayerBankToServer,
            [GameToMainPacket.PlayerStatus] = HandlePlayerStatus,
            [GameToMainPacket.GuildData] = HandleGuildData,
            [GameToMainPacket.SecurityFile] = HandleSecurityFile,
            [GameToMainPacket.RedeemCode] = HandleRedeemCode,
            [GameToMainPacket.AddName] = HandleAddName,
            [GameToMainPacket.Ping] = HandlePing,
        };
    }

    /// <summary>Completes with the bound port once the server is accepting connections.</summary>
    public Task<int> ListeningPort => _listening.Task;

    // ---------------------------------------------------------------------------------------------
    // Admin API (safe to call from any thread; runs on the hub loop)
    // ---------------------------------------------------------------------------------------------

    public Task<IReadOnlyList<OnlinePlayerInfo>> GetOnlinePlayersAsync() => InvokeAsync<IReadOnlyList<OnlinePlayerInfo>>(() =>
        Enumerable.Range(1, _options.MaxPlayers)
            .Where(slot => !_players[slot].IsEmpty)
            .Select(slot => _players[slot].ToInfo(slot))
            .ToList());

    public Task<IReadOnlyList<GameServerInfo>> GetGameServersAsync() => InvokeAsync<IReadOnlyList<GameServerInfo>>(() =>
        Enumerable.Range(1, _options.MaxGameServers)
            .Select(slot => new GameServerInfo(slot, _connections[slot]?.RemoteAddress))
            .ToList());

    /// <summary>Force-removes every online entry with this login and tells all game servers.</summary>
    public Task<int> RemovePlayerAsync(string login) => InvokeAsync(() =>
    {
        var removed = 0;
        for (var slot = 1; slot <= _options.MaxPlayers; slot++)
        {
            if (!_players[slot].IsEmpty && string.Equals(_players[slot].LoginName, login, StringComparison.OrdinalIgnoreCase))
            {
                RemovePlayer(slot);
                removed++;
            }
        }

        return removed;
    });

    /// <summary>Re-sends the full online list to every game server.</summary>
    public Task<int> ResyncAsync() => InvokeAsync(() =>
    {
        var sent = 0;
        foreach (var connection in ConnectedServers())
        {
            SendPlayerOnline(connection);
            sent++;
        }

        return sent;
    });

    // ---------------------------------------------------------------------------------------------
    // Event loop
    // ---------------------------------------------------------------------------------------------

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _stoppingToken = stoppingToken;
        var listener = new TcpListener(IPAddress.Any, _options.Port);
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
        _logger.LogInformation("Listening for game servers on port {Port} ({Slots} slots)", port, _options.MaxGameServers);
        _listening.TrySetResult(port);

        var acceptTask = AcceptLoopAsync(listener, stoppingToken);
        try
        {
            await RunEventLoopAsync(stoppingToken);
        }
        finally
        {
            listener.Stop();
            foreach (var connection in ConnectedServers())
            {
                connection.Dispose();
            }

            _events.Writer.TryComplete();
            await acceptTask;
        }
    }

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                var socket = await listener.AcceptSocketAsync(cancellationToken);
                if (!_events.Writer.TryWrite(new ClientConnected(socket)))
                {
                    socket.Dispose();
                }
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
            {
                return;
            }
            catch (SocketException ex)
            {
                _logger.LogWarning(ex, "Failed to accept a connection");
            }
        }
    }

    private async Task RunEventLoopAsync(CancellationToken stoppingToken)
    {
        var nextOnlineCheck = Environment.TickCount64 + (long)_options.OnlineCheckInterval.TotalMilliseconds;
        while (!stoppingToken.IsCancellationRequested)
        {
            var wait = nextOnlineCheck - Environment.TickCount64;
            if (wait <= 0)
            {
                SendOnlineChecks();
                nextOnlineCheck = Environment.TickCount64 + (long)_options.OnlineCheckInterval.TotalMilliseconds;
                continue;
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
            timeout.CancelAfter(TimeSpan.FromMilliseconds(wait));
            try
            {
                if (!await _events.Reader.WaitToReadAsync(timeout.Token))
                {
                    return;
                }
            }
            catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
            {
                continue;
            }
            catch (OperationCanceledException)
            {
                return;
            }

            while (_events.Reader.TryRead(out var hubEvent))
            {
                try
                {
                    await HandleEventAsync(hubEvent);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
                {
                    _logger.LogError(ex, "Error while handling {Event}", hubEvent.GetType().Name);
                }
            }
        }
    }

    private Task HandleEventAsync(HubEvent hubEvent)
    {
        switch (hubEvent)
        {
            case ClientConnected connected:
                AcceptGameServer(connected.Socket);
                return Task.CompletedTask;

            case PacketReceived received when IsCurrent(received.Connection):
                return DispatchAsync(received.Connection, received.Payload);

            case ClientDisconnected disconnected when IsCurrent(disconnected.Connection):
                CloseGameServer(disconnected.Connection);
                return Task.CompletedTask;

            case Invocation invocation:
                invocation.Run();
                return Task.CompletedTask;

            default:
                return Task.CompletedTask; // Event from a connection that has already been replaced.
        }
    }

    private void AcceptGameServer(Socket socket)
    {
        var slot = Array.FindIndex(_connections, 1, connection => connection is null);
        if (slot < 0)
        {
            _logger.LogWarning("Rejected connection from {Address}: all {Slots} game server slots are in use", socket.RemoteEndPoint, _options.MaxGameServers);
            socket.Dispose();
            return;
        }

        var connection = new GameServerConnection(slot, socket);
        _connections[slot] = connection;
        _logger.LogInformation("Game server {Slot} connected from {Address}", slot, connection.RemoteAddress);
        _ = ReceiveAsync(connection);
        SendPlayerOnline(connection);
    }

    private async Task ReceiveAsync(GameServerConnection connection)
    {
        await connection.ReceiveLoopAsync(
            payload => _events.Writer.WriteAsync(new PacketReceived(connection, payload), _stoppingToken),
            _stoppingToken);
        _events.Writer.TryWrite(new ClientDisconnected(connection));
    }

    private void CloseGameServer(GameServerConnection connection)
    {
        _logger.LogInformation("Game server {Slot} ({Address}) disconnected", connection.Slot, connection.RemoteAddress);
        connection.Dispose();
        _connections[connection.Slot] = null;

        // Everyone who was on that server is gone; send the new list to the remaining servers.
        for (var slot = 1; slot <= _options.MaxPlayers; slot++)
        {
            if (_players[slot].ConnectionSlot == connection.Slot)
            {
                _players[slot].Clear();
            }
        }

        foreach (var remaining in ConnectedServers())
        {
            SendPlayerOnline(remaining);
        }
    }

    private async Task DispatchAsync(GameServerConnection connection, byte[] payload)
    {
        var reader = new PacketReader(payload);
        var packetId = (GameToMainPacket)reader.ReadInt32();
        if (reader.HasFailed || !_handlers.TryGetValue(packetId, out var handler))
        {
            _logger.LogWarning("Ignored unknown packet {PacketId} from game server {Slot}", (int)packetId, connection.Slot);
            return;
        }

        await handler(connection, reader);
    }

    private bool IsCurrent(GameServerConnection connection) => _connections[connection.Slot] == connection;

    private bool IsValidPlayerSlot(int slot) => slot >= 1 && slot <= _options.MaxPlayers;

    private bool Rejected(PacketReader reader, GameServerConnection from, string packetName)
    {
        if (!reader.HasFailed)
        {
            return false;
        }

        _logger.LogWarning("Dropped truncated {Packet} packet from game server {Slot}", packetName, from.Slot);
        return true;
    }

    // ---------------------------------------------------------------------------------------------
    // Incoming packets
    // ---------------------------------------------------------------------------------------------

    private Task HandlePlayerOnline(GameServerConnection from, PacketReader reader)
    {
        var slot = reader.ReadInt32();
        var login = reader.ReadString();
        var characterName = reader.ReadString();
        var serverNum = reader.ReadByte();
        if (Rejected(reader, from, nameof(GameToMainPacket.PlayerOnline)) || !IsValidPlayerSlot(slot))
        {
            return Task.CompletedTask;
        }

        var player = _players[slot];
        player.LoginName = login;
        player.CharacterName = characterName;
        player.ServerNum = serverNum;
        player.ConnectionSlot = from.Slot;
        SendToAllBut(from, BuildPlayerOnlineToServer(slot, player));
        return Task.CompletedTask;
    }

    private Task HandleRemovePlayerOnline(GameServerConnection from, PacketReader reader)
    {
        var slot = reader.ReadInt32();
        if (!Rejected(reader, from, nameof(GameToMainPacket.RemovePlayerOnline)) && IsValidPlayerSlot(slot))
        {
            RemovePlayer(slot);
        }

        return Task.CompletedTask;
    }

    private Task HandlePlayerStatus(GameServerConnection from, PacketReader reader)
    {
        var slot = reader.ReadInt32();
        var status = reader.ReadByte();
        if (!Rejected(reader, from, nameof(GameToMainPacket.PlayerStatus)) && status == 0 && IsValidPlayerSlot(slot))
        {
            RemovePlayer(slot);
        }

        return Task.CompletedTask;
    }

    /// <summary>A game server asks whether its idea of a player slot matches ours, and gets corrected if not.</summary>
    private Task HandleCheckOnline(GameServerConnection from, PacketReader reader)
    {
        var slot = reader.ReadInt32();
        var login = reader.ReadString();
        if (Rejected(reader, from, nameof(GameToMainPacket.CheckOnline)) || !IsValidPlayerSlot(slot))
        {
            return Task.CompletedTask;
        }

        var player = _players[slot];
        if (player.LoginName.Length == 0)
        {
            SendToAll(BuildRemovePlayerSlot(slot));
        }
        else if (!string.Equals(player.LoginName, login, StringComparison.OrdinalIgnoreCase))
        {
            SendTo(from, BuildPlayerOnlineToServer(slot, player));
        }

        return Task.CompletedTask;
    }

    private Task HandlePlayerDataToServer(GameServerConnection from, PacketReader reader)
    {
        var account = RelayWireFormat.ReadAccount(reader);
        if (Rejected(reader, from, nameof(GameToMainPacket.PlayerDataToServer)))
        {
            return Task.CompletedTask;
        }

        var writer = PacketWriter.ForMessage(MainToGamePacket.PlayerDataToServer, 64 * 1024);
        RelayWireFormat.WriteAccount(writer, account);
        SendToAllBut(from, writer);
        return Task.CompletedTask;
    }

    private Task HandlePlayerBankToServer(GameServerConnection from, PacketReader reader)
    {
        var userName = reader.ReadString();
        var bankType = reader.ReadByte();
        var bank = RelayWireFormat.ReadBank(reader);
        if (Rejected(reader, from, nameof(GameToMainPacket.PlayerBankToServer)))
        {
            return Task.CompletedTask;
        }

        var writer = PacketWriter.ForMessage(MainToGamePacket.PlayerBankToServer, 16 * 1024);
        writer.WriteString(userName.Trim(' '));
        writer.WriteByte(bankType);
        RelayWireFormat.WriteBank(writer, bank);
        SendToAllBut(from, writer);
        return Task.CompletedTask;
    }

    private Task HandleGuildData(GameServerConnection from, PacketReader reader)
    {
        var slot = reader.ReadInt32();
        var guild = RelayWireFormat.ReadGuild(reader);
        if (Rejected(reader, from, nameof(GameToMainPacket.GuildData)))
        {
            return Task.CompletedTask;
        }

        var writer = PacketWriter.ForMessage(MainToGamePacket.GuildData, 16 * 1024);
        writer.WriteInt32(slot);
        RelayWireFormat.WriteGuild(writer, guild);
        SendToAllBut(from, writer);
        return Task.CompletedTask;
    }

    /// <summary>Relays a security/ban record (IP, MAC, HDID, login, name, each with a flag) to the other servers.</summary>
    private Task HandleSecurityFile(GameServerConnection from, PacketReader reader)
    {
        var writer = PacketWriter.ForMessage(MainToGamePacket.SecurityFile);
        for (var i = 0; i < 5; i++)
        {
            writer.WriteString(reader.ReadString());
            writer.WriteByte(reader.ReadByte());
        }

        writer.WriteByte(reader.ReadByte());
        if (!Rejected(reader, from, nameof(GameToMainPacket.SecurityFile)))
        {
            SendToAllBut(from, writer);
        }

        return Task.CompletedTask;
    }

    private async Task HandleRedeemCode(GameServerConnection from, PacketReader reader)
    {
        var playerIndex = reader.ReadInt32();
        var code = reader.ReadString();
        if (Rejected(reader, from, nameof(GameToMainPacket.RedeemCode)))
        {
            return;
        }

        RedeemCode? claimed;
        try
        {
            claimed = await _codes.TryClaimAsync(code, _stoppingToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Redeem code storage failed");
            SendTo(from, BuildPlayerMsg(playerIndex, CodeUnavailableMessage));
            return;
        }

        if (claimed is null)
        {
            SendTo(from, BuildPlayerMsg(playerIndex, CodeInvalidMessage));
            return;
        }

        _logger.LogInformation("Player {PlayerIndex} on game server {Slot} redeemed {Code} (item {Item} x{Value})",
            playerIndex, from.Slot, claimed.Code, claimed.ItemNum, claimed.ItemValue);

        var item = PacketWriter.ForMessage(MainToGamePacket.RedeemItem, 16);
        item.WriteInt32(playerIndex);
        item.WriteInt32(claimed.ItemNum);
        item.WriteInt32(claimed.ItemValue);
        SendTo(from, item);
        SendTo(from, BuildPlayerMsg(playerIndex, CodeRedeemedMessage));
    }

    private Task HandleAddName(GameServerConnection from, PacketReader reader)
    {
        var name = reader.ReadString();
        if (!Rejected(reader, from, nameof(GameToMainPacket.AddName)))
        {
            var writer = PacketWriter.ForMessage(MainToGamePacket.AddName);
            writer.WriteString(name);
            SendToAllBut(from, writer);
        }

        return Task.CompletedTask;
    }

    private Task HandlePing(GameServerConnection from, PacketReader reader)
    {
        SendTo(from, PacketWriter.ForMessage(MainToGamePacket.Ping, 4));
        return Task.CompletedTask;
    }

    // ---------------------------------------------------------------------------------------------
    // Outgoing packets
    // ---------------------------------------------------------------------------------------------

    private void RemovePlayer(int slot)
    {
        _players[slot].Clear();
        SendToAll(BuildRemovePlayerSlot(slot));
    }

    /// <summary>Tells a game server its own slot number plus the full online list.</summary>
    private void SendPlayerOnline(GameServerConnection connection)
    {
        var writer = PacketWriter.ForMessage(MainToGamePacket.PlayerOnline, 8 * 1024);
        writer.WriteInt16((short)connection.Slot);
        for (var slot = 1; slot <= _options.MaxPlayers; slot++)
        {
            var player = _players[slot];
            writer.WriteString(player.LoginName.Length > 0 ? player.LoginName : " ");
            writer.WriteString(player.CharacterName.Length > 0 ? player.CharacterName : " ");
            writer.WriteByte(player.ServerNum);
        }

        SendTo(connection, writer);
    }

    private void SendOnlineChecks()
    {
        for (var slot = 1; slot <= _options.MaxPlayers; slot++)
        {
            var player = _players[slot];
            if (player.LoginName.Length == 0 || player.ConnectionSlot < 1 || player.ConnectionSlot > _options.MaxGameServers)
            {
                continue;
            }

            if (_connections[player.ConnectionSlot] is { } connection)
            {
                var writer = PacketWriter.ForMessage(MainToGamePacket.CheckOnline);
                writer.WriteString(player.LoginName);
                SendTo(connection, writer);
            }
        }
    }

    private static PacketWriter BuildPlayerOnlineToServer(int slot, OnlinePlayer player)
    {
        var writer = PacketWriter.ForMessage(MainToGamePacket.PlayerOnlineToServer);
        writer.WriteInt32(slot);
        writer.WriteString(player.LoginName);
        writer.WriteString(player.CharacterName);
        writer.WriteByte(player.ServerNum);
        return writer;
    }

    private static PacketWriter BuildRemovePlayerSlot(int slot)
    {
        var writer = PacketWriter.ForMessage(MainToGamePacket.RemovePlayerSlot, 8);
        writer.WriteInt32(slot);
        return writer;
    }

    private static PacketWriter BuildPlayerMsg(int playerIndex, string message)
    {
        var writer = PacketWriter.ForMessage(MainToGamePacket.PlayerMsg);
        writer.WriteInt32(playerIndex);
        writer.WriteString(message);
        return writer;
    }

    private IEnumerable<GameServerConnection> ConnectedServers()
    {
        for (var slot = 1; slot <= _options.MaxGameServers; slot++)
        {
            if (_connections[slot] is { IsOpen: true } connection)
            {
                yield return connection;
            }
        }
    }

    private static void SendTo(GameServerConnection connection, PacketWriter packet) =>
        connection.Send(FrameDecoder.Frame(packet.WrittenSpan));

    private void SendToAll(PacketWriter packet) => SendToAllBut(null, packet);

    private void SendToAllBut(GameServerConnection? except, PacketWriter packet)
    {
        var framed = FrameDecoder.Frame(packet.WrittenSpan);
        foreach (var connection in ConnectedServers().ToList())
        {
            if (connection != except)
            {
                connection.Send(framed);
            }
        }
    }

    private Task<T> InvokeAsync<T>(Func<T> action)
    {
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var invocation = new Invocation(() =>
        {
            try
            {
                completion.SetResult(action());
            }
            catch (Exception ex)
            {
                completion.SetException(ex);
            }
        });

        if (!_events.Writer.TryWrite(invocation))
        {
            completion.SetException(new InvalidOperationException("The main server is not running."));
        }

        return completion.Task;
    }

    private abstract record HubEvent;

    private sealed record ClientConnected(Socket Socket) : HubEvent;

    private sealed record PacketReceived(GameServerConnection Connection, byte[] Payload) : HubEvent;

    private sealed record ClientDisconnected(GameServerConnection Connection) : HubEvent;

    private sealed record Invocation(Action Run) : HubEvent;

    private sealed class OnlinePlayer
    {
        public string LoginName { get; set; } = string.Empty;
        public string CharacterName { get; set; } = string.Empty;
        public byte ServerNum { get; set; }
        public int ConnectionSlot { get; set; }
        public bool IsEmpty => LoginName.Length == 0;

        public void Clear()
        {
            LoginName = string.Empty;
            CharacterName = string.Empty;
            ServerNum = 0;
            ConnectionSlot = 0;
        }

        public OnlinePlayerInfo ToInfo(int slot) => new(slot, LoginName, CharacterName, ServerNum, ConnectionSlot);
    }
}

public sealed record OnlinePlayerInfo(int Slot, string LoginName, string CharacterName, byte ServerNum, int GameServerSlot);

public sealed record GameServerInfo(int Slot, string? RemoteAddress)
{
    public bool IsConnected => RemoteAddress is not null;
}
