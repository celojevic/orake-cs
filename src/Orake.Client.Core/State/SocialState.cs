using Orake.Common.Game;
using Orake.Common.Text;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.Core.State;

/// <summary>Chat: the chat box, whispers, chat bubbles and the boss banner (VB6 <c>AddText</c>, <c>chatBubble()</c>, <c>BossMsg</c>).</summary>
public sealed class ChatState
{
    /// <summary>How many chat box lines are kept.</summary>
    public const int MaxLines = 200;

    /// <summary>VB6 <c>MAX_BYTE</c>: the chat bubble array size.</summary>
    public const int MaxChatBubbles = 255;

    public ChatState()
    {
        for (var i = 0; i < Bubbles.Length; i++)
        {
            Bubbles[i] = new ChatBubble();
        }
    }

    /// <summary>The chat box, oldest first (VB6 <c>AddText</c> into the chat text box).</summary>
    public List<ChatLine> Lines { get; } = new();

    /// <summary>Who whispered us last, for the /r command (VB6 <c>lastWhisper</c>).</summary>
    public string LastWhisper { get; set; } = string.Empty;

    /// <summary>Chat bubbles over players and NPCs, 1-based (VB6 <c>chatBubble()</c>).</summary>
    public ChatBubble[] Bubbles { get; } = new ChatBubble[MaxChatBubbles + 1];

    /// <summary>VB6 <c>chatBubbleIndex</c>.</summary>
    public int BubbleIndex { get; set; }

    /// <summary>The banner shown across the screen (VB6 <c>BossMsg</c>).</summary>
    public BossMessage Boss { get; } = new();
}

/// <summary>A line in the chat box.</summary>
public readonly record struct ChatLine(string Text, ChatColor Color);

/// <summary>VB6 <c>ChatBubbleRec</c>; <see cref="Created"/> is <see cref="Environment.TickCount64"/> when it was set.</summary>
public sealed class ChatBubble
{
    public int Target;
    public TargetType TargetType;
    public string Message = string.Empty;
    public ChatColor Color;
    public long Created;
    public bool Active;
}

public sealed class BossMessage
{
    public string Message = string.Empty;
    public ChatColor Color;

    /// <summary><see cref="Environment.TickCount64"/> when it arrived (VB6 <c>BossMsg.Created</c>).</summary>
    public long Created;
}

/// <summary>Friends, the block list and our guild.</summary>
public sealed class SocialState
{
    /// <summary>How many friends the server says we have (VB6 <c>AmountofFriends</c>).</summary>
    public int FriendCount { get; set; }

    /// <summary>
    /// The friend list as sent, 1-based: the name with the server label (e.g. "Bob [PvE 1]"), or empty when that
    /// friend isn't online anywhere (VB6 <c>frmMain.lstFriendslist</c>).
    /// </summary>
    public string[] Friends { get; } = OneBasedStrings(MaxPlayerFriends, string.Empty);

    /// <summary>The server each friend is on (0 = offline), 1-based (VB6 <c>FriendServer()</c>).</summary>
    public byte[] FriendServers { get; } = new byte[MaxPlayerFriends + 1];

    /// <summary>The names of the friends who are online, as the VB6 list box showed them.</summary>
    public IEnumerable<string> OnlineFriends => Friends.Skip(1).Where(f => f.Length > 0);

    /// <summary>Players whose chat we ignore, 1-based (VB6 <c>TempPlayer(MyIndex).PlayerBlock()</c>).</summary>
    public string[] BlockedPlayers { get; } = OneBasedStrings(MaxPlayerFriends, string.Empty);

    /// <summary>Our guild as last sent by the server (VB6 <c>GuildData</c>); <see cref="Guild.InUse"/> is set once data arrived.</summary>
    public Guild Guild { get; set; } = new();

    /// <summary>The permission names per rank, [rank, permission] (VB6 <c>Guild_Ranks().RankPermissionName()</c>).</summary>
    public string[,] GuildPermissionNames { get; } = new string[MaxGuildRanks + 1, MaxGuildRankPermissions + 1];

    /// <summary>The guild admin window is open (VB6 <c>frmGuildAdmin.visible</c>).</summary>
    public bool GuildAdminOpen { get; set; }

    public bool IsBlocked(string name)
    {
        var wanted = VbString.TrimToNull(name);
        return wanted.Length > 0 && BlockedPlayers.Skip(1).Any(b =>
            string.Equals(VbString.TrimToNull(b), wanted, StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>What the staff windows show.</summary>
public sealed class AdminState
{
    /// <summary>Players online, from the admin panel (VB6 <c>frmAdminPanel.lstPlayers</c>).</summary>
    public List<string> PanelPlayers { get; } = new();

    /// <summary>Map names, 1-based (VB6 <c>frmMapReport.lstMaps</c>).</summary>
    public string[] MapReport { get; } = OneBasedStrings(MaxMaps, string.Empty);
}

/// <summary>Connection and session odds and ends: ping, the game clock, screen effects, captcha, logout delay.</summary>
public sealed class SessionState
{
    /// <summary>The last measured round trip in milliseconds (VB6 <c>Ping</c>), or -1 before the first.</summary>
    public long Ping { get; set; } = -1;

    /// <summary>When the last ping was sent (VB6 <c>PingStart</c>).</summary>
    public long PingStart { get; set; }

    // The game clock (VB6 GameHours, GameMinutes, GameSeconds, GameSecondsPerSecond).
    public int GameHours { get; set; }

    public int GameMinutes { get; set; }

    public int GameSeconds { get; set; }

    public int GameSecondsPerSecond { get; set; }

    /// <summary>Seconds left in the capture the flag / deathmatch round (VB6 <c>Ctftime</c>).</summary>
    public int CtfTime { get; set; }

    /// <summary>Screen fade: 1 = fading in, 0 = fading out (VB6 <c>FadeType</c>); the renderer animates <see cref="FadeAmount"/>.</summary>
    public int FadeType { get; set; }

    public int FadeAmount { get; set; }

    /// <summary>The whole-screen flash lasts until this tick (VB6 <c>FlashTimer</c>).</summary>
    public long ScreenFlashUntil { get; set; }

    /// <summary>A hit flash on a player lasts until this tick, 1-based (VB6 <c>TempPlayer().StartFlash</c>).</summary>
    public long[] PlayerFlashUntil { get; } = new long[MaxPlayers + 1];

    /// <summary>A hit flash on a map NPC lasts until this tick, 1-based (VB6 <c>TempMapNpc().StartFlash</c>).</summary>
    public long[] NpcFlashUntil { get; } = new long[MaxMapNpcs + 1];

    /// <summary>The news text (VB6 <c>NewsText</c>).</summary>
    public string News { get; set; } = string.Empty;

    /// <summary>The map name asked for with GetMapName (VB6 <c>TrackString</c>).</summary>
    public string TrackString { get; set; } = string.Empty;

    /// <summary>Seconds before we may log out after being hit (VB6 <c>Player(MyIndex).LogOutTime</c>).</summary>
    public int LogOutTime { get; set; }

    /// <summary>A captcha is being shown (VB6 <c>InCaptcha</c>).</summary>
    public bool InCaptcha { get; set; }

    /// <summary>The text to type (VB6 <c>CaptchaValue</c>).</summary>
    public string CaptchaCode { get; set; } = string.Empty;

    /// <summary>Failed attempts (VB6 <c>captchatries</c>).</summary>
    public int CaptchaTries { get; set; }

    /// <summary>Seconds left for the current code (VB6 <c>frmcaptcha.CountDown</c>).</summary>
    public int CaptchaCountdown { get; set; }
}
