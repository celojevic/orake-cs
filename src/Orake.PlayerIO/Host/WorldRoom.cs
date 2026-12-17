using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Orake.GameServer;
using Orake.PlayerIO.Storage;
using Orake.Storage.LegacyFiles;
using PlayerIO.GameLibrary;

namespace Orake.PlayerIO.Host;

/// <summary>
/// The game world as a Player.IO room: everyone plays in the one room of this type (the client joins room id
/// <see cref="WorldRoomOptions.RoomId"/>). The room runs the .NET game server's code; Player.IO delivers joins,
/// messages and timer ticks, one at a time, and BigDB holds what players change.
/// </summary>
[RoomType(WorldRoomOptions.RoomType)]
public sealed class WorldRoom : Game<WorldPlayer>
{
    private readonly object _sync = new();
    private readonly RoomScheduler _scheduler = new();
    private readonly RoomStats _stats = new();
    private readonly List<WorldPlayer> _waiting = new();
    private readonly System.Diagnostics.Stopwatch _uptime = System.Diagnostics.Stopwatch.StartNew();
    private long _nextIdleCheckMs;
    private RoomLog _log = new(null);
    private ILogger _logger = null!;
    private WorldServices? _services;
    private BigDbFileSystem? _files;
    private readonly OpsDoor _ops = new();
    private bool _ready;

    public override void GameStarted()
    {
        PreloadPlayerObjects = false;
        _log = new RoomLog(PlayerIO.ErrorLog);
        _logger = _log.CreateLogger("Orake.PlayerIO.WorldRoom");
        OnRoom(() => Start().ContinueWith(started =>
        {
            if (started.Exception is { } error)
            {
                _logger.LogCritical(error, "The world failed to start");
            }
        }));
        AddTimer(() => OnRoom(Tick), (int)GameLoop.TickInterval.TotalMilliseconds);
    }

    public override void GameClosed()
    {
        OnRoom(() =>
        {
            _logger.LogInformation("Room closing");
            _scheduler.Close(); // saves waiting to be tried again are tried now
            _services?.GameLoop.Stop();
        });
    }

    /// <summary>
    /// Nothing happens until the client says <see cref="WorldPlayer.JoinMessage"/>: by then it listens for messages,
    /// so the server's first packets aren't lost. Operator tools never join the game.
    /// </summary>
    public override void UserJoined(WorldPlayer player) =>
        OnRoom(() => player.Idle.Overdue(_uptime.ElapsedMilliseconds, joined: false, loggedIn: false)); // its time starts

    private void Join(WorldPlayer player)
    {
        if (player.Joined || player.JoinData.ContainsKey("ops"))
        {
            return;
        }

        player.Joined = true;
        if (_ready)
        {
            Connect(player);
        }
        else
        {
            _waiting.Add(player);
        }
    }

    public override void UserLeft(WorldPlayer player) => OnRoom(() =>
    {
        player.HasLeft = true;
        _waiting.Remove(player);
        if (player.Session is { } session && _services is { } services)
        {
            services.ClientListener.Close(session);
        }
    });

    public override void GotMessage(WorldPlayer player, Message message) => OnRoom(() =>
    {
        switch (message.Type)
        {
            case WorldPlayer.JoinMessage:
                Join(player);
                break;
            case WorldPlayer.StreamMessage:
                var data = RoomMessages.StreamData(message.Count > 0 ? message[0] : null);
                if (data is null)
                {
                    _logger.LogWarning("Dropping {User}: a game message without data", player.ConnectUserId);
                    player.Disconnect();
                    break;
                }

                _stats.Received(data.Length);
                Receive(player, data);
                break;
            case "ops":
                Operate(player, message);
                break;
        }
    });

    /// <summary>Runs one room event: one thread at a time, then the work the game posted.</summary>
    private void OnRoom(Action action)
    {
        lock (_sync)
        {
            var started = RoomStats.Now;
            try
            {
                action();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unhandled error in a room event");
            }

            _services?.GameLoop.Drain();
            _services?.PendingSaves.NotifyIfIdle();
            FlushNow();
            _stats.Event(RoomStats.Elapsed(started));
        }
    }

    /// <summary>
    /// What the event queued for the players leaves now, not at the next tick, as far as each player's allowance for
    /// this tick goes (see <see cref="PacedOutput"/>).
    /// </summary>
    private void FlushNow()
    {
        try
        {
            foreach (var player in Players)
            {
                if (player.Transport is { HasPending: true } transport)
                {
                    transport.FlushNow();
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unhandled error sending after a room event");
        }
    }

    private void Tick()
    {
        var started = RoomStats.Now;
        _scheduler.BeginEvent();
        _scheduler.ResumeWaiting();
        foreach (var player in Players)
        {
            if (player.Transport is { } transport)
            {
                _stats.Backlog(transport.PendingBytes);
                transport.Flush();
            }
        }

        if (_ready)
        {
            _services!.GameLoop.RunTick();
        }

        DropIdle();

        _stats.Tick(started, RoomStats.Elapsed(started));
    }

    /// <summary>About once a second: disconnects the connections that sat here too long without becoming players.</summary>
    private void DropIdle()
    {
        var now = _uptime.ElapsedMilliseconds;
        if (now < _nextIdleCheckMs)
        {
            return;
        }

        _nextIdleCheckMs = now + 1000;
        List<WorldPlayer>? idle = null;
        foreach (var player in Players)
        {
            if (!player.HasLeft && player.Idle.Overdue(now, player.Joined, player.Session?.IsLoggedIn == true) is { } reason)
            {
                _logger.LogWarning("Dropping {User}: {Reason}", player.ConnectUserId, reason);
                (idle ??= new List<WorldPlayer>()).Add(player);
            }
        }

        if (idle is not null)
        {
            foreach (var player in idle)
            {
                player.Disconnect();
            }
        }
    }

    private async Task Start()
    {
        var started = GameLoop.Now;
        var content = new ContentArchive(ContentArchiveData.Bytes());
        var db = new BigDbStore(PlayerIO.BigDB, OnRoom, _log.CreateLogger("Orake.PlayerIO.BigDbFileSystem"));
        _files = new BigDbFileSystem(db, content, _scheduler);
        _ops.KeyLoaded(await LoadOpsKeyAsync());
        RunHeldOps();
        await _files.LoadIndexAsync();
        _logger.LogInformation("{Content} content files, {Stored} files in BigDB", content.Count, _files.StoredCount);

        var options = Options.Create(new GameServerOptions { ServerNumber = 1, MaxPlayers = WorldRoomOptions.MaxPlayers });
        var services = new WorldServices(options, _log, new LegacyFileLayout(string.Empty, _files), StopWorld);
        _services = services;
        var token = services.GameLoop.StoppingToken;
        await services.GameContentLoader.StartAsync(token);
        await services.GameWorldLoader.StartAsync(token);
        services.GameLoop.Start(services.Tickers);
        await services.FeatureRegistrar.StartAsync(token);

        _ready = true;
        _logger.LogInformation("World ready in {Elapsed} ms", GameLoop.Now - started);
        foreach (var player in _waiting.ToList())
        {
            Connect(player);
        }

        _waiting.Clear();
    }

    /// <summary>
    /// A shutdown can't close a Player.IO room; it disconnects everyone (saving them), and the room closes once
    /// it is empty.
    /// </summary>
    private void StopWorld()
    {
        _logger.LogWarning("Shutdown: disconnecting all players");
        foreach (var session in _services!.ClientSessions.All.ToList())
        {
            _services.ClientListener.Close(session);
        }
    }

    private void Connect(WorldPlayer player)
    {
        var services = _services!;
        services.GameLoop.Run(async () =>
        {
            player.Transport = new RoomTransport(player, _stats);
            var session = await services.ClientListener.ConnectAsync(player.Transport);
            if (session is null)
            {
                return;
            }

            if (player.HasLeft)
            {
                services.ClientListener.Close(session);
                return;
            }

            // What the client sent while the session was being opened is handled now.
            player.Session = session;
            Deliver(player);
        });
    }

    private void Receive(WorldPlayer player, byte[] data)
    {
        try
        {
            player.Inbox.Append(data);
        }
        catch (InvalidDataException ex)
        {
            Drop(player, ex);
            return;
        }

        Deliver(player);
    }

    /// <summary>Hands the packets that have arrived to the player's session, if it is open.</summary>
    private void Deliver(WorldPlayer player)
    {
        try
        {
            while (player.Inbox.TryRead(out var payload))
            {
                Dispatch(player.Inbox.Session!, payload);
            }
        }
        catch (InvalidDataException ex)
        {
            Drop(player, ex);
        }
    }

    private void Drop(WorldPlayer player, InvalidDataException reason)
    {
        _logger.LogWarning("Dropping {User}: {Reason}", player.ConnectUserId, reason.Message);
        player.Disconnect();
    }

    private void Dispatch(GameServer.Networking.ClientSession session, byte[] payload)
    {
        var services = _services!;
        services.GameLoop.Run(() => services.ClientListener.ReceiveAsync(session, payload));
    }

    // ----- Operator messages: "ops", key, command, arguments. The key is the Config/ops object's "key" in BigDB. -----

    private void Operate(WorldPlayer player, Message message)
    {
        var args = new object?[message.Count];
        for (var i = 0; i < args.Length; i++)
        {
            args[i] = message[(uint)i];
        }

        Operate(player, OpsRequest.Parse(args));
    }

    /// <summary>The operator requests that came before the room knew its key: run now, or refused, as the key says.</summary>
    private void RunHeldOps()
    {
        foreach (var player in Players.Where(p => p.HeldOps.Count > 0 && !p.HasLeft).ToList())
        {
            var held = player.HeldOps.ToArray();
            player.HeldOps.Clear();
            foreach (var request in held)
            {
                if (!Operate(player, request))
                {
                    break;
                }
            }
        }
    }

    /// <returns>False when the request was refused and its sender disconnected.</returns>
    private bool Operate(WorldPlayer player, OpsRequest? request)
    {
        var admit = _ops.Admit(request, player.HeldOps);
        if (admit == OpsDoor.Hold)
        {
            return true;
        }

        if (admit != OpsDoor.Run || request is null)
        {
            _logger.LogWarning("Refused operator message from {User}", player.ConnectUserId);
            player.Disconnect();
            return false;
        }

        player.Idle.OperatorKeyAccepted();
        var command = request.Command;
        switch (command)
        {
            case "log":
                player.Send("ops", command, string.Join("\n", _log.Tail(request.Lines)));
                break;
            case "put":
                {
                    var path = request.Path;
                    var data = request.Data;
                    if (_files is null)
                    {
                        player.Send("ops", command, path, "not ready");
                        break;
                    }

                    _files.WriteAllBytesAsync(path, data).ContinueWith(done =>
                        player.Send("ops", command, path, done.Exception?.Message ?? "ok"));
                    break;
                }

            case "register":
                // After importing an account's files: claim its characters' names, as creating them would have.
                Register(player, request.Name);
                break;
            case "delete-account":
                DeleteAccount(player, request.Name);
                break;
            case "stats":
                {
                    var playing = _services?.ClientSessions.Playing.ToList() ?? [];
                    player.Send("ops", command, _stats.Report(_services?.ClientSessions.Count ?? 0, playing.Count, playing.Select(p => p.Map).Distinct().Count()));
                    break;
                }

            case "warp":
                {
                    // warp <character> <map> <x> <y>: for the stress test, which spreads its bots over many maps.
                    var name = request.Name;
                    var session = _services?.ClientSessions.Playing.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
                    if (session is null)
                    {
                        player.Send("ops", command, name, "not playing");
                        break;
                    }

                    _services!.WorldFeature.Warp(session, request.Map, request.X, request.Y);
                    player.Send("ops", command, name, $"on map {session.Map}");
                    break;
                }

            case "status":
                player.Send("ops", command, $"ready={_ready} players={_services?.ClientSessions.Count ?? 0} stored={_files?.StoredCount ?? 0} saves={_services?.PendingSaves.Count ?? 0}");
                break;
            default:
                player.Send("ops", command, "unknown command");
                break;
        }

        return true;
    }

    private void DeleteAccount(WorldPlayer player, string login)
    {
        if (_services is not { } services || _files is null)
        {
            player.Send("ops", "delete-account", login, "not ready");
            return;
        }

        // A playing account's next save would bring it back.
        if (services.ClientSessions.All.Any(s => string.Equals(s.Login.Trim(), login.Trim(), StringComparison.OrdinalIgnoreCase)))
        {
            player.Send("ops", "delete-account", login, "online");
            return;
        }

        var layout = new LegacyFileLayout(string.Empty, _files);
        var deletion = LegacyAccountDeletion.DeleteAsync(layout, services.AccountStore, services.CharacterNameRegistry, login);
        deletion.ContinueWith(done =>
            player.Send("ops", "delete-account", login, done.Exception is { } failed ? (failed.InnerException ?? failed).Message : deletion.Result ? "ok" : "no such account"));
    }

    private void Register(WorldPlayer player, string login)
    {
        if (_services is not { } services)
        {
            player.Send("ops", "register", login, "not ready");
            return;
        }

        RegisterAsync().ContinueWith(done => player.Send("ops", "register", login, done.Exception?.Message ?? "ok"));

        async Task RegisterAsync()
        {
            var account = await services.AccountStore.LoadAsync(login) ?? throw new InvalidOperationException("No such account.");
            foreach (var character in account.Characters.Skip(1))
            {
                var name = Orake.Common.Text.VbString.TrimToNull(character.Name);
                if (name.Length > 0 && !await services.CharacterNameRegistry.IsTakenAsync(name))
                {
                    await services.CharacterNameRegistry.AddAsync(name);
                }
            }
        }
    }

    /// <summary>
    /// Reads the operator key. The first time there is none, the room makes one, stores it in BigDB and writes it to
    /// the game's error log on the dashboard, where only the game's owner can read it.
    /// </summary>
    private Task<string?> LoadOpsKeyAsync()
    {
        var result = new TaskCompletionSource<string?>();
        PlayerIO.BigDB.LoadOrCreate(
            "Config",
            "ops",
            o => OnRoom(() =>
            {
                var key = o.GetString("key", string.Empty);
                if (key.Length > 0)
                {
                    result.TrySetResult(key);
                    return;
                }

                key = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");
                o.Set("key", key);
                o.Save(
                    () => OnRoom(() =>
                    {
                        PlayerIO.ErrorLog.WriteError("Orake world: new operator key " + key + " (kept in BigDB Config/ops)");
                        result.TrySetResult(key);
                    }),
                    e => OnRoom(() =>
                    {
                        _logger.LogWarning("Could not store an operator key: {Error}", e.Message);
                        result.TrySetResult(null);
                    }));
            }),
            e => OnRoom(() =>
            {
                _logger.LogWarning("No operator key: {Error}", e.Message);
                result.TrySetResult(null);
            }));
        return result.Task;
    }
}

public static class WorldRoomOptions
{
    public const string RoomType = "World";

    public const string RoomId = "world";

    /// <summary>Player.IO's shared servers hold up to 45 players in a room.</summary>
    public const int MaxPlayers = 45;

    /// <summary>Slots of redeem codes, as the main server's default.</summary>
    public const int RedeemCodeCapacity = 3000;
}
