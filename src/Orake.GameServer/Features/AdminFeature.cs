using Microsoft.Extensions.Logging;
using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Protocol;
using Orake.Common.Storage;
using Orake.Common.Text;
using Orake.GameServer.Content;
using Orake.GameServer.Networking;
using Orake.GameServer.World;

namespace Orake.GameServer.Features;

/// <summary>
/// In-game admin commands (VB6 HandleWarpMeTo ... HandleAdminMsg in <c>modHandleData</c>): warps, kicks, bans,
/// mutes, warnings, freezes, account locks, marks, captchas, the admin panel and chat, and the cheat commands.
/// Admin actions are logged to the "Orake.AdminLog" category (VB6 <c>AddLogAdmin</c>).
/// </summary>
public sealed class AdminFeature : IGameFeature
{
    private const string NotOnline = "Player is not online.";
    private const string HigherAccess = "That is a same or higher access admin than you!";

    private readonly ClientSessions _sessions;
    private readonly ClientListener _clients;
    private readonly GameContent _content;
    private readonly GamePackets _packets;
    private readonly WorldFeature _world;
    private readonly PlayerPersistence _persistence;
    private readonly Progression _progression;
    private readonly MapItemService _mapItems;
    private readonly NpcService _npcs;
    private readonly GameWorld _gameWorld;
    private readonly MainServerLink _mainServer;
    private readonly ISecurityList _security;
    private readonly IMuteList _mutes;
    private readonly IBanList _banList;
    private readonly ILogger _adminLog;

    public AdminFeature(
        ClientSessions sessions,
        ClientListener clients,
        GameContent content,
        GamePackets packets,
        WorldFeature world,
        PlayerPersistence persistence,
        Progression progression,
        MapItemService mapItems,
        NpcService npcs,
        GameWorld gameWorld,
        MainServerLink mainServer,
        ISecurityList security,
        IMuteList mutes,
        IBanList banList,
        WarnBotService warnBot,
        ILoggerFactory loggers)
    {
        _ = warnBot;
        _sessions = sessions;
        _clients = clients;
        _content = content;
        _packets = packets;
        _world = world;
        _persistence = persistence;
        _progression = progression;
        _mapItems = mapItems;
        _npcs = npcs;
        _gameWorld = gameWorld;
        _mainServer = mainServer;
        _security = security;
        _mutes = mutes;
        _banList = banList;
        _adminLog = loggers.CreateLogger("Orake.AdminLog");
    }

    public void Register(ClientPacketRouter router)
    {
        router.Register(ClientPacket.WarpMeTo, HandleWarpMeTo);
        router.Register(ClientPacket.WarpToMe, HandleWarpToMe);
        router.Register(ClientPacket.WarpTo, HandleWarpTo);
        router.Register(ClientPacket.AdminWarp, HandleAdminWarp);
        router.Register(ClientPacket.SetSprite, HandleSetSprite);
        router.Register(ClientPacket.KickPlayer, HandleKickPlayer);
        router.Register(ClientPacket.BanList, HandleBanListAsync);
        router.Register(ClientPacket.BanDestroy, HandleBanDestroyAsync);
        router.Register(ClientPacket.BanPlayer, HandleBanPlayerAsync);
        router.Register(ClientPacket.SetAccess, HandleSetAccess);
        router.Register(ClientPacket.SetMotd, (_, _) => { }); // empty in VB6
        router.Register(ClientPacket.MutePlayer, HandleMutePlayerAsync);
        router.Register(ClientPacket.WarnPlayer, HandleWarnPlayerAsync);
        router.Register(ClientPacket.FreezePlayer, HandleFreezePlayer);
        router.Register(ClientPacket.JailPlayer, HandleJailPlayer);
        router.Register(ClientPacket.AccountLockPlayer, HandleAccountLockPlayerAsync);
        router.Register(ClientPacket.AdminMsg, HandleAdminMsg);
        router.Register(ClientPacket.Invisible, HandleInvisible);
        router.Register(ClientPacket.Mark, HandleMark);
        router.Register(ClientPacket.RMark, HandleRMark);
        router.Register(ClientPacket.Capt, HandleCaptcha);
        router.Register(ClientPacket.RequestAdminPanel, HandleRequestAdminPanel);
        router.Register(ClientPacket.DevSuite, HandleDevSuite);
        router.Register(ClientPacket.RequestLevelUp, HandleRequestLevelUp);
        router.Register(ClientPacket.SpawnItem, HandleSpawnItem);
        router.Register(ClientPacket.MapRespawn, HandleMapRespawn);
        router.Register(ClientPacket.MapReport, HandleMapReport);
    }

    // ---------------------------------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// The VB6 access check. Commands also need the sender in game: VB6 accepted them from the character screen,
    /// where the sender has no name or position.
    /// </summary>
    private static bool IsStaff(ClientSession session, AccessLevel level) => session.IsPlaying && session.Access >= (byte)level;

    /// <summary>VB6 <c>AdminMsg</c>: to every staff member in game.</summary>
    public void AdminMsg(string message, ChatColor color)
    {
        var p = ClientSessions.Packet(ServerPacket.AdminMsg, message.Length + 12);
        p.WriteString(message);
        p.WriteInt32((int)color);
        foreach (var staff in _sessions.Playing.Where(s => s.Access > 0).ToList())
        {
            ClientSessions.SendTo(staff, p);
        }
    }

    private void Log(string text) => _adminLog.LogInformation("{Text}", text);

    private static string WithReason(string text, string reason) =>
        reason.Length > 0 ? $"{text} Reason: {reason}" : text;

    private void SendPlayerData(ClientSession player) => _sessions.SendToMap(player.Map, _packets.PlayerData(player));

    /// <summary>
    /// Finds the target of a command on another player, telling the sender why there is none: themselves
    /// (<paramref name="selfMessage"/>), not online, or (with <paramref name="checkAccess"/>) same or higher access.
    /// </summary>
    private ClientSession? FindTarget(ClientSession session, string name, string selfMessage, bool checkAccess = true)
    {
        var target = _sessions.FindPlayer(name);
        if (target == session)
        {
            _packets.BattleMsg(session, selfMessage, ChatColor.White);
            return null;
        }

        if (target is null)
        {
            _packets.BattleMsg(session, NotOnline, ChatColor.White);
            return null;
        }

        if (checkAccess && target.Access >= session.Access)
        {
            _packets.BattleMsg(session, HigherAccess, ChatColor.White);
            return null;
        }

        return target;
    }

    /// <summary>VB6 <c>Val(GetVar(...))</c>.</summary>
    private static int Val(string value)
    {
        var digits = new string(value.Trim().TakeWhile((c, i) => c is >= '0' and <= '9' || (i == 0 && c is '-' or '+')).ToArray());
        return int.TryParse(digits, out var result) ? result : 0;
    }

    /// <summary>Writes a security entry, skipping empty keys (VB6 would write an entry with an empty key).</summary>
    private async Task SetSecurityAsync(SecurityListKind kind, string key, string value)
    {
        if (key.Trim().Length > 0)
        {
            await _security.SetAsync(kind, key, value);
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Warps
    // ---------------------------------------------------------------------------------------------

    private void HandleWarpMeTo(ClientSession session, PacketReader reader)
    {
        var name = reader.ReadString();
        if (!IsStaff(session, AccessLevel.Monitor) ||
            FindTarget(session, name, "You cannot warp to yourself!", checkAccess: false) is not { } target)
        {
            return;
        }

        var tc = target.Character!;
        _world.Warp(session, tc.Map, tc.X, tc.Y);
        _packets.BattleMsg(target, $"{session.Name} has warped to you.", ChatColor.BrightBlue);
        _packets.BattleMsg(session, $"You have been warped to {target.Name}.", ChatColor.BrightBlue);
        Log($"{session.Name} has warped to {target.Name}, map #{tc.Map}.");
    }

    private void HandleWarpToMe(ClientSession session, PacketReader reader)
    {
        var name = reader.ReadString();
        if (!IsStaff(session, AccessLevel.Monitor) ||
            FindTarget(session, name, "You cannot warp to yourself!", checkAccess: false) is not { } target)
        {
            return;
        }

        var c = session.Character!;
        _world.Warp(target, c.Map, c.X, c.Y);
        _packets.BattleMsg(target, $"You have been summoned by {session.Name}.", ChatColor.BrightBlue);
        _packets.BattleMsg(session, $"{target.Name} has been summoned.", ChatColor.BrightBlue);
        Log($"{session.Name} has warped {target.Name} to self, map #{c.Map}.");
    }

    private void HandleWarpTo(ClientSession session, PacketReader reader)
    {
        var map = reader.ReadInt32();
        if (!IsStaff(session, AccessLevel.Monitor) || map < 0 || map > GameConstants.MaxCachedMaps)
        {
            return;
        }

        var c = session.Character!;
        _world.Warp(session, map, c.X, c.Y);
        _packets.BattleMsg(session, $"You have been warped to map #{map}.", ChatColor.BrightBlue);
        Log($"{session.Name} warped to map #{map}.");
    }

    private void HandleAdminWarp(ClientSession session, PacketReader reader)
    {
        var x = reader.ReadInt32();
        var y = reader.ReadInt32();
        if (!IsStaff(session, AccessLevel.Monitor) || session.InDeath || reader.HasFailed)
        {
            return;
        }

        var c = session.Character!;
        var map = _content.Maps[c.Map];
        if (x < 0 || y < 0 || x > map.MaxX || y > map.MaxY)
        {
            return;
        }

        Log($"{session.Name} used admin warp from [{c.X}|{c.Y}] to [{x}|{y}]");
        c.X = (byte)x;
        c.Y = (byte)y;
        _packets.PlayerXYToMap(session);
    }

    // ---------------------------------------------------------------------------------------------
    // Discipline
    // ---------------------------------------------------------------------------------------------

    private void HandleKickPlayer(ClientSession session, PacketReader reader)
    {
        var name = reader.ReadString();
        var reason = reader.ReadString();
        if (!IsStaff(session, AccessLevel.Monitor) || FindTarget(session, name, "You cannot kick yourself!") is not { } target)
        {
            return;
        }

        AdminMsg(WithReason($"{target.Name} has been kicked from Orake Classic by {session.Name}!", reason), ChatColor.White);
        Log(reason.Length > 0 ? $"{session.Name} has kicked {target.Name}. Reason: {reason}" : $"{session.Name} has kicked {target.Name}.");
        _clients.AlertMsg(target, WithReason($"You have been kicked by {session.Name}!", reason));
    }

    private async Task HandleBanListAsync(ClientSession session, PacketReader reader)
    {
        if (!IsStaff(session, AccessLevel.Mapper))
        {
            return;
        }

        var entries = await _banList.ReadAsync();
        if (!_sessions.IsCurrent(session))
        {
            return;
        }

        for (var i = 0; i < entries.Count; i++)
        {
            _packets.PlayerMsg(session, $"{i + 1}: Banned IP {entries[i].Ip} by {entries[i].BannedBy}", ChatColor.White);
        }

        Log($"{session.Name} checked ban list");
    }

    private async Task HandleBanDestroyAsync(ClientSession session, PacketReader reader)
    {
        if (!IsStaff(session, AccessLevel.Creator))
        {
            return;
        }

        var name = session.Name;
        await _banList.DestroyAsync();
        if (_sessions.IsCurrent(session))
        {
            _packets.BattleMsg(session, "Ban list destroyed.", ChatColor.White);
        }

        Log($"{name} destroyed banlist");
    }

    private async Task HandleBanPlayerAsync(ClientSession session, PacketReader reader)
    {
        var name = reader.ReadString();
        var reason = reader.ReadString();
        var permanent = reader.ReadByte();
        if (!IsStaff(session, AccessLevel.Mapper))
        {
            return;
        }

        // VB6 only refused Perma = 1 below developer, but banned permanently for any non-zero value.
        if (session.Access < (byte)AccessLevel.Developer && permanent != 0)
        {
            return;
        }

        if (FindTarget(session, name, "You cannot ban yourself!") is not { } target)
        {
            return;
        }

        await BanAsync(target, session, reason, permanent != 0);
    }

    /// <summary>VB6 <c>BanIndex</c>: bans the IP (and for permanent bans the MAC and hard disk) and locks the account.</summary>
    private async Task BanAsync(ClientSession target, ClientSession by, string reason, bool permanent)
    {
        var ip = target.Connection.RemoteIp;
        var login = target.Login;
        var targetName = target.Name;
        var byName = by.Name;
        var byLogin = by.Login;
        var account = target.Account!;
        var mac = account.MacAddress;
        var hdid = account.Hdid;

        await SetSecurityAsync(SecurityListKind.Ip, ip, "1");
        if (permanent)
        {
            await SetSecurityAsync(SecurityListKind.Mac, mac, "1");
            await SetSecurityAsync(SecurityListKind.HardDisk, hdid, "1");
        }

        await SetSecurityAsync(SecurityListKind.AccountLock, login, "1");
        await SetSecurityAsync(SecurityListKind.Captcha, targetName, "0");
        await SetSecurityAsync(SecurityListKind.Warn, targetName, "0");
        _mainServer.SendSecurityEntry(permanent
            ? new SecurityRelay(ip, 1, mac, 1, hdid, 1, login, 1, targetName, 0, 0)
            : new SecurityRelay(ip, 1, string.Empty, 0, string.Empty, 0, login, 1, targetName, 0, 0));

        var byOnline = _sessions.IsCurrent(by);
        string toAdmin;
        string toTarget;
        if (permanent)
        {
            toAdmin = WithReason($"{targetName} has been permanently banned from Orake Classic by {byName}!", reason);
            toTarget = WithReason($"You have been permanently banned by {byName}!", reason);
            Log(reason.Length > 0 ? $"{byName} has permanently banned {targetName}. Reason: {reason}" : $"{byName} has permanently banned {targetName}.");
        }
        else
        {
            // Kept: without a reason VB6 says "banned from Orake" instead of "Orake Classic", and logs the
            // admin's login instead of their name.
            toAdmin = reason.Length > 0
                ? $"{targetName} has been banned from Orake Classic by {byName}! Reason: {reason}"
                : $"{targetName} has been banned from Orake by {byName}!";
            toTarget = WithReason($"You have been banned by {byName}!", reason);
            Log(reason.Length > 0 ? $"{byLogin} has banned {targetName}. Reason: {reason}" : $"{byLogin} has banned {targetName}.");
        }

        if (byOnline)
        {
            _packets.PlayerMsg(by, toAdmin, ChatColor.White);
        }

        if (_sessions.IsCurrent(target))
        {
            _clients.AlertMsg(target, toTarget);
        }
    }

    /// <summary>
    /// Kept: VB6 disabled this command (its body is commented out), so an online target's access is not changed.
    /// Access levels are set in the account files.
    /// </summary>
    /// <summary>
    /// VB6 <c>HandleSetAccess</c>, whose body was commented out there. Restored, with the checks VB6 meant to have:
    /// its range check (<c>I &gt;= 0 Or I &lt;= 3</c>) let any number through, and its same-level check was commented
    /// out too. Creators can grant 0-3 to players below their own access.
    /// </summary>
    private void HandleSetAccess(ClientSession session, PacketReader reader)
    {
        var name = reader.ReadString();
        var access = reader.ReadInt32();
        if (reader.HasFailed || !IsStaff(session, AccessLevel.Creator))
        {
            return;
        }

        if (access is < 0 or > (int)AccessLevel.Developer)
        {
            _packets.BattleMsg(session, "Invalid access level.", ChatColor.Red);
            return;
        }

        if (_sessions.FindPlayer(name) is not { } target)
        {
            _packets.BattleMsg(session, NotOnline, ChatColor.White);
            return;
        }

        if (target != session && target.Access >= session.Access)
        {
            _packets.BattleMsg(session, "Invalid access level.", ChatColor.Red);
            return;
        }

        if (target.Access == 0)
        {
            _packets.PlayerMsg(session, $"{target.Name} has been blessed with administrative access.", ChatColor.BrightBlue);
        }

        target.Account!.Access = (byte)access;
        _sessions.SendToMap(target.Map, _packets.PlayerData(target));
        _persistence.SaveAccount(target);
        _adminLog.LogInformation("{Admin} has modified {Target}'s access.", session.Name, target.Name);
    }

    private async Task HandleMutePlayerAsync(ClientSession session, PacketReader reader)
    {
        var name = reader.ReadString();
        var reason = reader.ReadString();
        var toggle = reader.ReadByte();
        if (!IsStaff(session, AccessLevel.Monitor) || FindTarget(session, name, "You cannot mute yourself!") is not { } target)
        {
            return;
        }

        var byName = session.Name;
        var targetName = target.Name;

        // VB6 stored the name as typed, which may be only the start of the character's name (and then never matched).
        if (toggle == 1)
        {
            await _mutes.AddAsync(targetName);
            if (_sessions.IsCurrent(target))
            {
                _packets.PlayerMsg(target, WithReason($"You have been muted by {byName}.", reason), ChatColor.White);
            }

            AdminMsg(WithReason($"{targetName} have been muted by {byName}.", reason), ChatColor.White);
        }
        else
        {
            await _mutes.RemoveAsync(targetName);
            if (_sessions.IsCurrent(target))
            {
                _packets.PlayerMsg(target, $"You have been unmuted by {byName}.", ChatColor.White);
            }

            AdminMsg($"{targetName} have been unmuted by {byName}.", ChatColor.White);
        }
    }

    private async Task HandleWarnPlayerAsync(ClientSession session, PacketReader reader)
    {
        var name = reader.ReadString();
        var reason = reader.ReadString();
        if (!IsStaff(session, AccessLevel.Monitor) || FindTarget(session, name, "You cannot warn yourself!") is not { } target)
        {
            return;
        }

        var byName = session.Name;
        var targetName = target.Name;
        var warns = Val(await _security.GetAsync(SecurityListKind.Warn, targetName)) + 1;
        await _security.SetAsync(SecurityListKind.Warn, targetName, warns.ToString());
        if (!_sessions.IsCurrent(session))
        {
            return;
        }

        _mainServer.SendSecurityEntry(new SecurityRelay(string.Empty, 0, string.Empty, 0, string.Empty, 0, string.Empty, 0, targetName, 0, (byte)Math.Clamp(warns, 0, 255)));

        var online = _sessions.IsCurrent(target);
        if (online && warns >= 3)
        {
            _clients.AlertMsg(target, "You have been kicked for having 3 warnings. Any more will result in another kick.");
            online = false;
        }

        AdminMsg(WithReason($"{targetName} has been warned by {byName}!", reason), ChatColor.White);
        Log(reason.Length > 0 ? $"{byName} has warned {targetName}. Reason: {reason}" : $"{byName} has warned {targetName}.");
        if (online)
        {
            _packets.PlayerMsg(target, WithReason($"You have been warned by {byName}!", reason), ChatColor.White);
        }
    }

    private void HandleFreezePlayer(ClientSession session, PacketReader reader)
    {
        var name = reader.ReadString();
        var reason = reader.ReadString();
        var toggle = reader.ReadByte();
        if (!IsStaff(session, AccessLevel.Monitor) || FindTarget(session, name, "You cannot freeze yourself!") is not { } target)
        {
            return;
        }

        if (toggle == 1)
        {
            target.Account!.IsFrozen = 1;
            SendPlayerData(target);
            AdminMsg(WithReason($"{target.Name} has been frozen by {session.Name}!", reason), ChatColor.White);
            Log(reason.Length > 0 ? $"{session.Name} has frozen {target.Name}. Reason: {reason}" : $"{session.Name} has frozen {target.Name}.");
            _packets.PlayerMsg(target, WithReason($"You have been frozen by {session.Name}!", reason), ChatColor.White);
        }
        else
        {
            target.Account!.IsFrozen = 0;
            SendPlayerData(target);
            AdminMsg($"{target.Name} has been unfrozen by {session.Name}!", ChatColor.White);
            Log($"{session.Name} has unfrozen {target.Name}.");
            _packets.PlayerMsg(target, $"You have been unfrozen by {session.Name}!", ChatColor.White);
        }
    }

    /// <summary>Kept: VB6 jailing only sends the messages; the player stays where they are.</summary>
    private void HandleJailPlayer(ClientSession session, PacketReader reader)
    {
        var name = reader.ReadString();
        var reason = reader.ReadString();
        var toggle = reader.ReadByte();
        if (!IsStaff(session, AccessLevel.Monitor) || FindTarget(session, name, "You cannot jail yourself!") is not { } target)
        {
            return;
        }

        if (toggle == 1)
        {
            AdminMsg(WithReason($"{target.Name} has been jailed by {session.Name}!", reason), ChatColor.White);
            Log(reason.Length > 0 ? $"{session.Name} has jailed {target.Name}. Reason: {reason}" : $"{session.Name} has jailed {target.Name}.");
            _packets.PlayerMsg(target, WithReason($"You have been jailed by {session.Name}!", reason), ChatColor.White);
        }
        else
        {
            AdminMsg($"{target.Name} has been unjailed by {session.Name}!", ChatColor.White);
            Log($"{session.Name} has unjailed {target.Name}.");
            _packets.PlayerMsg(target, $"You have been unjailed by {session.Name}!", ChatColor.White);
        }
    }

    private async Task HandleAccountLockPlayerAsync(ClientSession session, PacketReader reader)
    {
        var name = reader.ReadString();
        var reason = reader.ReadString();
        if (!IsStaff(session, AccessLevel.Monitor) || FindTarget(session, name, "You cannot account lock yourself!") is not { } target)
        {
            return;
        }

        var byName = session.Name;
        var targetName = target.Name;
        var login = target.Login;
        await SetSecurityAsync(SecurityListKind.AccountLock, login, "1");
        _mainServer.SendSecurityEntry(new SecurityRelay(string.Empty, 0, string.Empty, 0, string.Empty, 0, login, 1, string.Empty, 0, 0));
        AdminMsg(WithReason($"{targetName} has been account locked by {byName}!", reason), ChatColor.White);
        Log(reason.Length > 0 ? $"{byName} has account locked {targetName}. Reason: {reason}" : $"{byName} has account locked {targetName}.");
        if (_sessions.IsCurrent(target))
        {
            _clients.AlertMsg(target, WithReason($"You have been account locked by {byName}!", reason));
        }
    }

    /// <summary>
    /// Kept: VB6 never reads a reason for captchas. The client shows the captcha itself; the server has no
    /// answer handling (VB6's automatic captcha for players with 3 marks was commented out).
    /// </summary>
    private void HandleCaptcha(ClientSession session, PacketReader reader)
    {
        var name = reader.ReadString();
        if (!IsStaff(session, AccessLevel.Monitor) || FindTarget(session, name, "You cannot send a captcha to yourself!") is not { } target)
        {
            return;
        }

        AdminMsg($"{session.Name} has sent a captcha to {target.Name}!", ChatColor.White);
        Log($"{session.Name} has sent a captcha to {target.Name}.");
        ClientSessions.SendTo(target, ClientSessions.Packet(ServerPacket.CCC, 4));
    }

    /// <summary>VB6 <c>HandleMarkAccount</c>. VB6 let any staff member mark higher staff; the access rule now applies.</summary>
    private void HandleMark(ClientSession session, PacketReader reader)
    {
        var name = reader.ReadString();
        var amount = reader.ReadInt32();
        var reason = reader.ReadString();
        if (!IsStaff(session, AccessLevel.Monitor) || reader.HasFailed || FindTarget(session, name, "You cannot mark yourself!") is not { } target)
        {
            return;
        }

        var c = target.Character!;
        c.Marks += amount;
        c.TotalMarks += amount;
        _persistence.SaveAccount(target);
        AdminMsg(WithReason($"{target.Name} have been marked by {session.Name}. {target.Name} now has {c.Marks} marks with a total of {c.TotalMarks} marks.", reason), ChatColor.White);
        Log($"{session.Name} add mark to {target.Name}");
    }

    /// <summary>
    /// VB6 <c>HandleRMarkAccount</c>. VB6 let staff remove their own marks and those of higher staff, and logged
    /// the admin's name as the unmarked player.
    /// </summary>
    private void HandleRMark(ClientSession session, PacketReader reader)
    {
        var name = reader.ReadString();
        var amount = reader.ReadInt32();
        if (!IsStaff(session, AccessLevel.Monitor) || reader.HasFailed || FindTarget(session, name, "You cannot unmark yourself!") is not { } target)
        {
            return;
        }

        var c = target.Character!;
        c.Marks -= amount;
        c.TotalMarks -= amount;
        _persistence.SaveAccount(target);
        AdminMsg($"{target.Name} has been unmarked by {session.Name}. {target.Name} now has {c.Marks} marks with a total of {c.TotalMarks} marks.", ChatColor.White);
        Log($"{session.Name} unmarked {target.Name}");
    }

    // ---------------------------------------------------------------------------------------------
    // Staff tools
    // ---------------------------------------------------------------------------------------------

    /// <summary>VB6 <c>SayMsg_Admin</c>: staff chat (channel 4) to every connected staff member.</summary>
    private void HandleAdminMsg(ClientSession session, PacketReader reader)
    {
        var message = reader.ReadString();
        if (!IsStaff(session, AccessLevel.Monitor) || message.Any(ch => ch is < ' ' or > '~'))
        {
            return;
        }

        var p = ClientSessions.Packet(ServerPacket.SayMsg, 15 + session.Name.Length + message.Length);
        p.WriteString(session.Name);
        p.WriteByte(session.Access);
        p.WriteByte(session.Account!.IsMember);
        p.WriteString(message);
        p.WriteByte(4);
        foreach (var staff in _sessions.All.Where(s => s.Access > 0).ToList())
        {
            ClientSessions.SendTo(staff, p);
        }
    }

    private void HandleInvisible(ClientSession session, PacketReader reader)
    {
        if (!IsStaff(session, AccessLevel.Monitor))
        {
            return;
        }

        session.Invisible = !session.Invisible;
        SendPlayerData(session);
        var text = session.Invisible ? $"{session.Name} has cloaked themself." : $"{session.Name} has uncloaked themself.";
        Log(text);
        AdminMsg(text, ChatColor.Red);
    }

    private void HandleRequestAdminPanel(ClientSession session, PacketReader reader)
    {
        if (!IsStaff(session, AccessLevel.Monitor))
        {
            return;
        }

        var names = _sessions.Playing.Select(s => VbString.Trim(s.Name)).ToList();
        var p = ClientSessions.Packet(ServerPacket.AdminPanel, 8 + names.Sum(n => n.Length + 4));
        p.WriteInt32(names.Count);
        foreach (var playerName in names)
        {
            p.WriteString(playerName);
        }

        ClientSessions.SendTo(session, p);
    }

    /// <summary>
    /// Kept: VB6 only acts when someone below Monitor opens the Developer Suite: they get an alert and are
    /// disconnected. Staff opening it changes nothing on the server.
    /// </summary>
    private void HandleDevSuite(ClientSession session, PacketReader reader)
    {
        var devSuite = reader.ReadByte();
        if (devSuite != 1 || session.Access >= (byte)AccessLevel.Monitor || reader.HasFailed)
        {
            return;
        }

        Log($"{session.Name} accessed dev suite");
        _clients.AlertMsg(session, "Your access level is not high enough to access the Developer Suite!");
    }

    private void HandleRequestLevelUp(ClientSession session, PacketReader reader)
    {
        if (!IsStaff(session, AccessLevel.Creator))
        {
            return;
        }

        var c = session.Character!;
        foreach (var stat in new[] { Stat.Attack, Stat.Archery, Stat.Endurance, Stat.Sorcery })
        {
            c.StatExp[(int)stat] = c.StatToNextLevel[(int)stat];
            _progression.CheckLevelUp(session, stat);
        }

        Log($"{session.Name} cheat level up");
    }

    private void HandleSetSprite(ClientSession session, PacketReader reader)
    {
        var name = reader.ReadString();
        var sprite = reader.ReadInt32();
        if (!IsStaff(session, AccessLevel.Developer) || sprite < 0 || reader.HasFailed)
        {
            return;
        }

        if (_sessions.FindPlayer(name) is not { } target)
        {
            _packets.BattleMsg(session, NotOnline, ChatColor.White);
            return;
        }

        target.Character!.Sprite = sprite;
        SendPlayerData(target);
        Log($"{session.Name} has changed {target.Name} sprite to {sprite}.");
    }

    private void HandleSpawnItem(ClientSession session, PacketReader reader)
    {
        var itemNum = reader.ReadInt32();
        var amount = reader.ReadInt32();
        if (!IsStaff(session, AccessLevel.Creator) || reader.HasFailed)
        {
            return;
        }

        var c = session.Character!;
        _mapItems.Spawn(itemNum, amount, c.Map, c.X, c.Y, session.Name);
        Log($"{session.Name} spawned item #{itemNum} Amount: {amount}");
    }

    private void HandleMapRespawn(ClientSession session, PacketReader reader)
    {
        if (!IsStaff(session, AccessLevel.Mapper))
        {
            return;
        }

        var map = session.Map;
        _mapItems.RespawnMap(map);
        for (var slot = 1; slot <= GameConstants.MaxMapNpcs; slot++)
        {
            _npcs.Spawn(slot, map);
        }

        _gameWorld.RebuildMap(map);
        _packets.BattleMsg(session, "Map respawned.", ChatColor.Blue);
        Log($"{session.Name} has respawned map #{map}");
    }

    private void HandleMapReport(ClientSession session, PacketReader reader)
    {
        if (!IsStaff(session, AccessLevel.Monitor))
        {
            return;
        }

        var p = ClientSessions.Packet(ServerPacket.MapReport, 4 + GameConstants.MaxMaps * 24);
        for (var map = 1; map <= GameConstants.MaxMaps; map++)
        {
            p.WriteString(map < _content.Maps.Length ? VbString.Trim(_content.Maps[map].Name) : string.Empty);
        }

        ClientSessions.SendTo(session, p);
        Log($"{session.Name} check map report");
    }
}
