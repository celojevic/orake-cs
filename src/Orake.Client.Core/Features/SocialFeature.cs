using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Protocol;
using Orake.Common.Text;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.Core.Features;

/// <summary>The guild commands sent with GuildCommand (VB6 <c>/guild</c> in <c>modInput</c>).</summary>
public enum GuildCommandType : short
{
    Make = 1,
    Invite = 2,
    Leave = 3,
    Admin = 4,
    View = 5,
    Accept = 6,
    Decline = 7,
    Founder = 8,
    Kick = 9,
    Disband = 10,
}

/// <summary>What a guild admin save changes (VB6 <c>GuildSave</c> SaveType).</summary>
public enum GuildSaveType : short
{
    Options = 1,
    Member = 2,
    Rank = 3,
}

/// <summary>Friends, blocked players and guilds (VB6 friends system, <c>modGuild</c>).</summary>
public sealed class SocialFeature(GameClient client) : ClientFeature(client)
{
    /// <summary>The friend list arrived (VB6 refilled <c>frmMain.lstFriendslist</c>).</summary>
    public event Action? FriendsListChanged;

    /// <summary>The block list arrived.</summary>
    public event Action? BlockListChanged;

    /// <summary>Guild data arrived (VB6 <c>frmGuildAdmin.Load_Guild_Admin</c>).</summary>
    public event Action? GuildChanged;

    /// <summary>Open (true) or close the guild admin window (VB6 <c>frmGuildAdmin.visible</c>).</summary>
    public event Action<bool>? GuildAdminToggled;

    /// <summary>
    /// Someone invited us to their guild: (inviter, guild name). VB6 showed a yes/no dialogue; answer with
    /// <see cref="AcceptGuildInvite"/> or <see cref="DeclineGuildInvite"/>.
    /// </summary>
    public event Action<string, string>? GuildInvited;

    public override void Register()
    {
        Handle(ServerPacket.FriendsList, HandleFriendsList);
        Handle(ServerPacket.PlayerBlock, HandlePlayerBlock);
        Handle(ServerPacket.SendGuild, HandleSendGuild);
        Handle(ServerPacket.AdminGuild, HandleAdminGuild);
        Handle(ServerPacket.GuildInvite, HandleGuildInvite);
    }

    // ---- Friends and blocks (VB6 modClientTCP) ----

    /// <summary>VB6 <c>AddFriend</c>.</summary>
    public void SendAddFriend(string name) => SendName(ClientPacket.AddFriend, name);

    /// <summary>VB6 <c>RemoveFriend</c>.</summary>
    public void SendRemoveFriend(string name) => SendName(ClientPacket.RemoveFriend, name);

    /// <summary>Asks for the friend list with who's online (VB6 <c>UpdateFriendList</c>).</summary>
    public void SendUpdateFriendList()
    {
        var p = Packet(ClientPacket.FriendsList, 8);
        p.WriteByte(1);
        Send(p);
    }

    /// <summary>Asks for the friend list as a chat message (VB6 <c>SendFriendList</c>).</summary>
    public void SendFriendList() => Send(Packet(ClientPacket.FriendList, 4));

    /// <summary>Removes every friend (VB6 <c>SendClearFriend</c>).</summary>
    public void SendClearFriend() => Send(Packet(ClientPacket.ClearFriend, 4));

    /// <summary>VB6 <c>SendAddBlock</c>.</summary>
    public void SendAddBlock(string name) => SendName(ClientPacket.AddBlock, name);

    /// <summary>VB6 <c>SendRemoveBlock</c>.</summary>
    public void SendRemoveBlock(string name) => SendName(ClientPacket.RemoveBlock, name);

    /// <summary>Asks for the block list as a chat message (VB6 <c>SendBlockList</c>).</summary>
    public void SendBlockList() => Send(Packet(ClientPacket.BlockList, 4));

    /// <summary>Asks about a player (VB6 <c>SendPlayerInfoRequest</c>, /info; the server ignores it, as VB6 did).</summary>
    public void SendPlayerInfoRequest(string name) => SendName(ClientPacket.PlayerInfoRequest, name);

    /// <summary>
    /// VB6 <c>SendTargetRequest</c>: 1 for a player target, 2 for an NPC, then the target number. The server ignores
    /// it, as VB6 did. (VB6 wrote no kind at all for other target types; 0 is written instead.)
    /// </summary>
    public void SendTargetRequest(TargetType targetType, int target)
    {
        var p = Packet(ClientPacket.SendTargetRequest, 12);
        p.WriteInt32(targetType switch
        {
            TargetType.Player => 1,
            TargetType.Npc => 2,
            _ => 0,
        });
        p.WriteInt32(target);
        Send(p);
    }

    // ---- Guilds (VB6 modGuild) ----

    /// <summary>VB6 <c>GuildCommand</c>.</summary>
    public void SendGuildCommand(GuildCommandType command, string text = "", string text2 = "")
    {
        var p = Packet(ClientPacket.GuildCommand, text.Length + text2.Length + 14);
        p.WriteInt16((short)command);
        p.WriteString(text);
        p.WriteString(text2);
        Send(p);
    }

    public void MakeGuild(string name, string tag) => SendGuildCommand(GuildCommandType.Make, name, tag);

    public void InviteToGuild(string name) => SendGuildCommand(GuildCommandType.Invite, name);

    public void LeaveGuild() => SendGuildCommand(GuildCommandType.Leave);

    public void OpenGuildAdmin() => SendGuildCommand(GuildCommandType.Admin);

    /// <summary>Lists members: "online" (the default), "all" or "offline".</summary>
    public void ViewGuild(string filter = "") => SendGuildCommand(GuildCommandType.View, filter);

    public void AcceptGuildInvite() => SendGuildCommand(GuildCommandType.Accept);

    public void DeclineGuildInvite() => SendGuildCommand(GuildCommandType.Decline);

    public void TransferGuildFounder(string name) => SendGuildCommand(GuildCommandType.Founder, name);

    public void KickFromGuild(string name) => SendGuildCommand(GuildCommandType.Kick, name);

    public void DisbandGuild() => SendGuildCommand(GuildCommandType.Disband);

    /// <summary>
    /// Saves part of <c>State.Social.Guild</c> from the guild admin window (VB6 <c>GuildSave</c>):
    /// <paramref name="index"/> is 1 for options, else the member or rank number. Does nothing for index 0, like VB6.
    /// </summary>
    public void SendGuildSave(GuildSaveType saveType, int index)
    {
        if (index == 0)
        {
            return;
        }

        var guild = State.Social.Guild;
        var p = Packet(ClientPacket.SaveGuild, 512);
        p.WriteInt16((short)saveType);
        p.WriteInt16((short)index);
        switch (saveType)
        {
            case GuildSaveType.Options:
                p.WriteString(guild.Name);
                p.WriteString(guild.Tag);
                p.WriteInt16(guild.Color);
                p.WriteInt16(guild.RecruitRank);
                p.WriteString(guild.Welcome);
                break;
            case GuildSaveType.Member when index <= MaxGuildMembers:
                p.WriteInt16(guild.Members[index].Rank);
                p.WriteString(guild.Members[index].Comment);
                break;
            case GuildSaveType.Rank when index <= MaxGuildRanks:
                p.WriteString(guild.Ranks[index].Name);
                for (var i = 1; i <= MaxGuildRankPermissions; i++)
                {
                    p.WriteByte(guild.Ranks[index].Permissions[i]);
                }

                break;
        }

        Send(p);
    }

    private void SendName(ClientPacket id, string name)
    {
        var p = Packet(id, name.Length + 8);
        p.WriteString(name);
        Send(p);
    }

    // ---- Handlers ----

    /// <summary>
    /// The friend count, then a (server, label) pair per friend. Both the VB6 and the C# server only write pairs for
    /// the friends that are set, while the VB6 client read <c>MAX_FRIENDS</c> pairs; the rest read as empty, which is
    /// what reading stops at here.
    /// </summary>
    private void HandleFriendsList(PacketReader r)
    {
        var social = State.Social;
        social.FriendCount = r.ReadInt32();
        Array.Fill(social.Friends, string.Empty);
        Array.Clear(social.FriendServers);
        if (social.FriendCount != 0)
        {
            for (var i = 1; i <= MaxPlayerFriends && r.Remaining > 0; i++)
            {
                social.FriendServers[i] = r.ReadByte();
                social.Friends[i] = VbString.Trim(r.ReadString());
            }
        }

        FriendsListChanged?.Invoke();
    }

    /// <summary>
    /// The block list. VB6 read <c>MAX_DATA_REVISION</c> (9) names, a slip for <c>MAX_FRIENDS</c>; the servers send
    /// exactly 9, so 9 are read.
    /// </summary>
    private void HandlePlayerBlock(PacketReader r)
    {
        const int sentNames = 9;
        var blocked = State.Social.BlockedPlayers;
        for (var i = 1; i <= sentNames; i++)
        {
            blocked[i] = VbString.TrimToNull(r.ReadString());
        }

        BlockListChanged?.Invoke();
    }

    private void HandleSendGuild(PacketReader r)
    {
        var guild = new Guild
        {
            InUse = true,
            Name = r.ReadString(),
            Tag = VbString.ToFixed(r.ReadString(), GuildTagLength),
            Color = r.ReadInt16(),
            Welcome = VbString.ToFixed(r.ReadString(), GuildTextLength),
            RecruitRank = r.ReadInt16(),
        };

        for (var i = 1; i <= MaxGuildMembers; i++)
        {
            var member = guild.Members[i];
            member.UserName = r.ReadString();
            member.Rank = r.ReadInt16();
            member.Comment = r.ReadString();
            member.Online = r.ReadByte() != 0;
            member.Used = VbString.TrimToNull(member.UserName).Length > 0;
        }

        var names = State.Social.GuildPermissionNames;
        for (var i = 1; i <= MaxGuildRanks; i++)
        {
            var rank = guild.Ranks[i];
            rank.Name = r.ReadString();
            for (var b = 1; b <= MaxGuildRankPermissions; b++)
            {
                rank.Permissions[b] = r.ReadByte();
                names[i, b] = r.ReadString();
            }

            rank.Used = VbString.TrimToNull(rank.Name).Length > 0;
        }

        if (r.HasFailed)
        {
            Client.Log("Guild data was truncated; ignoring it.");
            return;
        }

        State.Social.Guild = guild;
        if (State.Me is { } me)
        {
            me.GuildName = guild.Name;
            me.GuildTag = guild.Tag;
            me.GuildColor = guild.Color;
        }

        GuildChanged?.Invoke();
    }

    private void HandleAdminGuild(PacketReader r)
    {
        var open = r.ReadByte() == 1;
        State.Social.GuildAdminOpen = open;
        GuildAdminToggled?.Invoke(open);
    }

    private void HandleGuildInvite(PacketReader r)
    {
        var inviter = r.ReadString();
        var guildName = r.ReadString();
        GuildInvited?.Invoke(inviter, guildName);
    }
}
