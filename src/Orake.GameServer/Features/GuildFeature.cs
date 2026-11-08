using System.Globalization;
using Microsoft.Extensions.Logging;
using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Protocol;
using Orake.Common.Text;
using Orake.GameServer.Networking;
using Orake.GameServer.World;

namespace Orake.GameServer.Features;

/// <summary>
/// Guild commands, guild chat and the guild leader's admin panel (VB6 HandleGuildCommands, HandleGuildMsg,
/// HandleGuildSave, MakeGuild, Guild_Invite, Join_Guild, GuildLeave, GuildKick, DisbandGuild), plus the guild
/// login check and logout cleanup.
/// </summary>
public sealed class GuildFeature : IGameFeature
{
    public const int GoldItem = 1;
    public const int CreateCost = 100000;
    public const int MinimumLevel = 10;

    private readonly ClientSessions _sessions;
    private readonly GamePackets _packets;
    private readonly PlayerPersistence _persistence;
    private readonly Inventory _inventory;
    private readonly GuildService _guilds;
    private readonly ILogger<GuildFeature> _logger;
    private readonly ILogger _chatLog;

    public GuildFeature(
        ClientSessions sessions,
        GamePackets packets,
        PlayerPersistence persistence,
        Inventory inventory,
        GuildService guilds,
        WorldFeature world,
        ILoggerFactory loggers)
    {
        _sessions = sessions;
        _packets = packets;
        _persistence = persistence;
        _inventory = inventory;
        _guilds = guilds;
        _logger = loggers.CreateLogger<GuildFeature>();
        _chatLog = loggers.CreateLogger("Orake.Chat");
        world.PlayerJoined += session => _ = LoginCheckAsync(session);
        world.PlayerLeaving += _guilds.PlayerLeft;
    }

    public void Register(ClientPacketRouter router)
    {
        router.Register(ClientPacket.GuildCommand, HandleGuildCommandAsync);
        router.Register(ClientPacket.SayGuild, HandleGuildChat);
        router.Register(ClientPacket.SaveGuild, HandleGuildSave);
        router.Register(ClientPacket.RequestGuildAdminTabSwitch, (_, _) => { }); // empty in VB6 too
    }

    private async Task LoginCheckAsync(ClientSession session)
    {
        try
        {
            await _guilds.LoginCheckAsync(session);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Guild login check failed for {Name}", session.Name);
        }
    }

    private void BattleMsg(ClientSession session, string message, ChatColor color) => _packets.BattleMsg(session, message, color);

    private void SendPlayerData(ClientSession session) => _sessions.SendToMap(session.Map, _packets.PlayerData(session));

    // ---------------------------------------------------------------------------------------------
    // Commands
    // ---------------------------------------------------------------------------------------------

    private async Task HandleGuildCommandAsync(ClientSession session, PacketReader reader)
    {
        var command = reader.ReadInt16();
        var text = reader.ReadString();
        var text2 = reader.ReadString();
        if (!session.IsPlaying)
        {
            return;
        }

        var c = session.Character!;
        if (c.GuildFileId == 0 && command is not (1 or 6 or 7))
        {
            BattleMsg(session, "You must be in a guild to use this command!", ChatColor.BrightRed);
            return;
        }

        // VB6 used guild slot 0 (a runtime error) when the member's guild couldn't be loaded.
        if (command is not (1 or 6 or 7) && session.Guild is null)
        {
            return;
        }

        switch (command)
        {
            case 1:
                await MakeGuildAsync(session, text, text2);
                if (_sessions.IsCurrent(session))
                {
                    _packets.PlayerMsg(session, text + " - " + text2, ChatColor.BrightRed);
                }

                break;
            case 2:
                if (_sessions.FindPlayer(text) is { } target)
                {
                    Invite(target, session);
                }
                else
                {
                    BattleMsg(session, "Could not find player: " + text + ".", ChatColor.BrightRed);
                }

                break;
            case 3:
                Leave(session);
                break;
            case 4:
                if (GuildService.HasPermission(session, GuildPermission.OpenAdmin))
                {
                    GuildService.ToggleAdmin(session, open: true);
                }
                else
                {
                    BattleMsg(session, "You are not allowed to open the guild administrator panel.", ChatColor.BrightRed);
                }

                break;
            case 5:
                ViewMembers(session, text);
                break;
            case 6:
                AcceptInvite(session);
                break;
            case 7:
                if (session.GuildInviteSlot > 0)
                {
                    session.GuildInviteSlot = 0;
                    session.GuildInviteId = 0;
                    BattleMsg(session, "You have declined the guild invitation.", ChatColor.BrightRed);
                }
                else
                {
                    BattleMsg(session, "You must receive a guild invitation to use this command.", ChatColor.BrightRed);
                }

                break;
            case 8:
                TransferFounder(session, text);
                break;
            case 9:
                Kick(session, text);
                break;
            case 10:
                Disband(session);
                break;
        }
    }

    /// <summary>VB6 <c>MakeGuild</c>.</summary>
    private async Task MakeGuildAsync(ClientSession session, string name, string tag)
    {
        var c = session.Character!;
        if (c.GuildFileId > 0)
        {
            BattleMsg(session, "You must leave your current guild before you make another!", ChatColor.BrightRed);
            return;
        }

        var fileId = await _guilds.Store.FindFreeFileIdAsync(GameConstants.MaxGuildSaves, _guilds.TakenIds());
        if (!_sessions.IsCurrent(session) || !session.IsPlaying || session.Character != c)
        {
            return;
        }

        if (c.GuildFileId > 0)
        {
            BattleMsg(session, "You must leave your current guild before you make another!", ChatColor.BrightRed);
            return;
        }

        // Another guild may have taken the id while the store was searching.
        if (_guilds.TakenIds().Contains(fileId))
        {
            fileId = 0;
        }

        var slot = _guilds.FindOpenSlot();
        if (slot == 0 || fileId == 0)
        {
            BattleMsg(session, "Unable to make guild.", ChatColor.BrightRed);
            return;
        }

        if (name.Length == 0)
        {
            BattleMsg(session, "Your guild needs a name!", ChatColor.BrightRed);
            return;
        }

        if (PlayerStats.TotalLevel(session) < MinimumLevel)
        {
            BattleMsg(session, "You need to be at least combat level 10 to start a guild.", ChatColor.BrightRed);
            return;
        }

        var gold = _inventory.HasItem(session, GoldItem);
        if (gold == 0 || gold < CreateCost)
        {
            BattleMsg(session, "Not enough gold.", ChatColor.BrightRed);
            return;
        }

        _inventory.Take(session, GoldItem, CreateCost);

        var guild = new Guild
        {
            InUse = true,
            Name = name,
            Tag = VbString.ToFixed(tag, GameConstants.GuildTagLength),
            FileId = fileId,
            Welcome = VbString.ToFixed("Welcome to the " + name + "!", GameConstants.GuildTextLength),
            RecruitRank = 1,
            Color = 1,
        };

        var founder = guild.Members[1];
        founder.Founder = true;
        founder.UserLogin = session.Account!.Login;
        founder.UserName = c.Name;
        founder.Rank = GameConstants.MaxGuildRanks;
        founder.Comment = VbString.ToFixed("Guild Founder", GameConstants.GuildTextLength);
        founder.Used = true;
        founder.Online = true;

        var leader = guild.Ranks[GameConstants.MaxGuildRanks];
        leader.Name = "Leader";
        leader.Used = true;
        for (var b = 1; b <= GameConstants.MaxGuildRankPermissions; b++)
        {
            leader.Permissions[b] = 1;
        }

        for (var i = 1; i < GameConstants.MaxGuildRanks; i++)
        {
            guild.Ranks[i].Name = "Rank " + i;
            guild.Ranks[i].Used = true;
            for (var b = 1; b <= GameConstants.MaxGuildRankPermissions; b++)
            {
                guild.Ranks[i].Permissions[b] = GuildService.DefaultRankPermissions[b];
            }
        }

        _guilds.Put(slot, guild);
        c.GuildFileId = fileId;
        c.GuildMemberId = 1;
        _guilds.Attach(session, slot);
        _guilds.Save(slot);
        _persistence.SaveAccount(session);

        _guilds.SendGuild(toWholeGuild: false, session, slot);
        BattleMsg(session, "Guild successfully created!", ChatColor.BrightGreen);
        BattleMsg(session, "Welcome to " + guild.Name + ".", ChatColor.BrightGreen);
        BattleMsg(session, "You can chat in the Guild channel with: ;message", ChatColor.BrightRed);
        SendPlayerData(session);
        _logger.LogInformation("{Name} created guild {Guild} ({FileId})", session.Name, name, fileId);
    }

    /// <summary>VB6 <c>Guild_Invite</c> (modGameLogic). Invitations don't expire, as in VB6.</summary>
    private void Invite(ClientSession target, ClientSession inviter)
    {
        var guild = inviter.Guild!;
        if (!target.IsPlaying)
        {
            return;
        }

        if (target.Character!.GuildFileId > 0)
        {
            BattleMsg(target, "You must leave your current guild before you can join " + guild.Name + "!", ChatColor.BrightRed);
            BattleMsg(inviter, "They are unable to join because they are already in a guild!", ChatColor.BrightRed);
            return;
        }

        if (target.GuildInviteSlot > 0)
        {
            BattleMsg(inviter, "This user has a pending invitation. Please try again later.", ChatColor.BrightRed);
            return;
        }

        if (!GuildService.HasPermission(inviter, GuildPermission.Recruit))
        {
            BattleMsg(inviter, "Sorry, your Guild rank is not high enough!", ChatColor.BrightRed);
            return;
        }

        target.GuildInviteSlot = inviter.GuildSlot;
        target.GuildInviteId = inviter.Character!.GuildFileId;
        GuildService.SendInvite(target, inviter, guild);
        BattleMsg(inviter, "Guild invite sent!", ChatColor.Green);
    }

    private void AcceptInvite(ClientSession session)
    {
        if (session.GuildInviteSlot <= 0)
        {
            BattleMsg(session, "You must receive a guild invitation to use this command.", ChatColor.BrightRed);
            return;
        }

        var slot = session.GuildInviteSlot;
        if (_guilds[slot] is not { InUse: true } guild || guild.FileId != session.GuildInviteId)
        {
            BattleMsg(session, "No one from this guild is online. Please ask for a new invite.", ChatColor.BrightRed);
            return;
        }

        session.GuildInviteSlot = 0;
        session.GuildInviteId = 0;

        // VB6 let a player who had joined or made another guild since the invitation accept it, leaving a ghost
        // member (possibly the founder) in the old guild.
        if (session.Character!.GuildFileId > 0)
        {
            BattleMsg(session, "You must leave your current guild before you can join " + guild.Name + "!", ChatColor.BrightRed);
            return;
        }

        Join(session, slot);
    }

    /// <summary>VB6 <c>Join_Guild</c>.</summary>
    private void Join(ClientSession session, int slot)
    {
        var guild = _guilds[slot]!;
        var openSlot = 0;
        for (var i = 1; i <= GameConstants.MaxGuildMembers; i++)
        {
            if (!guild.Members[i].Used)
            {
                openSlot = i;
                break;
            }
        }

        if (openSlot == 0)
        {
            BattleMsg(session, "This guild is currently full!", ChatColor.BrightRed);
            return;
        }

        var c = session.Character!;
        var member = guild.Members[openSlot];
        member.Used = true;
        member.UserLogin = session.Account!.Login;
        member.UserName = c.Name;
        member.Rank = guild.RecruitRank;
        member.Comment = VbString.ToFixed("Joined: " + DateTime.Now.ToString("M/d/yyyy", CultureInfo.InvariantCulture), GameConstants.GuildTextLength);
        member.Online = true;

        c.GuildFileId = guild.FileId;
        c.GuildMemberId = openSlot;
        _guilds.Attach(session, slot);
        _guilds.Save(slot);
        _persistence.SaveAccount(session);

        _guilds.SendGuild(toWholeGuild: true, session, slot);
        BattleMsg(session, "Welcome to " + guild.Name + ".", ChatColor.BrightGreen);
        BattleMsg(session, "You can chat in the Guild channel with: ;message", ChatColor.BrightGreen);
        _guilds.SayToGuild(slot, session, "Joined the guild.");
        SendPlayerData(session);
    }

    /// <summary>VB6 <c>GuildLeave</c>.</summary>
    private void Leave(ClientSession session)
    {
        var c = session.Character!;
        var member = GuildService.MemberEntry(session);
        if (member is { Founder: true })
        {
            BattleMsg(session, "The founder cannot leave or be kicked. Founder status must first be transferred.", ChatColor.BrightRed);
            BattleMsg(session, "Use command: /guild founder (name) to transfer founder status.", ChatColor.BrightRed);
            return;
        }

        var slot = session.GuildSlot;
        if (member is null || !GuildService.SameLogin(member.UserLogin, session.Account!.Login))
        {
            _guilds.Detach(session);
            return;
        }

        _guilds.SayToGuild(slot, session, "Left the guild.");
        _guilds.ClearMember(slot, c.GuildMemberId, session);
        c.GuildFileId = 0;
        c.GuildMemberId = 0;
        _guilds.SendGuild(toWholeGuild: true, session, slot);
        SendPlayerData(session);
        _guilds.Attach(session, 0);
        BattleMsg(session, "You have left the guild.", ChatColor.BrightRed);
        _persistence.SaveAccount(session);

        // VB6 kept the guild loaded until restart when the last member online left it.
        _guilds.UnloadIfUnused(slot);
    }

    private void ViewMembers(ClientSession session, string filter)
    {
        var guild = session.Guild!;
        if (filter.Length == 0)
        {
            filter = "online";
        }

        Func<GuildMember, bool>? shown = filter switch
        {
            "online" => m => m.Online,
            "all" => _ => true,
            "offline" => m => !m.Online,
            _ => null,
        };

        if (shown is null)
        {
            return;
        }

        _packets.PlayerMsg(session, guild.Name + " Members List (" + filter.ToUpperInvariant() + ")", ChatColor.Green);
        var count = 0;
        foreach (var member in guild.Members.Skip(1).Where(m => m.Used && shown(m)))
        {
            _packets.PlayerMsg(session, member.UserName, ChatColor.Green);
            count++;
        }

        _packets.PlayerMsg(session, "Total: " + count, ChatColor.Green);
    }

    private void TransferFounder(ClientSession session, string name)
    {
        if (GuildService.MemberEntry(session) is not { } member || !GuildService.SameLogin(member.UserLogin, session.Account!.Login))
        {
            return;
        }

        if (!member.Founder)
        {
            BattleMsg(session, "You must be the guild's founder to use this command.", ChatColor.BrightRed);
            return;
        }

        if (_sessions.FindPlayer(name) is not { } target)
        {
            BattleMsg(session, "Could not find player: " + name + ".", ChatColor.BrightRed);
            return;
        }

        // VB6 didn't check that the target was in the same guild, so a founder could hand the title to a member of
        // another guild (leaving their own guild without a founder and the other with two).
        if (target.Character!.GuildMemberId < 1 || target.Guild != session.Guild || target.Character.GuildFileId != session.Character!.GuildFileId)
        {
            return;
        }

        if (GuildService.MemberEntry(target) is { } targetMember && GuildService.SameLogin(targetMember.UserLogin, target.Account!.Login))
        {
            member.Founder = false;
            targetMember.Founder = true;
            _packets.PlayerMsg(session, target.Name + " is now the leader of the guild!", ChatColor.Green);
            _guilds.Save(session.GuildSlot);
        }
    }

    /// <summary>VB6 <c>GuildKick</c>: online members by (partial) name, offline members by exact name.</summary>
    private void Kick(ClientSession session, string name)
    {
        var slot = session.GuildSlot;
        var guild = session.Guild!;

        // VB6 never checked the "Can Kick" permission, so any member could kick anyone but the founder.
        if (!GuildService.HasPermission(session, GuildPermission.Kick))
        {
            BattleMsg(session, "Sorry, your Guild rank is not high enough!", ChatColor.BrightRed);
            return;
        }

        var target = _sessions.FindPlayer(name);
        if (target is null)
        {
            var memberSlot = 0;
            for (var i = 1; i <= GameConstants.MaxGuildMembers; i++)
            {
                if (VbString.Trim(name) == VbString.Trim(guild.Members[i].UserName))
                {
                    memberSlot = i;
                    break;
                }
            }

            if (memberSlot == 0)
            {
                BattleMsg(session, "Could not find " + name + " online or offline in your guild.", ChatColor.BrightRed);
                return;
            }

            // VB6 let the founder be kicked while offline.
            if (guild.Members[memberSlot].Founder)
            {
                BattleMsg(session, "You cannot kick the guild's founder!", ChatColor.BrightRed);
                return;
            }

            _guilds.ClearMember(slot, memberSlot, session);
            BattleMsg(session, "Offline user kicked!", ChatColor.BrightRed);
            return;
        }

        if (target == session)
        {
            BattleMsg(session, "Can't kick yourself!", ChatColor.BrightRed);
            return;
        }

        var tc = target.Character!;
        var targetMemberSlot = tc.GuildMemberId;
        if (targetMemberSlot is < 1 or > GameConstants.MaxGuildMembers)
        {
            return;
        }

        if (session.Character!.GuildFileId != tc.GuildFileId)
        {
            BattleMsg(session, "Player must be in your guild to kick them!", ChatColor.BrightRed);
            return;
        }

        if (guild.Members[targetMemberSlot].Founder)
        {
            BattleMsg(session, "You cannot kick the guild's founder!", ChatColor.BrightRed);
            return;
        }

        _guilds.Detach(target);
        _guilds.ClearMember(slot, targetMemberSlot, target);
        BattleMsg(target, "You have been kicked from the guild!", ChatColor.BrightRed);
        BattleMsg(session, "Player kicked!", ChatColor.BrightRed);
        _persistence.SaveAccount(target);
        SendPlayerData(target);
    }

    /// <summary>VB6 <c>DisbandGuild</c>: founders only. Offline members find out when they next log in.</summary>
    private void Disband(ClientSession session)
    {
        var c = session.Character!;
        var slot = session.GuildSlot;
        if (!_guilds.CheckName(session, c.GuildMemberId, attemptCorrect: false) || GuildService.MemberEntry(session) is not { Founder: true })
        {
            BattleMsg(session, "You're not allowed to do that!", ChatColor.BrightRed);
            return;
        }

        var fileId = c.GuildFileId;
        foreach (var member in _sessions.Playing.Where(s => s.Character!.GuildFileId == fileId).ToList())
        {
            _guilds.Detach(member);
            _persistence.SaveAccount(member);
            SendPlayerData(member);
        }

        _guilds.Disband(slot);
        BattleMsg(session, "Guild disbanded!", ChatColor.BrightGreen);
        _logger.LogInformation("{Name} disbanded guild {FileId}", session.Name, fileId);
    }

    // ---------------------------------------------------------------------------------------------
    // Chat and admin panel
    // ---------------------------------------------------------------------------------------------

    private void HandleGuildChat(ClientSession session, PacketReader reader)
    {
        var message = reader.ReadString();
        if (!session.IsPlaying || message.Any(ch => ch is < ' ' or > '~'))
        {
            return;
        }

        if (session.Character!.GuildFileId <= 0)
        {
            BattleMsg(session, "You need to be in a guild to chat in the Guild channel!", ChatColor.BrightRed);
            return;
        }

        if (session.Guild is not { } guild)
        {
            return;
        }

        _chatLog.LogInformation("[{Tag}] {Name}: {Message}", guild.Tag, session.Name, message);
        _guilds.SayToGuild(session.GuildSlot, session, message);
    }

    /// <summary>VB6 <c>HandleGuildSave</c>: the admin panel's options, member and rank tabs.</summary>
    private void HandleGuildSave(ClientSession session, PacketReader reader)
    {
        var saveType = reader.ReadInt16();
        var sentIndex = reader.ReadInt16();
        if (!session.IsPlaying || saveType == 0 || sentIndex == 0 || session.Guild is not { } guild)
        {
            return;
        }

        switch (saveType)
        {
            case 1:
                if (!GuildService.HasPermission(session, GuildPermission.EditOptions))
                {
                    BattleMsg(session, "You are not allowed to save options.", ChatColor.BrightRed);
                    break;
                }

                guild.Name = reader.ReadString();
                guild.Tag = VbString.ToFixed(reader.ReadString(), GameConstants.GuildTagLength);
                var color = reader.ReadInt16();
                if (color > 0)
                {
                    guild.Color = color;
                }

                var recruitRank = reader.ReadInt16();
                guild.Welcome = VbString.ToFixed(reader.ReadString(), GameConstants.GuildTextLength);
                if (guild.RecruitRank != recruitRank)
                {
                    var ownRank = GuildService.MemberEntry(session)?.Rank ?? 0;
                    if (recruitRank >= ownRank)
                    {
                        BattleMsg(session, "You may not set the Recruit rank above or at your rank.", ChatColor.BrightRed);
                    }
                    else if (recruitRank >= 1)
                    {
                        // VB6 also accepted 0 or less, giving new members a rank with no entry in the rank table.
                        guild.RecruitRank = recruitRank;
                    }
                }

                break;
            case 2:
                if (!GuildService.HasPermission(session, GuildPermission.EditUsers))
                {
                    BattleMsg(session, "You are not allowed to save users.", ChatColor.BrightRed);
                    break;
                }

                // VB6 trusted the member index and rank (runtime errors past the arrays).
                if (sentIndex is < 1 or > GameConstants.MaxGuildMembers)
                {
                    return;
                }

                var rank = reader.ReadInt16();
                if (rank > 0)
                {
                    if (rank <= GameConstants.MaxGuildRanks)
                    {
                        guild.Members[sentIndex].Rank = rank;
                    }
                }
                else
                {
                    BattleMsg(session, "Rank must be set above zero.", ChatColor.BrightRed);
                }

                guild.Members[sentIndex].Comment = VbString.ToFixed(reader.ReadString(), GameConstants.GuildTextLength);
                break;
            case 3:
                if (!GuildService.HasPermission(session, GuildPermission.EditRanks))
                {
                    BattleMsg(session, "You are not allowed to save ranks.", ChatColor.BrightRed);
                    break;
                }

                if (sentIndex is < 1 or > GameConstants.MaxGuildRanks)
                {
                    return;
                }

                guild.Ranks[sentIndex].Name = reader.ReadString();
                for (var i = 1; i <= GameConstants.MaxGuildRankPermissions; i++)
                {
                    guild.Ranks[sentIndex].Permissions[i] = reader.ReadByte();
                }

                break;
        }

        _guilds.SendGuild(toWholeGuild: true, session, session.GuildSlot);

        // VB6 only wrote the changes when the guild was unloaded.
        _guilds.Save(session.GuildSlot);
    }
}
