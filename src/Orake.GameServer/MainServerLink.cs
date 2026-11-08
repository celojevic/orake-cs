using System.Net.Sockets;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Protocol;
using Orake.Common.Storage;
using Orake.GameServer.Networking;

namespace Orake.GameServer;

/// <summary>
/// The connection to the main server (VB6 <c>modExtraTCP</c>): keeps the network-wide online list, saves accounts,
/// banks and guilds relayed from other game servers, and forwards redeem codes. Reconnects automatically
/// (VB6 refused to start without the main server and never reconnected).
/// </summary>
public sealed class MainServerLink : BackgroundService
{
    public const int MaxNetworkPlayers = 320;

    private const string AlreadyConnectedMessage = "You are already connected to Orake Classic!";

    private readonly GameServerOptions _options;
    private readonly GameLoop _loop;
    private readonly ClientSessions _sessions;
    private readonly ClientListener _clients;
    private readonly IAccountStore _accounts;
    private readonly IGuildStore _guilds;
    private readonly ICharacterNameRegistry _names;
    private readonly ISecurityList _security;
    private readonly ILogger<MainServerLink> _logger;
    private readonly Dictionary<MainToGamePacket, Func<PacketReader, Task>> _handlers;
    private PacketConnection? _connection;
    private long _pingSentAt;

    public MainServerLink(
        IOptions<GameServerOptions> options,
        GameLoop loop,
        ClientSessions sessions,
        ClientListener clients,
        IAccountStore accounts,
        IGuildStore guilds,
        ICharacterNameRegistry names,
        ISecurityList security,
        ILogger<MainServerLink> logger)
    {
        _options = options.Value;
        _loop = loop;
        _sessions = sessions;
        _clients = clients;
        _accounts = accounts;
        _guilds = guilds;
        _names = names;
        _security = security;
        _logger = logger;
        _handlers = new()
        {
            [MainToGamePacket.PlayerOnline] = HandlePlayerOnline,
            [MainToGamePacket.PlayerOnlineToServer] = HandlePlayerOnlineToServer,
            [MainToGamePacket.PlayerDataToServer] = HandlePlayerDataToServer,
            [MainToGamePacket.PlayerBankToServer] = HandlePlayerBankToServer,
            [MainToGamePacket.CheckOnline] = HandleCheckOnline,
            [MainToGamePacket.RemovePlayerSlot] = HandleRemovePlayerSlot,
            [MainToGamePacket.GuildData] = HandleGuildData,
            [MainToGamePacket.SecurityFile] = HandleSecurityFile,
            [MainToGamePacket.PlayerMsg] = HandlePlayerMsg,
            [MainToGamePacket.RedeemItem] = HandleRedeemItem,
            [MainToGamePacket.AddName] = HandleAddName,
            [MainToGamePacket.Ping] = HandlePing,
        };
    }

    /// <summary>Who is online on which server, network-wide. Slots 1..320; empty entries have a blank login.</summary>
    public NetworkPlayer[] Online { get; } = Enumerable.Range(0, MaxNetworkPlayers + 1).Select(_ => new NetworkPlayer()).ToArray();

    /// <summary>This server's connection slot on the main server (0 until known).</summary>
    public short ServerIndex { get; private set; }

    public bool IsConnected => _connection is { IsOpen: true };

    /// <summary>Round trip of the last ping in milliseconds, or -1.</summary>
    public long LastPingMs { get; private set; } = -1;

    /// <summary>A player message from the main server (player index, text). Raised on the game loop.</summary>
    public event Action<ClientSession, string>? PlayerMessageReceived;

    /// <summary>A redeemed code's reward (player, item number, amount). Raised on the game loop.</summary>
    public event Action<ClientSession, int, int>? RedeemItemReceived;

    // ---------------------------------------------------------------------------------------------
    // Outgoing (call from the game loop)
    // ---------------------------------------------------------------------------------------------

    /// <summary>Registers a player as online network-wide (VB6 <c>AddPlayerOnline</c>).</summary>
    public void AddPlayerOnline(string login, string characterName)
    {
        var slot = Array.FindIndex(Online, 1, p => p.IsEmpty);
        if (slot < 0)
        {
            _logger.LogWarning("Network online list is full; {Login} not registered", login);
            return;
        }

        Online[slot].Set(login, characterName, _options.ServerNumber);
        var packet = PacketWriter.ForMessage(GameToMainPacket.PlayerOnline);
        packet.WriteInt32(slot);
        packet.WriteString(login);
        packet.WriteString(characterName);
        packet.WriteByte(_options.ServerNumber);
        Send(packet);
    }

    /// <summary>Removes every network entry for a login (VB6 <c>RemovePlayerOnline</c>).</summary>
    public void RemovePlayerOnline(string login)
    {
        for (var slot = 1; slot <= MaxNetworkPlayers; slot++)
        {
            if (string.Equals(Online[slot].LoginName, login, StringComparison.OrdinalIgnoreCase))
            {
                Online[slot].Clear();
                var packet = PacketWriter.ForMessage(GameToMainPacket.RemovePlayerOnline, 8);
                packet.WriteInt32(slot);
                Send(packet);
            }
        }
    }

    /// <summary>The server number a login is online on, or 0.</summary>
    public int FindAccountServer(string login) =>
        Online.Skip(1).FirstOrDefault(p => string.Equals(p.LoginName.Trim(), login.Trim(), StringComparison.OrdinalIgnoreCase))?.ServerNum ?? 0;

    /// <summary>The server number a character is online on, or 0.</summary>
    public int FindCharacterServer(string characterName) =>
        Online.Skip(1).FirstOrDefault(p => string.Equals(p.CharacterName.Trim(), characterName.Trim(), StringComparison.OrdinalIgnoreCase))?.ServerNum ?? 0;

    public void SendPlayerData(Account account)
    {
        var packet = PacketWriter.ForMessage(GameToMainPacket.PlayerDataToServer, 64 * 1024);
        RelayWireFormat.WriteAccount(packet, account, RelayStyle.GameServer);
        Send(packet);
    }

    public void SendBankTab(string login, int tab, Bank bank)
    {
        var packet = PacketWriter.ForMessage(GameToMainPacket.PlayerBankToServer, 16 * 1024);
        packet.WriteString(login.Trim());
        packet.WriteByte((byte)tab);
        RelayWireFormat.WriteBank(packet, bank);
        Send(packet);
    }

    public void SendGuild(int guildSlot, Guild guild)
    {
        var packet = PacketWriter.ForMessage(GameToMainPacket.GuildData, 16 * 1024);
        packet.WriteInt32(guildSlot);
        RelayWireFormat.WriteGuild(packet, guild);
        Send(packet);
    }

    public void SendSecurityEntry(SecurityRelay entry)
    {
        var packet = PacketWriter.ForMessage(GameToMainPacket.SecurityFile);
        packet.WriteString(entry.Ip);
        packet.WriteByte(entry.IpFlag);
        packet.WriteString(entry.Mac);
        packet.WriteByte(entry.MacFlag);
        packet.WriteString(entry.Hdid);
        packet.WriteByte(entry.HdidFlag);
        packet.WriteString(entry.Login);
        packet.WriteByte(entry.LoginFlag);
        packet.WriteString(entry.Name);
        packet.WriteByte(entry.CaptchaFlag);
        packet.WriteByte(entry.WarnFlag);
        Send(packet);
    }

    public void SendRedeemCode(int playerIndex, string code)
    {
        var packet = PacketWriter.ForMessage(GameToMainPacket.RedeemCode);
        packet.WriteInt32(playerIndex);
        packet.WriteString(code);
        Send(packet);
    }

    public void SendAddName(string name)
    {
        var packet = PacketWriter.ForMessage(GameToMainPacket.AddName);
        packet.WriteString(name);
        Send(packet);
    }

    private void SendPing()
    {
        _pingSentAt = GameLoop.Now;
        Send(PacketWriter.ForMessage(GameToMainPacket.Ping, 4));
    }

    private void Send(PacketWriter packet)
    {
        if (_connection is not { IsOpen: true } connection || !connection.Send(packet))
        {
            _logger.LogDebug("Main server not connected; dropped a packet");
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Connection
    // ---------------------------------------------------------------------------------------------

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await _loop.Started.WaitAsync(stoppingToken);
        var link = _options.MainServer;
        while (!stoppingToken.IsCancellationRequested)
        {
            var socket = new Socket(SocketType.Stream, ProtocolType.Tcp);
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(5));
                await socket.ConnectAsync(link.Host, link.Port, timeout.Token);
            }
            catch (Exception ex) when (ex is SocketException or OperationCanceledException && !stoppingToken.IsCancellationRequested)
            {
                socket.Dispose();
                _logger.LogWarning("Cannot reach the main server at {Host}:{Port}; retrying in {Delay}s", link.Host, link.Port, link.ReconnectDelay.TotalSeconds);
                await Task.Delay(link.ReconnectDelay, stoppingToken).ContinueWith(_ => { }, TaskScheduler.Default);
                continue;
            }
            catch (OperationCanceledException)
            {
                socket.Dispose();
                return;
            }

            var connection = new PacketConnection(0, socket);
            await _loop.InvokeAsync(() => _connection = connection);
            _logger.LogInformation("Connected to the main server at {Host}:{Port}", link.Host, link.Port);

            using var pinger = new PeriodicTimer(link.PingInterval);
            var pingTask = PingLoopAsync(pinger, stoppingToken);
            await connection.ReceiveLoopAsync(
                payload =>
                {
                    _loop.Post(() => DispatchAsync(payload));
                    return ValueTask.CompletedTask;
                },
                stoppingToken);
            pinger.Dispose();
            await pingTask;
            connection.Dispose();

            await _loop.InvokeAsync(() =>
            {
                _connection = null;
                foreach (var player in Online)
                {
                    player.Clear();
                }

                return true;
            });

            if (!stoppingToken.IsCancellationRequested)
            {
                _logger.LogWarning("Lost the main server connection{Reason}; reconnecting", connection.CloseReason is { } r ? $" ({r})" : string.Empty);
                await Task.Delay(link.ReconnectDelay, stoppingToken).ContinueWith(_ => { }, TaskScheduler.Default);
            }
        }
    }

    private async Task PingLoopAsync(PeriodicTimer timer, CancellationToken stoppingToken)
    {
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                _loop.Post(SendPing);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task DispatchAsync(byte[] payload)
    {
        var reader = new PacketReader(payload);
        var id = (MainToGamePacket)reader.ReadInt32();
        if (reader.HasFailed || !_handlers.TryGetValue(id, out var handler))
        {
            _logger.LogWarning("Ignored unknown packet {Packet} from the main server", (int)id);
            return;
        }

        await handler(reader);
        if (reader.HasFailed)
        {
            _logger.LogWarning("Truncated {Packet} packet from the main server", id);
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Incoming
    // ---------------------------------------------------------------------------------------------

    private Task HandlePlayerOnline(PacketReader reader)
    {
        ServerIndex = reader.ReadInt16();
        for (var slot = 1; slot <= MaxNetworkPlayers; slot++)
        {
            Online[slot].Set(reader.ReadString(), reader.ReadString(), reader.ReadByte());
        }

        _logger.LogInformation("Main server assigned connection slot {Slot}; {Count} players online network-wide",
            ServerIndex, Online.Count(p => !p.IsEmpty));
        return Task.CompletedTask;
    }

    private Task HandleRemovePlayerSlot(PacketReader reader)
    {
        var slot = reader.ReadInt32();
        if (slot is > 0 and <= MaxNetworkPlayers)
        {
            Online[slot].Clear();
        }

        return Task.CompletedTask;
    }

    private Task HandlePlayerOnlineToServer(PacketReader reader)
    {
        var slot = reader.ReadInt32();
        var login = reader.ReadString();
        var characterName = reader.ReadString();
        var serverNum = reader.ReadByte();
        if (reader.HasFailed || slot is <= 0 or > MaxNetworkPlayers)
        {
            return Task.CompletedTask;
        }

        Online[slot].Set(login, characterName, serverNum);

        // The account just logged in elsewhere: kick the copy on this server.
        if (serverNum != _options.ServerNumber && _sessions.FindByLogin(login) is { } local)
        {
            _clients.AlertMsg(local, AlreadyConnectedMessage);
        }

        return Task.CompletedTask;
    }

    private async Task HandlePlayerDataToServer(PacketReader reader)
    {
        var account = RelayWireFormat.ReadAccount(reader, RelayStyle.GameServer);
        if (reader.HasFailed || account.LoginName.Length == 0)
        {
            return;
        }

        await _accounts.SaveAsync(account, _loop.StoppingToken);
    }

    private async Task HandlePlayerBankToServer(PacketReader reader)
    {
        var login = reader.ReadString();
        var tab = reader.ReadByte();
        var bank = RelayWireFormat.ReadBank(reader, RelayStyle.GameServer);
        if (reader.HasFailed || tab is < 1 or > GameConstants.MaxBankTabs || login.Trim().Length == 0)
        {
            return;
        }

        // VB6 wrote every relayed tab at the start of the file, so tab 3 overwrote tab 1 (and 4 overwrote 2).
        await _accounts.SaveBankTabAsync(login, tab, bank, _loop.StoppingToken);
    }

    /// <summary>
    /// Replies with this server's local slot for the login and whether it is online here. (The main server
    /// only acts on "not online" replies with a non-zero slot, so in practice this is informational.)
    /// </summary>
    private Task HandleCheckOnline(PacketReader reader)
    {
        var login = reader.ReadString();
        var local = _sessions.FindByLogin(login);
        var packet = PacketWriter.ForMessage(GameToMainPacket.PlayerStatus, 9);
        packet.WriteInt32(local?.Slot ?? 0);
        packet.WriteByte(local is null ? (byte)0 : (byte)1);
        Send(packet);
        return Task.CompletedTask;
    }

    private async Task HandleGuildData(PacketReader reader)
    {
        reader.ReadInt32(); // the sender's guild slot; not meaningful here
        var guild = RelayWireFormat.ReadGuild(reader, RelayStyle.GameServer);
        if (!reader.HasFailed)
        {
            await _guilds.SaveAsync(guild, _loop.StoppingToken);
        }
    }

    private async Task HandleSecurityFile(PacketReader reader)
    {
        var entry = new SecurityRelay(
            reader.ReadString(), reader.ReadByte(),
            reader.ReadString(), reader.ReadByte(),
            reader.ReadString(), reader.ReadByte(),
            reader.ReadString(), reader.ReadByte(),
            reader.ReadString(), reader.ReadByte(), reader.ReadByte());
        if (reader.HasFailed)
        {
            return;
        }

        var token = _loop.StoppingToken;
        if (entry.Ip.Length > 0)
        {
            await _security.SetAsync(SecurityListKind.Ip, entry.Ip, entry.IpFlag.ToString(), token);
        }

        if (entry.Mac.Length > 0)
        {
            await _security.SetAsync(SecurityListKind.Mac, entry.Mac, entry.MacFlag.ToString(), token);
        }

        if (entry.Hdid.Length > 0)
        {
            await _security.SetAsync(SecurityListKind.HardDisk, entry.Hdid, entry.HdidFlag.ToString(), token);
        }

        if (entry.Login.Length > 0)
        {
            await _security.SetAsync(SecurityListKind.AccountLock, entry.Login, entry.LoginFlag.ToString(), token);
        }

        if (entry.Name.Length > 0)
        {
            await _security.SetAsync(SecurityListKind.Captcha, entry.Name, entry.CaptchaFlag.ToString(), token);
            await _security.SetAsync(SecurityListKind.Warn, entry.Name, entry.WarnFlag.ToString(), token);
        }
    }

    private Task HandlePlayerMsg(PacketReader reader)
    {
        var playerIndex = reader.ReadInt32();
        var message = reader.ReadString();
        if (_sessions[playerIndex] is { IsPlaying: true, CurrentCharacter: > 0 } session)
        {
            PlayerMessageReceived?.Invoke(session, message);
        }

        return Task.CompletedTask;
    }

    private Task HandleRedeemItem(PacketReader reader)
    {
        var playerIndex = reader.ReadInt32();
        var itemNum = reader.ReadInt32();
        var amount = reader.ReadInt32();
        if (!reader.HasFailed && _sessions[playerIndex] is { IsPlaying: true, CurrentCharacter: > 0 } session)
        {
            RedeemItemReceived?.Invoke(session, itemNum, amount);
        }

        return Task.CompletedTask;
    }

    private async Task HandleAddName(PacketReader reader)
    {
        var name = reader.ReadString();
        if (!reader.HasFailed && name.Trim().Length > 0)
        {
            await _names.AddAsync(name, _loop.StoppingToken);
        }
    }

    private Task HandlePing(PacketReader reader)
    {
        LastPingMs = _pingSentAt > 0 ? GameLoop.Now - _pingSentAt : -1;
        return Task.CompletedTask;
    }
}

/// <summary>One entry of the network-wide online list.</summary>
public sealed class NetworkPlayer
{
    public string LoginName { get; private set; } = string.Empty;
    public string CharacterName { get; private set; } = string.Empty;
    public byte ServerNum { get; private set; }

    /// <summary>VB6 marks empty entries with a single space.</summary>
    public bool IsEmpty => LoginName.Trim().Length == 0;

    public void Set(string login, string characterName, byte serverNum)
    {
        LoginName = login;
        CharacterName = characterName;
        ServerNum = serverNum;
    }

    public void Clear() => Set(string.Empty, string.Empty, 0);
}

/// <summary>A security-list update shared with the other servers (VB6 <c>mSendSecurityFile</c>).</summary>
public sealed record SecurityRelay(
    string Ip, byte IpFlag,
    string Mac, byte MacFlag,
    string Hdid, byte HdidFlag,
    string Login, byte LoginFlag,
    string Name, byte CaptchaFlag, byte WarnFlag);
