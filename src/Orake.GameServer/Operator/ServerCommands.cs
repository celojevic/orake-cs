using System.Globalization;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Orake.Common.Auth;
using Orake.Common.Game;
using Orake.Common.Protocol;
using Orake.Common.Storage;
using Orake.Common.Text;
using Orake.GameServer.Content;
using Orake.GameServer.Networking;
using Orake.GameServer.World;

namespace Orake.GameServer.Operator;

/// <summary>
/// The operator commands that replace the VB6 server form (<c>frmServer</c>) and its account editor
/// (<c>frmAccountEditorPlus</c>) and highscores window. Commands are parsed on the caller's thread and run on the game
/// loop; the result is the text to show. Players are named by character name or by slot (<c>#3</c>).
/// </summary>
public sealed class ServerCommands
{
    private const int MaxItemAmount = 2_000_000_000;
    private const int MaxBlessMinutes = 1440;

    private readonly string[] AccessNames = ["Normal", "Mod", "Mapper", "Developer", "Admin"];

    private readonly WarnBotService _warnBot;
    private readonly GameLoop _loop;
    private readonly ClientSessions _sessions;
    private readonly ClientListener _clients;
    private readonly ClientPacketRouter _router;
    private readonly MainServerLink _mainServer;
    private readonly GameContent _content;
    private readonly GameWorld _world;
    private readonly GamePackets _packets;
    private readonly PlayerPersistence _persistence;
    private readonly AutoSaveService _autoSave;
    private readonly MarketService _market;
    private readonly NpcService _npcs;
    private readonly DeathmatchService _deathmatch;
    private readonly HighscoreService _highscores;
    private readonly ShutdownCountdown _shutdown;
    private readonly LoopStats _loopStats;
    private readonly LogSwitches _logs;
    private readonly IAccountStore _accounts;
    private readonly IAuthenticator _auth;
    private readonly ISecurityList _security;
    private readonly IMuteList _mutes;
    private readonly IBlockedIpList _blockedIps;
    private readonly IHighscoreStore _highscoreStore;
    private readonly IGameContentStores _contentStores;
    private readonly IHostApplicationLifetime _lifetime;
    private readonly GameServerOptions _options;
    private readonly ILogger _adminLog;

    public ServerCommands(
        GameLoop loop,
        ClientSessions sessions,
        ClientListener clients,
        ClientPacketRouter router,
        MainServerLink mainServer,
        GameContent content,
        GameWorld world,
        GamePackets packets,
        PlayerPersistence persistence,
        AutoSaveService autoSave,
        MarketService market,
        NpcService npcs,
        DeathmatchService deathmatch,
        HighscoreService highscores,
        ShutdownCountdown shutdown,
        LoopStats loopStats,
        LogSwitches logs,
        WarnBotService warnBot,
        IAccountStore accounts,
        IAuthenticator auth,
        ISecurityList security,
        IMuteList mutes,
        IBlockedIpList blockedIps,
        IHighscoreStore highscoreStore,
        IGameContentStores contentStores,
        IHostApplicationLifetime lifetime,
        IOptions<GameServerOptions> options,
        ILoggerFactory loggers)
    {
        _loop = loop;
        _warnBot = warnBot;
        _sessions = sessions;
        _clients = clients;
        _router = router;
        _mainServer = mainServer;
        _content = content;
        _world = world;
        _packets = packets;
        _persistence = persistence;
        _autoSave = autoSave;
        _market = market;
        _npcs = npcs;
        _deathmatch = deathmatch;
        _highscores = highscores;
        _shutdown = shutdown;
        _loopStats = loopStats;
        _logs = logs;
        _accounts = accounts;
        _auth = auth;
        _security = security;
        _mutes = mutes;
        _blockedIps = blockedIps;
        _highscoreStore = highscoreStore;
        _contentStores = contentStores;
        _lifetime = lifetime;
        _options = options.Value;
        _adminLog = loggers.CreateLogger("Orake.AdminLog");
    }

    public static IReadOnlyList<string> Help { get; } =
    [
        "status                               server summary",
        "players                              list connections (slot, login, character, map, IP, access)",
        "say <message>                        global message to everyone in game",
        "kick <player> [reason]               kick with a message",
        "disconnect <player>                  close the connection without a message",
        "captcha <player>                     send the captcha check",
        "botcheck <player>                    anti-bot challenge: chat is blocked until they type the code",
        "ban <player> [reason]                ban IP and account",
        "permban <player> [reason]            ban IP, MAC, hard disk and account",
        "access <player> <0-4>                set access (0 normal, 1 mod, 2 mapper, 3 developer, 4 admin)",
        "member <player> month|year           give membership",
        "mute <player> [reason] | unmute <player>",
        "bless1 <minutes>|off, bless2 <minutes>|off, bless   world blessings (1-1440 minutes)",
        "maintenance [on|off]                 only MaintenanceAllowedIps may connect while on",
        "shutdown [seconds] | shutdown cancel warn, kick, save and stop (default 30 seconds)",
        "save                                 save everyone online and the market",
        "updateall                            bump every content revision so clients re-download content",
        "blockip <ip> | unblockip <ip> | blockedips",
        "network | netremove <login>          main server online list / remove a stuck entry",
        "account <login> [show]               view an account",
        "account <login> inv <char> | bank <tab>",
        "account <login> access <0-4> | member on <m/d/yyyy>|month|year|off | freeze on|off | password <new>",
        "account <login> setinv <char> <slot> <item> <amount> | setbank <tab> <slot> <item> <amount>",
        "account <login> char <char> sprite <n> | pk <0|1> | pos <map> <x> <y>   (offline accounts only)",
        "highscores <column> [count] | highscores update",
        "logs [events|inventory|respond] [on|off]",
        "time                                 game clock",
        "cps                                  game loop speed",
        "deathmatch [force]                   launch a deathmatch (force: one player per team is enough)",
        "quit                                 stop the server at once (players are saved)",
    ];

    /// <summary>Runs one command line and returns the lines to show.</summary>
    public async Task<IReadOnlyList<string>> ExecuteAsync(string line, CancellationToken cancellationToken = default)
    {
        // Piped input can start with a byte-order mark.
        var text = line.TrimStart('﻿').Trim();
        if (text.Length == 0)
        {
            return [];
        }

        var space = text.IndexOf(' ');
        var command = (space < 0 ? text : text[..space]).ToLowerInvariant();
        var rest = space < 0 ? string.Empty : text[(space + 1)..].Trim();
        var args = rest.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        try
        {
            return command switch
            {
                "help" or "?" => Help,
                "status" => await StatusAsync(),
                "players" => await PlayersAsync(),
                "say" => await SayAsync(rest),
                "kick" => await KickAsync(args, rest),
                "disconnect" => await DisconnectAsync(args),
                "captcha" => await CaptchaAsync(args),
                "botcheck" => await BotCheckAsync(args),
                "ban" => await BanAsync(args, rest, permanent: false),
                "permban" => await BanAsync(args, rest, permanent: true),
                "access" => await AccessAsync(args),
                "member" => await MemberAsync(args),
                "mute" => await MuteAsync(args, rest),
                "unmute" => await UnmuteAsync(args),
                "bless" => await BlessStatusAsync(),
                "bless1" => await BlessAsync(1, args),
                "bless2" => await BlessAsync(2, args),
                "maintenance" => await MaintenanceAsync(args),
                "shutdown" => await ShutdownAsync(args),
                "save" => await SaveAsync(),
                "updateall" => await UpdateAllAsync(cancellationToken),
                "blockip" => await BlockIpAsync(args, cancellationToken),
                "unblockip" => await UnblockIpAsync(args, cancellationToken),
                "blockedips" => await _blockedIps.ListAsync(cancellationToken) is { Count: > 0 } blocked ? blocked : ["No blocked IPs."],
                "network" => await NetworkAsync(),
                "netremove" => await NetRemoveAsync(args),
                "account" => await AccountAsync(args, cancellationToken),
                "highscores" => await HighscoresAsync(args, cancellationToken),
                "logs" => Logs(args),
                "time" => await TimeAsync(),
                "cps" => await _loop.InvokeAsync<IReadOnlyList<string>>(() =>
                    [$"CPS: {_loopStats.TicksPerSecond} ticks/s (40 when healthy), slowest tick gap {_loopStats.SlowestGapMs} ms"]),
                "deathmatch" => await DeathmatchAsync(args),
                "quit" or "exit" => Quit(),
                _ => ["Unknown command. Type 'help'."],
            };
        }
        catch (CommandException ex)
        {
            return [ex.Message];
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Server
    // ---------------------------------------------------------------------------------------------

    private Task<IReadOnlyList<string>> StatusAsync() => _loop.InvokeAsync<IReadOnlyList<string>>(() =>
    [
        $"Server #{_options.ServerNumber}: {_sessions.Count} connected, {_sessions.Playing.Count()} playing" +
            (_options.MaintenanceMode ? ", maintenance mode" : string.Empty) +
            (_shutdown.IsRunning ? $", shutting down in {_shutdown.SecondsLeft} s" : string.Empty),
        $"Main server: {(_mainServer.IsConnected ? $"connected (slot {_mainServer.ServerIndex}, ping {_mainServer.LastPingMs} ms)" : "not connected")}, " +
            $"{_mainServer.Online.Count(p => !p.IsEmpty)} online network-wide",
        $"Content: {_content.Summary()}",
        $"Client packets ported: {_router.Handled.Count} of {Enum.GetValues(typeof(ClientPacket)).Length}",
    ]);

    private Task<IReadOnlyList<string>> PlayersAsync() => _loop.InvokeAsync<IReadOnlyList<string>>(() =>
    {
        var lines = _sessions.All.Select(s =>
        {
            var who = s.IsLoggedIn ? s.Login : "(not logged in)";
            var where = s.IsPlaying && s.Character is { } c ? $" | {s.Name} | map {c.Map} ({c.X}, {c.Y})" : string.Empty;
            return $"[{s.Slot:000}] {who}{where} | {s.Connection.RemoteIp} | access {s.Access}";
        }).ToList();
        lines.Add($"{_sessions.Count} connected, {_sessions.Playing.Count()} playing");
        return lines;
    });

    /// <summary>VB6 <c>txtChat_KeyPress</c>.</summary>
    private async Task<IReadOnlyList<string>> SayAsync(string message)
    {
        if (message.Length == 0)
        {
            throw new CommandException("Usage: say <message>");
        }

        await _loop.InvokeAsync(() =>
        {
            _packets.GlobalMsg(message, ChatColor.White);
            return true;
        });
        return [$"Sent: {message}"];
    }

    private Task<IReadOnlyList<string>> MaintenanceAsync(string[] args) => _loop.InvokeAsync<IReadOnlyList<string>>(() =>
    {
        if (args.Length > 0)
        {
            _options.MaintenanceMode = ParseOnOff(args[0]);
        }

        return [$"Maintenance mode is {(_options.MaintenanceMode ? "on" : "off")}."];
    });

    /// <summary>VB6 <c>cmdShutDown_Click</c> (a toggle there).</summary>
    private Task<IReadOnlyList<string>> ShutdownAsync(string[] args)
    {
        var cancel = args.Length > 0 && args[0].Equals("cancel", StringComparison.OrdinalIgnoreCase);
        var seconds = !cancel && args.Length > 0 ? ParseNumber(args[0], 1, 3600, "seconds") : ShutdownCountdown.DefaultSeconds;
        return _loop.InvokeAsync<IReadOnlyList<string>>(() =>
        {
            if (cancel)
            {
                if (!_shutdown.IsRunning)
                {
                    return ["The server is not shutting down."];
                }

                _shutdown.Cancel();
                return ["Shutdown canceled."];
            }

            if (_shutdown.IsRunning)
            {
                return [$"Already shutting down ({_shutdown.SecondsLeft} s left). Use 'shutdown cancel' to stop it."];
            }

            _shutdown.Start(seconds);
            return [$"Shutting down in {seconds} seconds."];
        });
    }

    private async Task<IReadOnlyList<string>> SaveAsync()
    {
        var count = await _loop.InvokeAsync(() =>
        {
            _autoSave.SaveAll();
            _market.Save();
            return _sessions.All.Count(s => s.IsLoggedIn);
        });
        return [$"Saved {count} account(s) and the market."];
    }

    /// <summary>VB6 <c>cmdUpdateAll_Click</c>: every revision goes up by one (wrapping to 1 at 32767).</summary>
    private async Task<IReadOnlyList<string>> UpdateAllAsync(CancellationToken cancellationToken)
    {
        var revisions = await _loop.InvokeAsync(() =>
        {
            var current = _world.DataRevisions;
            for (var i = 1; i < current.Length; i++)
            {
                current[i] = current[i] >= short.MaxValue ? (short)1 : (short)(current[i] + 1);
            }

            return (short[])current.Clone();
        });
        await _contentStores.SaveDataRevisionsAsync(revisions, cancellationToken);
        return [$"Content revisions: {string.Join(", ", revisions.Skip(1))}"];
    }

    private Task<IReadOnlyList<string>> TimeAsync() => _loop.InvokeAsync<IReadOnlyList<string>>(() =>
        [$"Game time: ({(_npcs.DayTime ? "Day" : "Night")}) {_world.Hour:00}:{_world.Minute:00}"]);

    private IReadOnlyList<string> Quit()
    {
        _lifetime.StopApplication();
        return ["Stopping."];
    }

    private IReadOnlyList<string> Logs(string[] args)
    {
        if (args.Length >= 2)
        {
            var on = ParseOnOff(args[1]);
            switch (args[0].ToLowerInvariant())
            {
                case "events":
                    _logs.EventLogs = on;
                    break;
                case "inventory":
                    _logs.InventoryLogs = on;
                    break;
                case "respond":
                    _logs.RespondLog = on;
                    break;
                default:
                    throw new CommandException("Usage: logs [events|inventory|respond] [on|off]");
            }
        }
        else if (args.Length == 1)
        {
            throw new CommandException("Usage: logs [events|inventory|respond] [on|off]");
        }

        return
        [
            $"events: {OnOff(_logs.EventLogs)} ({LogSwitches.EventLogCategory})",
            $"inventory: {OnOff(_logs.InventoryLogs)} ({LogSwitches.PlayerLogCategory}, {LogSwitches.MarketLogCategory})",
            $"respond: {OnOff(_logs.RespondLog)} (Debug level of {LogSwitches.RespondLogCategory})",
        ];
    }

    private Task<IReadOnlyList<string>> DeathmatchAsync(string[] args)
    {
        var force = args.Length > 0 && args[0].Equals("force", StringComparison.OrdinalIgnoreCase);
        return _loop.InvokeAsync<IReadOnlyList<string>>(() =>
        {
            if (_deathmatch.CurrentMatchSeconds > 0)
            {
                return [$"A match is already running ({_deathmatch.CurrentMatchSeconds} s left)."];
            }

            _deathmatch.LaunchMatch(force);
            return _deathmatch.CurrentMatchSeconds > 0
                ? ["The match has started."]
                : [force
                    ? "The match did not start: each team needs a player, playing the same game type."
                    : "The match did not start: each team needs three players, playing the same game type ('deathmatch force' starts with one each)."];
        });
    }

    // ---------------------------------------------------------------------------------------------
    // World blessings (VB6 chkBless1_Click / chkBless2_Click)
    // ---------------------------------------------------------------------------------------------

    private Task<IReadOnlyList<string>> BlessAsync(int blessing, string[] args)
    {
        if (args.Length != 1)
        {
            throw new CommandException($"Usage: bless{blessing} <minutes 1-{MaxBlessMinutes}>|off");
        }

        var off = args[0].Equals("off", StringComparison.OrdinalIgnoreCase);
        var minutes = off ? 0 : ParseNumber(args[0], 1, MaxBlessMinutes, "minutes");
        return _loop.InvokeAsync<IReadOnlyList<string>>(() =>
        {
            if (blessing == 1)
            {
                _world.WorldBless = !off;
                _world.Bless1Seconds = minutes * 60;
            }
            else
            {
                _world.WorldBless2 = !off;
                _world.Bless2Seconds = minutes * 60;
            }

            // VB6 sent nothing when a blessing was switched off, so clients kept showing its timer.
            _packets.WorldBless();
            if (off)
            {
                return [$"World Blessing {blessing} is off."];
            }

            _packets.GlobalMsg(blessing switch
            {
                1 when _options.PvP => "The World's Blessing 1 (+10% exp bonus) has begun!",
                1 => "The World's Blessing 1 (+30% exp bonus) has begun!",
                _ => "The World's Blessing 2 (+50% exp bonus) has begun!",
            }, ChatColor.Yellow);
            return [$"World Blessing {blessing} is on for {minutes} minute(s)."];
        });
    }

    private Task<IReadOnlyList<string>> BlessStatusAsync() => _loop.InvokeAsync<IReadOnlyList<string>>(() =>
    [
        $"World Blessing 1: {(_world.WorldBless ? $"on, {Duration(_world.Bless1Seconds)} left" : "off")}",
        $"World Blessing 2: {(_world.WorldBless2 ? $"on, {Duration(_world.Bless2Seconds)} left" : "off")}",
    ]);

    // ---------------------------------------------------------------------------------------------
    // Players (VB6 player list pop-up menu)
    // ---------------------------------------------------------------------------------------------

    /// <summary>VB6 <c>mnuKickPlayer_Click</c>.</summary>
    private Task<IReadOnlyList<string>> KickAsync(string[] args, string rest)
    {
        var target = RequireTarget(args, "kick <player> [reason]");
        var reason = Remainder(rest, target);
        return _loop.InvokeAsync<IReadOnlyList<string>>(() =>
        {
            var session = FindPlaying(target);
            var name = session.Name;
            _clients.AlertMsg(session, reason.Length > 0
                ? $"You have been kicked from the server. Reason: {reason}"
                : "You have been kicked from the server.");
            return [$"Kicked {name}."];
        });
    }

    /// <summary>VB6 <c>mnuDisconnectPlayer_Click</c>: any connection, playing or not.</summary>
    private Task<IReadOnlyList<string>> DisconnectAsync(string[] args)
    {
        var target = RequireTarget(args, "disconnect <player>");
        return _loop.InvokeAsync<IReadOnlyList<string>>(() =>
        {
            var session = FindSession(target, mustPlay: false);
            _clients.Close(session);
            return [$"Disconnected slot {session.Slot}."];
        });
    }

    /// <summary>VB6 <c>mnuCaptcha_Click</c> (<c>SendCaptcha</c> = SCCC).</summary>
    private Task<IReadOnlyList<string>> CaptchaAsync(string[] args)
    {
        var target = RequireTarget(args, "captcha <player>");
        return _loop.InvokeAsync<IReadOnlyList<string>>(() =>
        {
            var session = FindPlaying(target);
            ClientSessions.SendTo(session, ClientSessions.Packet(ServerPacket.CCC, 4));
            return [$"Sent the captcha to {session.Name}."];
        });
    }

    /// <summary>The anti-bot challenge (VB6 <c>WarnPlayerBot</c>, which nothing in VB6 called).</summary>
    private Task<IReadOnlyList<string>> BotCheckAsync(string[] args)
    {
        var target = RequireTarget(args, "botcheck <player>");
        return _loop.InvokeAsync<IReadOnlyList<string>>(() =>
        {
            var session = FindPlaying(target);
            _warnBot.WarnBot(session);
            return [$"Sent the bot check to {session.Name} (code {session.WarnBotMessage.ToLowerInvariant()})."];
        });
    }

    /// <summary>VB6 <c>mnuBanPlayer_click</c> → <c>ServerBanIndex</c>.</summary>
    private async Task<IReadOnlyList<string>> BanAsync(string[] args, string rest, bool permanent)
    {
        var target = RequireTarget(args, $"{(permanent ? "permban" : "ban")} <player> [reason]");
        var reason = Remainder(rest, target);
        return await await _loop.InvokeAsync(async () =>
        {
            var session = FindPlaying(target);
            var account = session.Account!;
            var name = session.Name;
            var login = session.Login;
            var ip = session.Connection.RemoteIp;

            await _security.SetAsync(SecurityListKind.Ip, ip, "1");
            if (permanent)
            {
                await _security.SetAsync(SecurityListKind.Mac, account.MacAddress, "1");
                await _security.SetAsync(SecurityListKind.HardDisk, account.Hdid, "1");
            }

            await _security.SetAsync(SecurityListKind.AccountLock, login, "1");
            await _security.SetAsync(SecurityListKind.Captcha, name, "0");
            await _security.SetAsync(SecurityListKind.Warn, name, "0");
            var flag = permanent ? (byte)1 : (byte)0;
            _mainServer.SendSecurityEntry(new SecurityRelay(
                ip, 1, permanent ? account.MacAddress : string.Empty, flag, permanent ? account.Hdid : string.Empty, flag, login, 1, name, 0, 0));

            var banned = permanent ? "permanently banned" : "banned";
            var suffix = reason.Length > 0 ? $" Reason: {reason}" : string.Empty;
            AdminMsg($"{name} has been {banned} from Orake Classic!{suffix}", ChatColor.White);
            _adminLog.LogInformation("The server has {Banned} {Name}.{Reason}", banned, name, suffix);
            if (_sessions.IsCurrent(session))
            {
                _clients.AlertMsg(session, $"You have been {banned} from the server and can no longer play.{suffix}");
            }

            return (IReadOnlyList<string>)[$"{name} ({login}, {ip}) has been {banned}."];
        });
    }

    /// <summary>VB6 <c>mnuAdminPlayer_click</c>, <c>mnuDevPlayer_click</c>, ... and <c>mnuRemoveAdmin_click</c>.</summary>
    private Task<IReadOnlyList<string>> AccessAsync(string[] args)
    {
        if (args.Length != 2)
        {
            throw new CommandException("Usage: access <player> <0-4>");
        }

        var access = (byte)ParseNumber(args[1], 0, 4, "access");
        return _loop.InvokeAsync<IReadOnlyList<string>>(() =>
        {
            var session = FindPlaying(args[0]);
            session.Account!.Access = access;
            _sessions.SendToMap(session.Map, _packets.PlayerData(session));
            if (access == 0)
            {
                _packets.PlayerMsg(session, "Your administrator access has been revoked.", ChatColor.BrightRed);
            }
            else
            {
                var granted = access switch { 4 => "administrator", 3 => "developer", 2 => "mapper", _ => "moderator" };
                _packets.PlayerMsg(session, $"You have been granted {granted} access.", ChatColor.BrightCyan);
            }

            _persistence.SaveAccount(session);
            _adminLog.LogInformation("The server set the access of {Name} to {Access}", session.Name, access);
            return [$"{session.Name} now has access {access} ({AccessNames[access]})."];
        });
    }

    /// <summary>VB6 <c>mnuMonthlyMemberPlayer_click</c> / <c>mnuYearlyMemberPlayer_click</c> (permanent was commented out).</summary>
    private Task<IReadOnlyList<string>> MemberAsync(string[] args)
    {
        var (days, label) = args.Length == 2 ? ParseMembershipLength(args[1]) : (0, string.Empty);
        if (days == 0)
        {
            throw new CommandException("Usage: member <player> month|year");
        }

        return _loop.InvokeAsync<IReadOnlyList<string>>(() =>
        {
            var session = FindPlaying(args[0]);
            var until = MembershipEnd(days);
            session.Account!.DateCount = VbString.ToFixed(until, GameConstants.NameLength);
            session.Account.IsMember = 1;
            _persistence.SaveAccount(session);
            _packets.PlayerMsg(session, $"You have been granted {label} of membership access.", ChatColor.BrightCyan);
            return [$"{session.Name} is a member until {until}."];
        });
    }

    /// <summary>VB6 <c>mnuMutePlayer_click</c>.</summary>
    private async Task<IReadOnlyList<string>> MuteAsync(string[] args, string rest)
    {
        var target = RequireTarget(args, "mute <player> [reason]");
        var reason = Remainder(rest, target);
        var name = await _loop.InvokeAsync(() =>
        {
            var session = FindPlaying(target);
            _packets.PlayerMsg(session, reason.Length > 0
                ? $"You have been muted by the server. Reason: {reason}"
                : "You have been muted by the server.", ChatColor.BrightRed);
            return session.Name;
        });
        await _mutes.AddAsync(name);
        return [$"Muted {name}."];
    }

    /// <summary>VB6 <c>mnuUnmutePlayer_click</c>.</summary>
    private async Task<IReadOnlyList<string>> UnmuteAsync(string[] args)
    {
        var target = RequireTarget(args, "unmute <player>");
        var name = await _loop.InvokeAsync(() => FindPlaying(target).Name);
        await _mutes.RemoveAsync(name);
        await _loop.InvokeAsync(() =>
        {
            if (_sessions.Playing.FirstOrDefault(s => s.Name == name) is { } session)
            {
                _packets.PlayerMsg(session, "You have been unmuted by the server.", ChatColor.Yellow);
            }

            return true;
        });
        return [$"Unmuted {name}."];
    }

    // ---------------------------------------------------------------------------------------------
    // Blocked IPs (VB6 cmdBlockIP_Click / cmdRemoveBlockIp_Click)
    // ---------------------------------------------------------------------------------------------

    private async Task<IReadOnlyList<string>> BlockIpAsync(string[] args, CancellationToken cancellationToken)
    {
        if (args.Length != 1)
        {
            throw new CommandException("Usage: blockip <ip>");
        }

        var ip = args[0];
        await _blockedIps.AddAsync(ip, cancellationToken);
        var closed = await _loop.InvokeAsync(() =>
        {
            var matching = _sessions.All.Where(s => s.Connection.RemoteIp == ip).ToList();
            foreach (var session in matching)
            {
                _clients.Close(session);
            }

            return matching.Count;
        });
        _adminLog.LogInformation("The server blocked IP {Ip}", ip);
        return [$"Blocked {ip}; disconnected {closed} client(s)."];
    }

    private async Task<IReadOnlyList<string>> UnblockIpAsync(string[] args, CancellationToken cancellationToken)
    {
        if (args.Length != 1)
        {
            throw new CommandException("Usage: unblockip <ip>");
        }

        await _blockedIps.RemoveAsync(args[0], cancellationToken);
        _adminLog.LogInformation("The server unblocked IP {Ip}", args[0]);
        return [$"Unblocked {args[0]}."];
    }

    // ---------------------------------------------------------------------------------------------
    // Network online list (VB6 lstPlayerOn, cmdRemove_Click)
    // ---------------------------------------------------------------------------------------------

    private Task<IReadOnlyList<string>> NetworkAsync() => _loop.InvokeAsync<IReadOnlyList<string>>(() =>
    {
        var lines = new List<string>();
        for (var slot = 1; slot < _mainServer.Online.Length; slot++)
        {
            var entry = _mainServer.Online[slot];
            if (!entry.IsEmpty)
            {
                lines.Add($"[{slot}] Server: {entry.ServerNum} | Account: {entry.LoginName} ({entry.CharacterName})");
            }
        }

        lines.Add($"{lines.Count} online network-wide");
        return lines;
    });

    private Task<IReadOnlyList<string>> NetRemoveAsync(string[] args)
    {
        if (args.Length != 1)
        {
            throw new CommandException("Usage: netremove <login>");
        }

        return _loop.InvokeAsync<IReadOnlyList<string>>(() =>
        {
            if (_mainServer.FindAccountServer(args[0]) == 0)
            {
                return [$"{args[0]} is not on the online list."];
            }

            _mainServer.RemovePlayerOnline(args[0]);
            return [$"Removed {args[0]} from the online list."];
        });
    }

    // ---------------------------------------------------------------------------------------------
    // Highscores (VB6 frmHighscores)
    // ---------------------------------------------------------------------------------------------

    private async Task<IReadOnlyList<string>> HighscoresAsync(string[] args, CancellationToken cancellationToken)
    {
        if (args.Length == 0)
        {
            throw new CommandException("Usage: highscores <column> [count] | highscores update");
        }

        if (args.Length == 1 && args[0].Equals("update", StringComparison.OrdinalIgnoreCase))
        {
            var count = await _loop.InvokeAsync(() =>
            {
                var playing = _sessions.Playing.ToList();
                foreach (var session in playing)
                {
                    _highscores.Save(session);
                }

                return playing.Count;
            });
            return [$"Updated the highscores of {count} player(s) in game."];
        }

        // Column names can contain spaces ("Combat Level", "Total Stats").
        var top = 10;
        var columnWords = args;
        if (args.Length > 1 && int.TryParse(args[^1], out var wanted))
        {
            top = Math.Clamp(wanted, 1, 1000);
            columnWords = args.Take(args.Length - 1).ToArray();
        }

        var column = string.Join(" ", columnWords);
        var rows = await _highscoreStore.TopAsync(column, top, cancellationToken);
        if (rows is null)
        {
            return [$"There is no highscore column '{column}'."];
        }

        return rows.Count == 0 ? ["The highscore table is empty."] : rows.Select((row, i) => $"{i + 1}. {row.Name}: {row.Value}").ToList();
    }

    // ---------------------------------------------------------------------------------------------
    // Account editor (VB6 frmAccountEditorPlus / modEditor)
    // ---------------------------------------------------------------------------------------------

    private async Task<IReadOnlyList<string>> AccountAsync(string[] args, CancellationToken cancellationToken)
    {
        if (args.Length == 0)
        {
            throw new CommandException("Usage: account <login> [show|inv|bank|access|member|freeze|password|setinv|setbank|char] ...");
        }

        var login = args[0];
        var edit = ParseAccountEdit(args.Length > 1 ? args[1].ToLowerInvariant() : "show", args.Skip(2).ToArray());
        return await await _loop.InvokeAsync(() => EditAccountAsync(login, edit, cancellationToken));
    }

    private AccountEdit ParseAccountEdit(string action, string[] p)
    {
        switch (action)
        {
            case "show":
                return new AccountEdit(ctx => ShowAccount(ctx));

            case "inv" when p.Length == 1:
                var invChar = ParseNumber(p[0], 1, GameConstants.MaxPlayerCharacters, "character");
                return new AccountEdit(ctx => ListItems(ctx, ctx.Account.Characters[invChar].Inventory));

            case "bank" when p.Length == 1:
                var bankTab = ParseNumber(p[0], 1, GameConstants.MaxBankTabs, "tab");
                return new AccountEdit(ctx => ListItems(ctx, ctx.Banks!.Tabs[bankTab].Items)) { NeedsBanks = true };

            case "access" when p.Length == 1:
                var access = (byte)ParseNumber(p[0], 0, 4, "access");
                return new AccountEdit(ctx =>
                {
                    ctx.Account.Access = access;
                    ctx.Changed($"Access set to {access} ({AccessNames[access]}).");
                });

            case "member" when p.Length == 1:
                if (p[0].Equals("off", StringComparison.OrdinalIgnoreCase))
                {
                    return new AccountEdit(ctx =>
                    {
                        ctx.Account.IsMember = 0;
                        ctx.Changed("Membership removed.");
                    });
                }

                if (ParseMembershipLength(p[0]) is (> 0 and var days, _))
                {
                    return new AccountEdit(ctx => SetMember(ctx, MembershipEnd(days)));
                }

                throw new CommandException("Usage: account <login> member on <m/d/yyyy> | month | year | off");

            case "member" when p.Length == 2 && p[0].Equals("on", StringComparison.OrdinalIgnoreCase):
                if (!DateTime.TryParseExact(p[1], "M/d/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                {
                    throw new CommandException("The membership end date must be m/d/yyyy.");
                }

                return new AccountEdit(ctx => SetMember(ctx, date.ToString("M/d/yyyy", CultureInfo.InvariantCulture)));

            case "freeze" when p.Length == 1:
                var frozen = ParseOnOff(p[0]);
                return new AccountEdit(ctx =>
                {
                    ctx.Account.IsFrozen = frozen ? (byte)1 : (byte)0;
                    ctx.Changed(frozen ? "Account frozen." : "Account unfrozen.");
                });

            case "password" when p.Length == 1:
                var password = p[0];
                if (password.Length is < 3 or > GameConstants.NameLength)
                {
                    throw new CommandException($"The password must be 3-{GameConstants.NameLength} characters.");
                }

                return new AccountEdit(async ctx =>
                {
                    var result = await _auth.ChangePasswordAsync(ctx.Account, VbString.Trim(ctx.Account.Password), password);
                    if (result.Succeeded)
                    {
                        ctx.Changed("Password changed.");
                    }
                    else
                    {
                        ctx.Output.Add($"The login provider refused the change ({result.Status}).");
                    }
                });

            case "setinv" when p.Length == 4:
                var (character, slot, item, amount) = (
                    ParseNumber(p[0], 1, GameConstants.MaxPlayerCharacters, "character"),
                    ParseNumber(p[1], 1, GameConstants.MaxPlayerInventory, "slot"),
                    ParseNumber(p[2], 0, GameConstants.MaxItems, "item"),
                    ParseNumber(p[3], 0, MaxItemAmount, "amount"));
                return new AccountEdit(ctx =>
                {
                    var c = ctx.Account.Characters[character];
                    if (VbString.TrimToNull(c.Name).Length == 0)
                    {
                        ctx.Output.Add($"Character {character} does not exist.");
                        return;
                    }

                    SetItem(c.Inventory[slot], c.RandomInventory[slot], item, amount);
                    ctx.InventoryChanges.Add((character, slot));
                    ctx.Changed($"{VbString.TrimToNull(c.Name)} inventory slot {slot}: {ItemText(c.Inventory[slot])}");
                });

            case "setbank" when p.Length == 4:
                var (tab, bankSlot, bankItem, bankAmount) = (
                    ParseNumber(p[0], 1, GameConstants.MaxBankTabs, "tab"),
                    ParseNumber(p[1], 1, GameConstants.MaxBank, "slot"),
                    ParseNumber(p[2], 0, GameConstants.MaxItems, "item"),
                    ParseNumber(p[3], 0, MaxItemAmount, "amount"));
                return new AccountEdit(ctx =>
                {
                    var bank = ctx.Banks!.Tabs[tab];
                    SetItem(bank.Items[bankSlot], bank.RandomItems[bankSlot], bankItem, bankAmount);
                    ctx.BankTabsChanged.Add(tab);
                    ctx.Output.Add($"Bank tab {tab} slot {bankSlot}: {ItemText(bank.Items[bankSlot])}");
                }) { NeedsBanks = true };

            case "char" when p.Length >= 3:
                return ParseCharacterEdit(ParseNumber(p[0], 1, GameConstants.MaxPlayerCharacters, "character"), p[1].ToLowerInvariant(), p.Skip(2).ToArray());

            default:
                throw new CommandException($"Unknown or incomplete account command '{action}'. Type 'help'.");
        }
    }

    /// <summary>Basic character fields; only for offline accounts, since the world holds online characters' positions.</summary>
    private AccountEdit ParseCharacterEdit(int character, string field, string[] values)
    {
        Action<Character, List<string>> apply;
        switch (field)
        {
            case "sprite" when values.Length == 1:
                var sprite = ParseNumber(values[0], 0, int.MaxValue, "sprite");
                apply = (c, _) => c.Sprite = sprite;
                break;

            case "pk" when values.Length == 1:
                var pk = (byte)ParseNumber(values[0], 0, 1, "pk");
                apply = (c, _) => c.PK = pk;
                break;

            case "pos" when values.Length == 3:
                var map = ParseNumber(values[0], 1, GameConstants.MaxMaps, "map");
                var x = ParseNumber(values[1], 0, byte.MaxValue, "x");
                var y = ParseNumber(values[2], 0, byte.MaxValue, "y");
                apply = (c, output) =>
                {
                    var definition = _content.Maps[map];
                    if (x > definition.MaxX || y > definition.MaxY)
                    {
                        throw new CommandException($"Map {map} is {definition.MaxX + 1}x{definition.MaxY + 1} tiles.");
                    }

                    c.Map = map;
                    c.X = (byte)x;
                    c.Y = (byte)y;
                };
                break;

            default:
                throw new CommandException("Usage: account <login> char <char> sprite <n> | pk <0|1> | pos <map> <x> <y>");
        }

        return new AccountEdit(ctx =>
        {
            var c = ctx.Account.Characters[character];
            if (VbString.TrimToNull(c.Name).Length == 0)
            {
                ctx.Output.Add($"Character {character} does not exist.");
                return;
            }

            apply(c, ctx.Output);
            ctx.Changed($"Character {character}: {CharacterText(c)}");
        }) { OfflineOnly = true };
    }

    /// <summary>
    /// Online on this server: edits the live account on the loop and saves it (VB6 <c>SaveEditPlayer</c>). Offline:
    /// loads, edits and saves the stored account, and relays it like a save would. Accounts in game on another server
    /// are refused, since that server would overwrite the change.
    /// </summary>
    private async Task<IReadOnlyList<string>> EditAccountAsync(string login, AccountEdit edit, CancellationToken cancellationToken)
    {
        if (_sessions.FindByLogin(login) is { IsLoggedIn: true } session)
        {
            if (edit.OfflineOnly)
            {
                return [$"{session.Login} is online; this field can only be edited while the account is offline."];
            }

            var live = new AccountContext(session.Account!, session.Banks, session);
            await edit.Apply(live);
            if (!_sessions.IsCurrent(session))
            {
                return [.. live.Output, "The player logged out during the edit; it may not have been saved."];
            }

            ApplyOnline(session, live);
            return live.Output;
        }

        var server = _mainServer.FindAccountServer(login);
        if (server != 0 && server != _options.ServerNumber)
        {
            return [$"{login} is online on server {server}; edit the account there."];
        }

        var account = await _accounts.LoadAsync(login, cancellationToken);
        if (account is null)
        {
            return [$"There is no account named {login}."];
        }

        var banks = edit.NeedsBanks ? await _accounts.LoadBanksAsync(login, cancellationToken) : null;
        if (_sessions.FindByLogin(login) is not null)
        {
            return [$"{login} logged in during the edit; try again."];
        }

        var offline = new AccountContext(account, banks, null);
        await edit.Apply(offline);
        if (offline.AccountChanged)
        {
            await _accounts.SaveAsync(account, cancellationToken);
            _mainServer.SendPlayerData(account);
            _adminLog.LogInformation("The server edited the offline account {Login}", account.LoginName);
        }

        if (offline.BankTabsChanged.Count > 0)
        {
            await _accounts.SaveBanksAsync(account.LoginName, banks!, cancellationToken);
            foreach (var tab in offline.BankTabsChanged)
            {
                _mainServer.SendBankTab(account.LoginName, tab, banks!.Tabs[tab]);
            }

            _adminLog.LogInformation("The server edited the bank of the offline account {Login}", account.LoginName);
        }

        return offline.Output;
    }

    private void ApplyOnline(ClientSession session, AccountContext ctx)
    {
        if (ctx.AccountChanged)
        {
            _persistence.SaveAccount(session);
            if (session.IsPlaying)
            {
                _sessions.SendToMap(session.Map, _packets.PlayerData(session));
                foreach (var (character, slot) in ctx.InventoryChanges)
                {
                    if (character == session.CurrentCharacter)
                    {
                        _packets.InventoryUpdate(session, slot);
                    }
                }
            }

            _adminLog.LogInformation("The server edited the account {Login}", session.Login);
        }

        if (ctx.BankTabsChanged.Count > 0)
        {
            _persistence.SaveBanks(session);
            _adminLog.LogInformation("The server edited the bank of {Login}", session.Login);
        }

        if ((ctx.AccountChanged || ctx.BankTabsChanged.Count > 0) && session.IsPlaying)
        {
            _packets.PlayerMsg(session, "Your account was edited by an administrator!", ChatColor.Pink);
        }
    }

    private void ShowAccount(AccountContext ctx)
    {
        var a = ctx.Account;
        var member = a.IsMember == 1 ? $"yes, until {VbString.TrimToNull(a.DateCount)}" : "no";
        ctx.Output.Add($"Login: {a.LoginName} ({(ctx.Session is { } s ? $"online, slot {s.Slot}" : "offline")})");
        ctx.Output.Add($"Access: {a.Access} ({(a.Access < AccessNames.Length ? AccessNames[a.Access] : "?")}) | Member: {member} | Frozen: {(a.IsFrozen == 1 ? "yes" : "no")}");
        ctx.Output.Add($"E-mail: {VbString.TrimToNull(a.EmailAddress)}");
        for (var i = 1; i <= GameConstants.MaxPlayerCharacters; i++)
        {
            var c = a.Characters[i];
            ctx.Output.Add(VbString.TrimToNull(c.Name).Length == 0 ? $"Character {i}: (none)" : $"Character {i}: {CharacterText(c)}");
        }
    }

    private void ListItems(AccountContext ctx, InventorySlot[] slots)
    {
        for (var i = 1; i < slots.Length; i++)
        {
            if (slots[i].ItemNum > 0)
            {
                ctx.Output.Add($"{i}: {ItemText(slots[i])}");
            }
        }

        if (ctx.Output.Count == 0)
        {
            ctx.Output.Add("(empty)");
        }
    }

    private static void SetMember(AccountContext ctx, string until)
    {
        ctx.Account.IsMember = 1;
        ctx.Account.DateCount = VbString.ToFixed(until, GameConstants.NameLength);
        ctx.Changed($"Member until {until}.");
    }

    /// <summary>Clears the slot's random stats when the item changes (the VB6 editor left the old item's).</summary>
    private static void SetItem(InventorySlot slot, RandomItemStats random, int item, int amount)
    {
        if (slot.ItemNum != item)
        {
            Inventory.ClearRandom(random);
        }

        slot.ItemNum = item;
        slot.Value = item == 0 ? 0 : amount;
    }

    private string ItemText(InventorySlot slot) =>
        slot.ItemNum == 0 ? "None" : $"{VbString.TrimToNull(_content.Items[slot.ItemNum].Name)} (#{slot.ItemNum}) x {slot.Value}";

    private static string CharacterText(Character c) =>
        $"{VbString.TrimToNull(c.Name)}, level {c.Level}, class {c.Class}, sprite {c.Sprite}, map {c.Map} ({c.X}, {c.Y}), PK {c.PK}";

    // ---------------------------------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------------------------------

    /// <summary>VB6 <c>AdminMsg</c>: to everyone in game with access above 0.</summary>
    private void AdminMsg(string message, ChatColor color)
    {
        var packet = ClientSessions.Packet(ServerPacket.AdminMsg, message.Length + 12);
        packet.WriteString(message);
        packet.WriteInt32((int)color);
        foreach (var session in _sessions.Playing.Where(s => s.Access > 0))
        {
            ClientSessions.SendTo(session, packet);
        }
    }

    /// <summary>A playing character by exact name, or any session by slot (<c>#3</c>).</summary>
    private ClientSession FindSession(string target, bool mustPlay)
    {
        ClientSession? session;
        if (target.StartsWith('#'))
        {
            session = int.TryParse(target[1..], out var slot) ? _sessions[slot] : null;
        }
        else
        {
            session = _sessions.Playing.FirstOrDefault(s => string.Equals(s.Name, target, StringComparison.OrdinalIgnoreCase));
        }

        if (session is null || (mustPlay && !session.IsPlaying))
        {
            throw new CommandException(target.StartsWith('#') ? $"Nobody {(mustPlay ? "is playing" : "is connected")} in slot {target[1..]}." : $"{target} is not playing.");
        }

        return session;
    }

    private ClientSession FindPlaying(string target) => FindSession(target, mustPlay: true);

    private static string RequireTarget(string[] args, string usage) =>
        args.Length > 0 ? args[0] : throw new CommandException($"Usage: {usage}");

    /// <summary>The text after the first word (the target), e.g. a kick reason.</summary>
    private static string Remainder(string rest, string firstWord) => rest[firstWord.Length..].Trim();

    private static (int Days, string Label) ParseMembershipLength(string text) => text.ToLowerInvariant() switch
    {
        "month" => (31, "one month"),
        "year" => (365, "one year"),
        _ => (0, string.Empty),
    };

    private static string MembershipEnd(int days) => DateTime.Today.AddDays(days).ToString("M/d/yyyy", CultureInfo.InvariantCulture);

    private static int ParseNumber(string text, int min, int max, string name) =>
        int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value >= min && value <= max
            ? value
            : throw new CommandException($"{name} must be a number from {min} to {max}.");

    private static bool ParseOnOff(string text) => text.ToLowerInvariant() switch
    {
        "on" or "1" or "true" => true,
        "off" or "0" or "false" => false,
        _ => throw new CommandException("Expected on or off."),
    };

    private static string OnOff(bool value) => value ? "on" : "off";

    private static string Duration(int seconds) => $"{seconds / 60}:{seconds % 60:00}";

    private sealed class CommandException(string message) : Exception(message);

    private sealed class AccountEdit
    {
        public AccountEdit(Action<AccountContext> apply)
            : this(ctx =>
            {
                apply(ctx);
                return Task.CompletedTask;
            })
        {
        }

        public AccountEdit(Func<AccountContext, Task> apply)
        {
            Apply = apply;
        }

        public Func<AccountContext, Task> Apply { get; }

        public bool NeedsBanks { get; set; }

        public bool OfflineOnly { get; set; }
    }

    private sealed class AccountContext(Account account, PlayerBanks? banks, ClientSession? session)
    {
        public Account Account { get; } = account;

        public PlayerBanks? Banks { get; } = banks;

        public ClientSession? Session { get; } = session;

        public List<string> Output { get; } = [];

        public bool AccountChanged { get; private set; }

        public List<(int Character, int Slot)> InventoryChanges { get; } = [];

        public HashSet<int> BankTabsChanged { get; } = [];

        public void Changed(string message)
        {
            AccountChanged = true;
            Output.Add(message);
        }
    }
}
