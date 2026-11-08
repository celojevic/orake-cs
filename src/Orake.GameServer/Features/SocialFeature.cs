using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Protocol;
using Orake.Common.Storage;
using Orake.Common.Text;
using Orake.GameServer.Networking;
using Orake.GameServer.World;

namespace Orake.GameServer.Features;

/// <summary>
/// The friend list (per character) and the block list (per account): VB6 HandleAddFriend, HandleRemoveFriend,
/// HandleUpdateFriendList, HandleFriendList, HandleClearFriend, HandleAddBlock, HandleRemoveBlock, HandleBlockList.
/// </summary>
public sealed class SocialFeature : IGameFeature
{
    private readonly ClientSessions _sessions;
    private readonly GamePackets _packets;
    private readonly MainServerLink _mainServer;
    private readonly ICharacterNameRegistry _names;

    public SocialFeature(ClientSessions sessions, GamePackets packets, MainServerLink mainServer, ICharacterNameRegistry names)
    {
        _sessions = sessions;
        _packets = packets;
        _mainServer = mainServer;
        _names = names;
    }

    public void Register(ClientPacketRouter router)
    {
        router.Register(ClientPacket.FriendsList, (session, _) => SendFriendsList(session));
        router.Register(ClientPacket.AddFriend, HandleAddFriendAsync);
        router.Register(ClientPacket.RemoveFriend, HandleRemoveFriend);
        router.Register(ClientPacket.FriendList, HandleFriendList);
        router.Register(ClientPacket.ClearFriend, HandleClearFriend);
        router.Register(ClientPacket.AddBlock, HandleAddBlock);
        router.Register(ClientPacket.RemoveBlock, HandleRemoveBlock);
        router.Register(ClientPacket.BlockList, HandleBlockList);
    }

    private void SendFriendsList(ClientSession session)
    {
        if (session.Character is not null)
        {
            _packets.FriendsList(session, _mainServer.FindCharacterServer);
        }
    }

    private async Task HandleAddFriendAsync(ClientSession session, PacketReader reader)
    {
        var friendName = reader.ReadString();
        if (session.Character is not { } c)
        {
            return;
        }

        if (friendName == session.Name)
        {
            _packets.PlayerMsg(session, "You can't add yourself!", ChatColor.BrightRed);
            return;
        }

        var exists = await _names.IsTakenAsync(friendName);
        if (!_sessions.IsCurrent(session) || session.Character != c)
        {
            return;
        }

        if (!exists)
        {
            _packets.PlayerMsg(session, "That player doesn't exist!", ChatColor.BrightRed);
            return;
        }

        if (_sessions.FindPlayer(friendName) is null)
        {
            _packets.PlayerMsg(session, "That player is offline!", ChatColor.BrightRed);
            return;
        }

        if (c.AmountOfFriends >= GameConstants.MaxPlayerFriends)
        {
            _packets.PlayerMsg(session, "Friend list is full!", ChatColor.BrightRed);
            return;
        }

        // VB6 stopped at the first empty entry, so a name listed after a gap could be added twice.
        var wanted = VbString.TrimToNull(friendName);
        if (c.Friends.Skip(1).Any(f => VbString.TrimToNull(f) == friendName))
        {
            _packets.PlayerMsg(session, friendName + " is already your friend!", ChatColor.BrightRed);
            return;
        }

        var free = Array.FindIndex(c.Friends, 1, f => VbString.TrimToNull(f).Length == 0);
        if (free < 1)
        {
            _packets.PlayerMsg(session, "Friend list is full!", ChatColor.BrightRed);
            return;
        }

        c.Friends[free] = VbString.ToFixed(wanted, GameConstants.NameLength);
        c.AmountOfFriends++;
        _packets.PlayerMsg(session, "You added " + friendName + " to your friend list!", ChatColor.Yellow);
        SendFriendsList(session);
    }

    private void HandleRemoveFriend(ClientSession session, PacketReader reader)
    {
        var friendName = reader.ReadString();
        if (session.Character is not { } c || friendName.Length == 0)
        {
            return;
        }

        var wanted = VbString.TrimToNull(friendName);
        for (var i = 1; i <= GameConstants.MaxPlayerFriends; i++)
        {
            if (VbString.TrimToNull(c.Friends[i]) == wanted)
            {
                c.Friends[i] = VbString.ToFixed(string.Empty, GameConstants.NameLength);
                c.AmountOfFriends--;
                _packets.PlayerMsg(session, "You deleted " + friendName + " from your friend list!", ChatColor.Yellow);
                break;
            }
        }

        SendFriendsList(session);
    }

    private void HandleFriendList(ClientSession session, PacketReader reader)
    {
        if (!session.IsPlaying)
        {
            return;
        }

        var names = session.Character!.Friends.Skip(1).Select(VbString.TrimToNull).Where(n => n.Length > 0).ToList();
        _packets.PlayerMsg(session, "Friend List: " + (names.Count > 0 ? string.Join(", ", names) : "None"), ChatColor.Yellow);
    }

    private void HandleClearFriend(ClientSession session, PacketReader reader)
    {
        if (!session.IsPlaying)
        {
            return;
        }

        var c = session.Character!;
        for (var i = 1; i <= GameConstants.MaxPlayerFriends; i++)
        {
            c.Friends[i] = VbString.ToFixed(string.Empty, GameConstants.NameLength);
        }

        c.AmountOfFriends = 0;
        SendFriendsList(session);
    }

    private void HandleAddBlock(ClientSession session, PacketReader reader)
    {
        var name = reader.ReadString();
        if (!session.IsPlaying)
        {
            return;
        }

        if (_sessions.FindPlayer(VbString.Trim(name)) is not { } target)
        {
            _packets.PlayerMsg(session, "Player is not online.", ChatColor.Red);
            return;
        }

        if (target.Access > 0)
        {
            _packets.PlayerMsg(session, "You cannot block this person.", ChatColor.Red);
            return;
        }

        var blocked = session.Account!.BlockedPlayers;
        if (blocked.Skip(1).Any(b => string.Equals(VbString.Trim(b), VbString.Trim(name), StringComparison.OrdinalIgnoreCase)))
        {
            _packets.PlayerMsg(session, "Player already added.", ChatColor.Red);
            return;
        }

        for (var i = 1; i <= GameConstants.MaxPlayerFriends; i++)
        {
            if (VbString.TrimToNull(blocked[i]).Length == 0)
            {
                blocked[i] = VbString.ToFixed(VbString.Trim(name), GameConstants.AccountLength);
                _packets.PlayerMsg(session, "Player added to block list.", ChatColor.Green);
                _packets.PlayerBlock(session);
                return;
            }
        }

        _packets.PlayerMsg(session, "Block list is full.", ChatColor.Red);
    }

    private void HandleRemoveBlock(ClientSession session, PacketReader reader)
    {
        var name = reader.ReadString();
        if (!session.IsPlaying)
        {
            return;
        }

        var blocked = session.Account!.BlockedPlayers;
        for (var i = 1; i <= GameConstants.MaxPlayerFriends; i++)
        {
            if (string.Equals(VbString.TrimToNull(blocked[i]), VbString.TrimToNull(name), StringComparison.OrdinalIgnoreCase))
            {
                blocked[i] = VbString.ToFixed(string.Empty, GameConstants.AccountLength);
                _packets.PlayerMsg(session, "Player removed from block list.", ChatColor.Green);
                _packets.PlayerBlock(session);
                return;
            }
        }

        _packets.PlayerMsg(session, "Can't find player.", ChatColor.Green);
    }

    private void HandleBlockList(ClientSession session, PacketReader reader)
    {
        if (session.Account is not { } account)
        {
            return;
        }

        var names = account.BlockedPlayers.Skip(1).Select(VbString.TrimToNull).Where(n => n.Length > 0).ToList();
        _packets.PlayerMsg(session, "Block List: " + (names.Count > 0 ? string.Join(", ", names) : "None"), ChatColor.Yellow);
    }
}
