using Microsoft.Extensions.Logging;
using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Protocol;
using Orake.Common.Storage;
using Orake.Common.Text;
using Orake.GameServer.Networking;

namespace Orake.GameServer.World;

/// <summary>Guild rank permissions (VB6 <c>CheckGuildPermission</c> numbers).</summary>
public enum GuildPermission
{
    OpenAdmin = 1,
    Recruit = 2,
    Kick = 3,
    EditRanks = 4,
    EditUsers = 5,
    EditOptions = 6,
}

/// <summary>
/// Loaded guilds and the guild helpers of VB6 modGuild: one guild slot per player slot (VB6 <c>GuildData</c>),
/// loaded when the first member logs in and unloaded (saved) when the last one leaves.
/// </summary>
public sealed class GuildService
{
    /// <summary>VB6 <c>Guild_Ranks_Premission_Names</c> (1-based).</summary>
    public static readonly string[] PermissionNames =
        ["", "Open Admin", "Can Recruit", "Can Kick", "Can Edit Ranks", "Can Edit Users", "Can Edit Options"];

    /// <summary>VB6 <c>Default_Ranks</c>: the permissions of ranks 1-5 in a new guild (1-based).</summary>
    public static readonly byte[] DefaultRankPermissions = [0, 0, 1, 0, 0, 0, 0];

    private readonly ClientSessions _sessions;
    private readonly GamePackets _packets;
    private readonly PlayerPersistence _persistence;
    private readonly IGuildStore _store;
    private readonly MainServerLink _mainServer;
    private readonly ILogger<GuildService> _logger;
    private readonly Guild?[] _slots;

    /// <summary>File ids of disbanded guilds, so a load still in flight or a new guild doesn't bring them back.</summary>
    private readonly HashSet<int> _disbandedIds = [];

    public GuildService(
        ClientSessions sessions,
        GamePackets packets,
        PlayerPersistence persistence,
        IGuildStore store,
        MainServerLink mainServer,
        ILogger<GuildService> logger)
    {
        _sessions = sessions;
        _packets = packets;
        _persistence = persistence;
        _store = store;
        _mainServer = mainServer;
        _logger = logger;
        _slots = new Guild?[sessions.Capacity + 1];
    }

    public Guild? this[int slot] => slot >= 1 && slot < _slots.Length ? _slots[slot] : null;

    public IGuildStore Store => _store;

    // ---------------------------------------------------------------------------------------------
    // Slots
    // ---------------------------------------------------------------------------------------------

    /// <summary>The slot holding the guild with this file id, or 0.</summary>
    public int FindLoaded(int fileId)
    {
        for (var i = 1; i < _slots.Length; i++)
        {
            if (_slots[i] is { InUse: true } g && g.FileId == fileId)
            {
                return i;
            }
        }

        return 0;
    }

    /// <summary>VB6 <c>FindOpenGuildSlot</c>.</summary>
    public int FindOpenSlot()
    {
        for (var i = 1; i < _slots.Length; i++)
        {
            if (_slots[i] is null)
            {
                return i;
            }
        }

        return 0;
    }

    public void Put(int slot, Guild guild)
    {
        _slots[slot] = guild;
        _disbandedIds.Remove(guild.FileId);
    }

    /// <summary>Sets the player's guild slot (0 = none).</summary>
    public void Attach(ClientSession session, int slot)
    {
        session.GuildSlot = slot;
        session.Guild = this[slot];
    }

    /// <summary>Clears the character's guild membership and the player's guild slot.</summary>
    public void Detach(ClientSession session)
    {
        var c = session.Character!;
        c.GuildFileId = 0;
        c.GuildMemberId = 0;
        Attach(session, 0);
    }

    /// <summary>Ids that must not be handed to a new guild: loaded guilds and guilds whose file may still exist.</summary>
    public IReadOnlyCollection<int> TakenIds()
    {
        var ids = new HashSet<int>(_disbandedIds);
        ids.UnionWith(_slots.OfType<Guild>().Select(g => g.FileId));
        return ids;
    }

    public bool IsDisbanded(int fileId) => _disbandedIds.Contains(fileId);

    /// <summary>VB6 <c>SaveGuild</c>: stores the guild and relays it to the other game servers.</summary>
    public void Save(int slot)
    {
        if (this[slot] is not { } guild || guild.FileId == 0)
        {
            return;
        }

        Observe(_store.SaveAsync(guild), guild.FileId);
        _mainServer.SendGuild(slot, guild);
    }

    /// <summary>VB6 <c>UnloadGuildSlot</c>: saves the guild and frees its slot.</summary>
    public void Unload(int slot)
    {
        if (this[slot] is null)
        {
            return;
        }

        Save(slot);
        _slots[slot] = null;
    }

    /// <summary>VB6 <c>CheckUnloadGuild</c>: unloads the guild when none of its members is playing.</summary>
    public void UnloadIfUnused(int slot)
    {
        if (this[slot] is not { } guild)
        {
            return;
        }

        if (!_sessions.Playing.Any(s => s.Character!.GuildFileId == guild.FileId))
        {
            Unload(slot);
        }
    }

    /// <summary>Removes a disbanded guild from memory and disk (VB6 unloaded it, then deleted the file).</summary>
    public void Disband(int slot)
    {
        if (this[slot] is not { } guild)
        {
            return;
        }

        _slots[slot] = null;
        _disbandedIds.Add(guild.FileId);
        Observe(_store.DeleteAsync(guild.FileId), guild.FileId);
    }

    // ---------------------------------------------------------------------------------------------
    // Membership checks
    // ---------------------------------------------------------------------------------------------

    /// <summary>The player's own member entry (by <c>GuildMemberId</c>), or null if out of range.</summary>
    public static GuildMember? MemberEntry(ClientSession session) =>
        session.Guild is { } guild && session.Character is { GuildMemberId: >= 1 and <= GameConstants.MaxGuildMembers } c
            ? guild.Members[c.GuildMemberId]
            : null;

    public static bool SameLogin(string a, string b) =>
        string.Equals(VbString.TrimToNull(a), VbString.TrimToNull(b), StringComparison.OrdinalIgnoreCase);

    /// <summary>VB6 <c>CheckGuildPermission</c>. Founders may do everything.</summary>
    public static bool HasPermission(ClientSession session, GuildPermission permission)
    {
        if (session.Guild is not { } guild || MemberEntry(session) is not { } member || !SameLogin(member.UserLogin, session.Account!.Login))
        {
            return false;
        }

        if (member.Founder)
        {
            return true;
        }

        // VB6 indexed the rank table with whatever rank was stored; an out-of-range rank now means no rights.
        return member.Used && member.Rank is >= 1 and <= GameConstants.MaxGuildRanks
                           && guild.Ranks[member.Rank].Permissions[(int)permission] == 1;
    }

    /// <summary>
    /// VB6 <c>GuildCheckName</c>: whether the member entry belongs to this player. With
    /// <paramref name="attemptCorrect"/>, looks the player up by login and fixes the member id, or removes the
    /// player from the guild if they are no longer listed.
    /// </summary>
    public bool CheckName(ClientSession session, int memberSlot, bool attemptCorrect)
    {
        var c = session.Character;
        if (c is null || c.GuildFileId == 0 || session.Guild is not { } guild || !session.IsPlaying || memberSlot == 0)
        {
            return false;
        }

        if (memberSlot is >= 1 and <= GameConstants.MaxGuildMembers && SameLogin(guild.Members[memberSlot].UserLogin, session.Account!.Login))
        {
            return true;
        }

        if (!attemptCorrect)
        {
            return false;
        }

        for (var i = 1; i <= GameConstants.MaxGuildMembers; i++)
        {
            if (SameLogin(guild.Members[i].UserLogin, session.Account!.Login))
            {
                c.GuildMemberId = i;
                _persistence.SaveAccount(session);
                return true;
            }
        }

        Detach(session);
        _persistence.SaveAccount(session);
        _packets.BattleMsg(session, "We can't seem to find you in the guild's member list. This could mean:", ChatColor.BrightRed);
        _packets.BattleMsg(session, "1) You have been kicked out of the guild.", ChatColor.BrightRed);
        _packets.BattleMsg(session, "2) Your guild was deleted and registered under another name.", ChatColor.BrightRed);
        return false;
    }

    /// <summary>VB6 <c>ClearGuildMemberSlot</c>: frees a member entry, saves, and updates the guild's players.</summary>
    public void ClearMember(int slot, int memberSlot, ClientSession updateFor)
    {
        if (this[slot] is not { } guild || memberSlot is < 1 or > GameConstants.MaxGuildMembers)
        {
            return;
        }

        var member = guild.Members[memberSlot];
        member.Used = false;
        member.UserLogin = string.Empty;
        member.UserName = string.Empty;
        member.Rank = 0;
        member.Comment = VbString.ToFixed(string.Empty, GameConstants.GuildTextLength);
        member.Founder = false;
        member.Online = false;
        Save(slot);
        SendGuild(toWholeGuild: true, updateFor, slot);
    }

    // ---------------------------------------------------------------------------------------------
    // Login and logout
    // ---------------------------------------------------------------------------------------------

    /// <summary>VB6 <c>GuildLoginCheck</c>: loads the player's guild (if needed) and checks they are still in it.</summary>
    public async Task LoginCheckAsync(ClientSession session)
    {
        var c = session.Character;
        if (c is null || c.GuildFileId == 0)
        {
            return;
        }

        var fileId = c.GuildFileId;
        var slot = FindLoaded(fileId);
        var loadedHere = false;
        if (slot == 0)
        {
            var guild = IsDisbanded(fileId) ? null : await _store.LoadAsync(fileId);
            if (!_sessions.IsCurrent(session) || !session.IsPlaying || session.Character != c || c.GuildFileId != fileId)
            {
                return;
            }

            // Another member's login may have loaded it meanwhile, or it may have been disbanded.
            slot = FindLoaded(fileId);
            if (slot == 0)
            {
                if (guild is null || IsDisbanded(fileId))
                {
                    Detach(session);
                    _persistence.SaveAccount(session);
                    _packets.BattleMsg(session, "Your guild was deleted. Sorry!", ChatColor.BrightRed);
                    return;
                }

                slot = FindOpenSlot();
                if (slot > 0)
                {
                    guild.InUse = true;
                    foreach (var member in guild.Members.Skip(1))
                    {
                        member.Online = false;
                    }

                    Put(slot, guild);
                    loadedHere = true;
                }
            }
        }

        Attach(session, slot);
        if (c.GuildMemberId == 0)
        {
            c.GuildMemberId = 1;
        }

        if (!CheckName(session, c.GuildMemberId, attemptCorrect: true))
        {
            if (loadedHere)
            {
                Unload(slot);
                return;
            }
        }

        if (c.GuildFileId > 0 && session.Guild is { } loaded && MemberEntry(session) is { } entry)
        {
            entry.Online = true;
            SendGuild(toWholeGuild: true, session, slot);
            var welcome = VbString.TrimToNull(loaded.Welcome);
            if (welcome.Length > 0)
            {
                _packets.PlayerMsg(session, "Guild Welcome: " + welcome, ChatColor.Blue);
            }

            // VB6 sent the player's data before the guild was loaded; resend it so the guild name shows.
            _sessions.SendToMap(c.Map, _packets.PlayerData(session));
        }
    }

    /// <summary>VB6 LeftGame: the member goes offline, and the guild unloads when no member is left.</summary>
    public void PlayerLeft(ClientSession session)
    {
        if (session.Character is not { GuildFileId: > 0 } || session.GuildSlot == 0)
        {
            return;
        }

        if (MemberEntry(session) is { } member)
        {
            member.Online = false;
        }

        UnloadIfUnused(session.GuildSlot);
    }

    // ---------------------------------------------------------------------------------------------
    // Packets
    // ---------------------------------------------------------------------------------------------

    /// <summary>VB6 <c>SendGuild</c>: the guild panel data, to the player or to every member in game.</summary>
    public void SendGuild(bool toWholeGuild, ClientSession session, int slot)
    {
        if (this[slot] is not { } guild)
        {
            return;
        }

        var p = ClientSessions.Packet(ServerPacket.SendGuild, 16 * 1024);
        p.WriteString(guild.Name);
        p.WriteString(guild.Tag);
        p.WriteInt16(guild.Color);
        p.WriteString(guild.Welcome);
        p.WriteInt16(guild.RecruitRank);
        for (var i = 1; i <= GameConstants.MaxGuildMembers; i++)
        {
            var member = guild.Members[i];
            p.WriteString(member.UserName);
            p.WriteInt16(member.Rank);
            p.WriteString(member.Comment);
            // VB6 passed the Boolean to WriteByte, which overflows when True.
            p.WriteBool(member.Online);
        }

        for (var i = 1; i <= GameConstants.MaxGuildRanks; i++)
        {
            var rank = guild.Ranks[i];
            p.WriteString(rank.Name);
            for (var b = 1; b <= GameConstants.MaxGuildRankPermissions; b++)
            {
                p.WriteByte(rank.Permissions[b]);
                p.WriteString(PermissionNames[b]);
            }
        }

        if (toWholeGuild)
        {
            SendToGuild(guild, p);
        }
        else
        {
            ClientSessions.SendTo(session, p);
        }
    }

    /// <summary>VB6 <c>SendDataToGuild</c>: every player in game whose character is in the guild.</summary>
    public void SendToGuild(Guild guild, PacketWriter packet)
    {
        foreach (var s in _sessions.Playing.Where(s => s.Character!.GuildFileId == guild.FileId).ToList())
        {
            ClientSessions.SendTo(s, packet);
        }
    }

    /// <summary>VB6 <c>SayMsg_Guild</c>: guild chat (channel 3, prefixed with the guild tag).</summary>
    public void SayToGuild(int slot, ClientSession speaker, string message)
    {
        if (this[slot] is not { } guild)
        {
            return;
        }

        var prefix = "[" + guild.Tag + "] ";
        var p = ClientSessions.Packet(ServerPacket.SayMsg, 19 + speaker.Name.Length + prefix.Length + message.Length);
        p.WriteString(speaker.Name);
        p.WriteByte(speaker.Access);
        p.WriteByte(speaker.Account!.IsMember);
        p.WriteString(message);
        p.WriteByte(3);
        p.WriteString(prefix);
        SendToGuild(guild, p);
    }

    /// <summary>VB6 <c>ToggleGuildAdmin</c>.</summary>
    public static void ToggleAdmin(ClientSession session, bool open)
    {
        var p = ClientSessions.Packet(ServerPacket.AdminGuild, 5);
        p.WriteBool(open);
        ClientSessions.SendTo(session, p);
    }

    /// <summary>VB6 <c>SendGuildInvite</c>.</summary>
    public static void SendInvite(ClientSession to, ClientSession inviter, Guild guild)
    {
        var p = ClientSessions.Packet(ServerPacket.GuildInvite, 64);
        p.WriteString(VbString.Trim(inviter.Character!.Name));
        p.WriteString(VbString.Trim(guild.Name));
        ClientSessions.SendTo(to, p);
    }

    private async void Observe(Task save, int fileId)
    {
        try
        {
            await save;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to store guild {FileId}", fileId);
        }
    }
}
