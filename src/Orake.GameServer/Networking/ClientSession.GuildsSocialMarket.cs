using Orake.Common.Game;

namespace Orake.GameServer.Networking;

/// <summary>Guild state of a player (VB6 <c>tempplayer.tmpGuildSlot</c> / <c>tmpGuildInvite*</c>).</summary>
public sealed partial class ClientSession
{
    /// <summary>The loaded guild at <see cref="GuildSlot"/>, or null. Set only by the guild service.</summary>
    public Guild? Guild;

    /// <summary>Guild slot and file id of a pending invitation (0 = none).</summary>
    public int GuildInviteSlot;
    public int GuildInviteId;
}
