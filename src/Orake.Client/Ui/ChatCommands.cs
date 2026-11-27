using System.Globalization;
using Orake.Client.Core;
using Orake.Common.Game;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.Ui;

/// <summary>The chat channel for plain text (VB6 <c>GME</c>), switched with F1-F5.</summary>
public enum ChatChannel
{
    Broadcast = 0,
    Map = 1,
    Emote = 2,
    Party = 3,
    Guild = 4,
}

/// <summary>
/// What happens when Enter sends the chat line (the second half of VB6 <c>HandleKeyPresses</c>): the prefixes
/// (<c>'</c> broadcast, <c>@</c> staff, <c>-</c> emote, <c>;</c> guild, <c>/w</c>, <c>/r</c>, <c>/p</c>), the slash commands,
/// and plain text on the current <see cref="ChatChannel"/>. Commands call the core senders.
/// </summary>
/// <remarks>
/// Deliberate changes from VB6: staff commands that asked "Are you sure?" and an <c>InputBox</c> reason now act at once,
/// with the reason taken from the rest of the line (<c>/kick name reason...</c>); <c>/addblock</c> and <c>/removeblock</c>
/// join all the words of the name (VB6 repeated the first word); <c>/ban</c> and <c>/permaban</c> are unchanged otherwise.
/// </remarks>
public sealed class ChatCommands(GameClient client)
{
    /// <summary>VB6 <c>HelpColor</c> and <c>AlertColor</c>.</summary>
    public const ChatColor HelpColor = ChatColor.BrightBlue, AlertColor = ChatColor.Red;

    /// <summary>A battle message to show (VB6 <c>CreateBattleMsg</c>).</summary>
    public event Action<string, ChatColor>? BattleMessage;

    /// <summary>/bugreport: open the bug report form (VB6 <c>frmBugReport.Show</c>).</summary>
    public event Action? BugReportRequested;

    /// <summary>A web page to open (VB6 <c>Shell "explorer.exe ..."</c>).</summary>
    public event Action<string>? OpenUrl;

    /// <summary>/drawcalls (toggles the draw call overlay) or /drawcalls frame (logs every draw call of one frame).</summary>
    public event Action<string>? DrawCallsRequested;

    /// <summary>VB6 <c>GME</c>; VB6 <c>loadData</c> started on the map channel.</summary>
    public ChatChannel Channel { get; set; } = ChatChannel.Map;

    /// <summary>/fps: show FPS and ping (VB6 <c>BINFO</c>).</summary>
    public bool ShowFps { get; set; }

    /// <summary>/fpslock (VB6 <c>FPS_LOCK</c>); the game runs at a fixed rate, so this is only remembered.</summary>
    public bool FpsLock { get; set; }

    /// <summary>/loc: show cursor and player tile (VB6 <c>BLoc</c>).</summary>
    public bool ShowLocation { get; set; }

    /// <summary>/render (VB6 <c>CheckRenderCount</c>).</summary>
    public bool ShowRenderCount { get; set; }

    /// <summary>/roll's dice (VB6 <c>Random(1, 100)</c>); replaceable for tests.</summary>
    public Func<int> RollDice { get; set; } = () => System.Random.Shared.Next(1, 101);

    private int Access => client.State.Me?.Access ?? 0;

    /// <summary>
    /// VB6 <c>HandleKeyPresses</c> when Enter is pressed with <paramref name="text"/> typed. The caller clears the text
    /// and toggles the chat box afterwards, as VB6 did.
    /// </summary>
    public void Submit(string text)
    {
        var chat = client.Chat;
        if (text.StartsWith('\''))
        {
            if (text.Length > 1)
            {
                chat.SendBroadcastMsg(text[1..]);
            }

            return;
        }

        if (text.StartsWith('@') && Access > 0)
        {
            if (text.Length > 1)
            {
                chat.SendAdminMsg(text[1..]);
            }

            return;
        }

        if (text.StartsWith('-'))
        {
            if (text.Length > 1)
            {
                chat.SendEmoteMsg(text[1..]);
            }

            return;
        }

        // The old whisper syntax ("!name" with quotes): tell them about /w.
        if (text.StartsWith('!') && text.Contains('"'))
        {
            Battle("New usage: /w (player name) (message)", AlertColor);
            return;
        }

        if (text.StartsWith("/w ", StringComparison.Ordinal))
        {
            var rest = text[3..];
            var space = rest.IndexOf(' ');
            var name = space < 0 ? rest : rest[..space];
            if (space >= 0 && rest.Length - (space + 1) > 0)
            {
                chat.SendPlayerMsg(rest[(space + 1)..], name);
            }
            else
            {
                Battle("Usage: /w (player name) (message)", AlertColor);
            }

            return;
        }

        if (text.StartsWith("/r ", StringComparison.Ordinal))
        {
            chat.SendReply(text[3..]);
            return;
        }

        if (text.StartsWith("/p ", StringComparison.Ordinal))
        {
            if (text.Length > 3)
            {
                client.Party.SendPartyChatMsg(text[3..]);
            }

            return;
        }

        if (text.StartsWith(';'))
        {
            if (text.Length > 1)
            {
                chat.SendGuildMsg(text[1..]);
            }

            return;
        }

        if (text.StartsWith('/'))
        {
            RunCommand(text);
            return;
        }

        if (text.Length > 0)
        {
            switch (Channel)
            {
                case ChatChannel.Broadcast:
                    chat.SendBroadcastMsg(text);
                    break;
                case ChatChannel.Map:
                    chat.SendSayMsg(text);
                    break;
                case ChatChannel.Emote:
                    chat.SendEmoteMsg(" " + text);
                    break;
                case ChatChannel.Party:
                    client.Party.SendPartyChatMsg(text);
                    break;
                case ChatChannel.Guild:
                    chat.SendGuildMsg(text);
                    break;
            }
        }
    }

    /// <summary>VB6 <c>HandleKeyUp</c>'s F1-F5: switches <see cref="Channel"/> and says so.</summary>
    public void SwitchChannel(ChatChannel channel)
    {
        if (Channel == channel)
        {
            return;
        }

        Channel = channel;
        client.Chat.AddText("Chat channel: " + channel, ChatColor.Green);
    }

    /// <summary>The <c>Select Case Command(0)</c> of VB6 <c>HandleKeyPresses</c>. Words are split on single spaces, as VB6 <c>Split</c> did.</summary>
    private void RunCommand(string text)
    {
        var command = text.Split(' ');
        var last = command.Length - 1; // VB6 UBound(Command)
        var name = last >= 1 ? command[1] : string.Empty;
        string Rest(int from) => string.Join(' ', command.Skip(from));
        var social = client.Social;
        var admin = client.Admin;
        switch (command[0])
        {
            case "/help":
                AddText("Social Commands:", HelpColor);
                AddText("'msghere = Broadcast Message", HelpColor);
                AddText("-msghere = Emote Message", HelpColor);
                AddText("/w name msghere = Private Message", HelpColor);
                AddText("Available Commands: /info, /who, /fps, /fpslock, /changepass, /code, /guild, /bugreport, /suggestion", HelpColor);
                break;
            case "/addblock":
            case "/removeblock":
                if (last < 1)
                {
                    Battle($"Usage: {command[0]} (name)", AlertColor);
                    break;
                }

                var blockName = Rest(1).Trim();
                if (blockName.Length > NameLength)
                {
                    blockName = blockName[..NameLength];
                }

                if (command[0] == "/addblock")
                {
                    social.SendAddBlock(blockName.Trim());
                }
                else
                {
                    social.SendRemoveBlock(blockName.Trim());
                }

                break;
            case "/blocklist":
                social.SendBlockList();
                break;
            case "/friendlist":
                social.SendFriendList();
                break;
            case "/clearfriend":
                social.SendClearFriend();
                break;
            case "/highscores" or "/highscore" or "/hs" or "/ladder" or "/hiscores" or "/hiscore":
                client.Session.SendGetHighscore(last == 1 ? HighscoreName(command[1]) : "Combat Level");
                break;
            case "/admin" or "/adminhelp":
                if (Access >= (int)AccessLevel.Monitor)
                {
                    AddText("Moderator+ commands: /roll, /kick, /ban or /ipban, /banlist, /mute, /unmute, /freeze, /unfreeze, /jail, /unjail, /setin, /sendcap", HelpColor);
                    AddText("Mapper+ commands: /respawn, /motd, /mapreport, /lockaccount, /freeze, /unfreeze, /warpmeto or /goto, /warptome or /call, /warpto or /go, /loc", HelpColor);
                    AddText("Developer+ commands: /setsprite", HelpColor);
                    AddText("Admin commands: /permaban, /launchctf, /setaccess, /destroybanlist", HelpColor);
                }

                break;
            case "/roll":
                if (Access >= (int)AccessLevel.Monitor)
                {
                    client.Chat.SendSayMsg("is rolling the Dice!");
                    client.Chat.SendSayMsg("...");
                    client.Chat.SendSayMsg(RollDice().ToString(CultureInfo.InvariantCulture));
                }

                break;
            case "/render":
                ShowRenderCount = !ShowRenderCount;
                break;
            case "/drawcalls":
                DrawCallsRequested?.Invoke(command.Length > 1 ? command[1].ToLowerInvariant() : string.Empty);
                break;
            case "/code":
                if (last == 1)
                {
                    client.Session.SendCode(command[1]);
                }
                else
                {
                    Battle("Usage: /code (code key)", AlertColor);
                }

                break;
            case "/changepass":
                if (last == 2)
                {
                    client.Session.SendChangePassword(command[1].Trim(), command[2].Trim());
                }
                else
                {
                    Battle("Usage: /changepass (newpass) (oldpass)", AlertColor);
                }

                break;
            case "/changeemail":
                if (last == 2)
                {
                    client.Session.SendChangeEmail(command[1].Trim(), command[2].Trim());
                }
                else
                {
                    Battle("Usage: /changeemail (newemail) (password)", AlertColor);
                }

                break;
            case "/w":
                Battle("Usage: /w (player name) (message)", AlertColor);
                break;
            case "/guild":
                Guild(command, last);
                break;
            case "/bugreport":
                BugReportRequested?.Invoke();
                AddText("Abusing this reporting tool will result in punishment!", ChatColor.Red);
                break;
            case "/suggestion":
                AddText("Please join the Orake Classic Discord at https://discord.gg/yzbRwJK and write your suggestion in the #suggestions channel.", ChatColor.Yellow);
                OpenUrl?.Invoke("https://discord.gg/yzbRwJK");
                break;
            case "/info":
                if (last < 1 || IsNumeric(name))
                {
                    Battle("Usage: /info (name)", AlertColor);
                    break;
                }

                social.SendPlayerInfoRequest(name);
                break;
            case "/who":
                client.Session.SendWhosOnline();
                break;
            case "/stats":
                client.Session.SendGetStats();
                break;
            case "/lockaccount":
                if (NamedStaffCommand(AccessLevel.Mapper, "/lockaccount (name)", last, name))
                {
                    admin.SendAccountLock(name, Rest(2));
                }

                break;
            case "/kick":
                if (NamedStaffCommand(AccessLevel.Monitor, "/kick (name)", last, name))
                {
                    admin.SendKick(name, Rest(2));
                }

                break;
            case "/mute":
                if (NamedStaffCommand(AccessLevel.Monitor, "/mute (name)", last, name))
                {
                    admin.SendMutePlayer(name, Rest(2), 1);
                }

                break;
            case "/unmute":
                if (NamedStaffCommand(AccessLevel.Monitor, "/unmute (name)", last, name))
                {
                    admin.SendMutePlayer(name, string.Empty, 0);
                }

                break;
            case "/freeze":
                if (NamedStaffCommand(AccessLevel.Mapper, "/freeze (name)", last, name))
                {
                    admin.SendFreezePlayer(name, Rest(2), 1);
                }

                break;
            case "/unfreeze":
                if (NamedStaffCommand(AccessLevel.Mapper, "/unfreeze (name)", last, name))
                {
                    admin.SendFreezePlayer(name, string.Empty, 0);
                }

                break;
            case "/jail":
                if (NamedStaffCommand(AccessLevel.Monitor, "/jail (name)", last, name))
                {
                    admin.SendJailPlayer(name, Rest(2), 1);
                }

                break;
            case "/unjail":
                if (NamedStaffCommand(AccessLevel.Monitor, "/unjail (name)", last, name))
                {
                    admin.SendJailPlayer(name, string.Empty, 0);
                }

                break;
            case "/adminpanel" or "/modpanel":
                if (Access >= (int)AccessLevel.Monitor)
                {
                    admin.SendRequestAdminPanel();
                }

                break;
            case "/loc":
                if (Access >= (int)AccessLevel.Mapper)
                {
                    ShowLocation = !ShowLocation;
                }

                break;
            case "/fps":
                ShowFps = !ShowFps;
                break;
            case "/fpslock":
                FpsLock = !FpsLock;
                break;
            case "/warpmeto" or "/goto":
                if (Staff(AccessLevel.Mapper, last, "/warpmeto (name) or /goto (name)"))
                {
                    admin.SendWarpMeTo(name);
                }

                break;
            case "/launchctf":
                if (Access >= (int)AccessLevel.Creator)
                {
                    client.Minigames.SendLaunchCtf();
                }

                break;
            case "/warptome" or "/call":
                if (Staff(AccessLevel.Mapper, last, "/warptome (name) or /call (name)"))
                {
                    admin.SendWarpToMe(name);
                }

                break;
            case "/warpto" or "/go":
                if (!Staff(AccessLevel.Mapper, last, "/warpto (map #) or /go (map #)"))
                {
                    break;
                }

                if (!int.TryParse(name, NumberStyles.Integer, CultureInfo.InvariantCulture, out var map))
                {
                    Battle("Usage: /warpto (map #) or /go (map #)", AlertColor);
                }
                else if (map is > 0 and <= MaxMaps)
                {
                    admin.SendWarpTo(map);
                }
                else
                {
                    Battle("Invalid map number.", ChatColor.Red);
                }

                break;
            case "/sendcap":
                if (Staff(AccessLevel.Monitor, last, "/sendcap (name)"))
                {
                    admin.SendCaptcha(name);
                }

                break;
            case "/setin":
                if (Access >= (int)AccessLevel.Monitor)
                {
                    admin.SendInvisible();
                }

                break;
            case "/setsprite":
                if (Access < (int)AccessLevel.Developer)
                {
                    break;
                }

                if (last < 2 || IsNumeric(command[1]) || !int.TryParse(command[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var sprite))
                {
                    Battle("Usage: /setsprite (name) (sprite #)", AlertColor);
                    break;
                }

                admin.SendSetSprite(command[1], sprite);
                break;
            case "/mapreport":
                if (Access < (int)AccessLevel.Mapper)
                {
                    Battle("You need to be a high enough staff member to do this!", AlertColor);
                    break;
                }

                admin.SendMapReport();
                break;
            case "/respawn":
                if (Access >= (int)AccessLevel.Mapper)
                {
                    admin.SendMapRespawn();
                }

                break;
            case "/motd":
                if (Staff(AccessLevel.Mapper, last, "/motd (new motd)"))
                {
                    // VB6 Right$(chatText, Len(chatText) - 5): the space after "/motd" is kept.
                    admin.SendMotdChange(text[Math.Min(5, text.Length)..]);
                }

                break;
            case "/banlist":
                if (Access >= (int)AccessLevel.Monitor)
                {
                    admin.SendBanList();
                }

                break;
            case "/ban" or "/ipban":
                if (Staff(AccessLevel.Monitor, last, "/ban (name) or /ipban (name)"))
                {
                    admin.SendBan(name, Rest(2), 0);
                }

                break;
            case "/permaban":
                if (Staff(AccessLevel.Creator, last, "/permaban (name)"))
                {
                    admin.SendBan(name, Rest(2), 1);
                }

                break;
            case "/setaccess":
                if (Access < (int)AccessLevel.Creator)
                {
                    break;
                }

                if (last < 2 || IsNumeric(command[1]) || !int.TryParse(command[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var access))
                {
                    Battle("Usage: /setaccess (name) (access)", AlertColor);
                    break;
                }

                admin.SendSetAccess(command[1], (AccessLevel)access);
                break;
            case "/destroybanlist":
                if (Access >= (int)AccessLevel.Creator)
                {
                    admin.SendBanDestroy();
                }

                break;
            default:
                Battle("Not a valid command!", HelpColor);
                break;
        }
    }

    /// <summary>VB6 <c>/guild</c>: <c>GuildCommand</c> 1-10.</summary>
    private void Guild(string[] command, int last)
    {
        var social = client.Social;
        if (last < 1)
        {
            AddText("Guild Commands:", HelpColor);
            AddText("Make Guild: /guild make (GuildName)", HelpColor);
            AddText("To transfer founder status use /guild founder (name)", HelpColor);
            AddText("Invite to Guild: /guild invite (name)", HelpColor);
            AddText("Leave Guild: /guild leave", HelpColor);
            AddText("Open Guild Admin: /guild admin", HelpColor);
            AddText("Guild kick: /guild kick (name)", HelpColor);
            AddText("Guild disband: /guild disband yes", HelpColor);
            AddText("View Guild: /guild view (online/all/offline)", HelpColor);
            AddText("^Default is online, example: /guild view would display all online users.", HelpColor);
            AddText("You can talk in guild chat with:  ;Message ", HelpColor);
            return;
        }

        switch (command[1])
        {
            case "make":
                if (last == 3)
                {
                    social.MakeGuild(command[2], command[3]);
                }
                else
                {
                    Battle("Must have a name, use format /guild make (name) (tag)", ChatColor.BrightRed);
                }

                break;
            case "invite":
                if (last == 2)
                {
                    social.InviteToGuild(command[2]);
                }
                else
                {
                    Battle("Must select user, use format /guild invite (name)", ChatColor.BrightRed);
                }

                break;
            case "leave":
                social.LeaveGuild();
                break;
            case "admin":
                social.OpenGuildAdmin();
                break;
            case "view":
                social.ViewGuild(last == 2 ? command[2] : string.Empty);
                break;
            case "accept":
                social.AcceptGuildInvite();
                break;
            case "decline":
                social.DeclineGuildInvite();
                break;
            case "founder":
                if (last == 2)
                {
                    social.TransferGuildFounder(command[2]);
                }
                else
                {
                    Battle("Must select user, use format /guild founder (name)", ChatColor.BrightRed);
                }

                break;
            case "kick":
                if (last == 2)
                {
                    social.KickFromGuild(command[2]);
                }
                else
                {
                    Battle("Must select user, use format /guild kick (name)", ChatColor.BrightRed);
                }

                break;
            case "disband":
                if (last == 2 && string.Equals(command[2], "yes", StringComparison.OrdinalIgnoreCase))
                {
                    social.DisbandGuild();
                }
                else
                {
                    Battle("Type like /guild disband yes (This is to help prevent an accident!)", ChatColor.BrightRed);
                }

                break;
        }
    }

    /// <summary>
    /// VB6 /hs: a stat whose name starts with what was typed (case-insensitive), or "Total Stats", sent in proper case
    /// (VB6 <c>StrConv(..., vbProperCase)</c>).
    /// </summary>
    public static string HighscoreName(string typed)
    {
        var name = typed;
        for (var stat = Stat.Attack; stat <= Stat.Slayer; stat++)
        {
            if (stat.ToString().StartsWith(typed, StringComparison.OrdinalIgnoreCase))
            {
                name = stat.ToString();
                break;
            }
        }

        if ("Total Stats".StartsWith(name, StringComparison.OrdinalIgnoreCase))
        {
            name = "Total Stats";
        }

        return CultureInfo.InvariantCulture.TextInfo.ToTitleCase(name.Trim().ToLowerInvariant());
    }

    /// <summary>A staff command that needs a name that isn't a number (VB6's repeated access/UBound/IsNumeric checks).</summary>
    private bool NamedStaffCommand(AccessLevel level, string usage, int last, string name)
    {
        if (Access < (int)level)
        {
            return false;
        }

        if (last < 1 || IsNumeric(name))
        {
            Battle("Usage: " + usage, AlertColor);
            return false;
        }

        return true;
    }

    /// <summary>A staff command with at least one argument.</summary>
    private bool Staff(AccessLevel level, int last, string usage)
    {
        if (Access < (int)level)
        {
            return false;
        }

        if (last < 1)
        {
            Battle("Usage: " + usage, AlertColor);
            return false;
        }

        return true;
    }

    /// <summary>VB6 <c>IsNumeric</c> for the cases that matter here.</summary>
    private static bool IsNumeric(string s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out _);

    private void AddText(string text, ChatColor color) => client.Chat.AddText(text, color);

    private void Battle(string text, ChatColor color) => BattleMessage?.Invoke(text, color);
}
