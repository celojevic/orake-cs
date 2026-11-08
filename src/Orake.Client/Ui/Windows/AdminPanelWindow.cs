using System.Globalization;
using Orake.Client.Core.Features;
using Orake.Common.Game;
using Orake.Common.Persistence;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.Ui.Windows;

/// <summary>The admin panel's commands (VB6 <c>frmAdminPanel</c>'s <c>cmd*_Click</c> handlers).</summary>
public enum AdminAction
{
    Kick,
    Warn,
    Mute,
    Unmute,
    Jail,
    Unjail,
    IpBan,
    Mark,
    RemoveMark,
    Captcha,
    WarpMeTo,
    WarpToMe,
    SetSprite,
    Freeze,
    Unfreeze,
    AccountLock,
    SetAccess,
    PermaBan,
}

/// <summary>
/// How an admin panel command on a player works (VB6 <c>frmAdminPanel</c>): the access it needs, the player list
/// it reads (the tab's), the message when aimed at ourselves (null: allowed; "": refused silently), the "Are you
/// sure" question, whether it asks for a number of marks, and the reason question.
/// </summary>
public sealed record AdminActionInfo(
    AccessLevel Access, int Tab, string? SelfMessage, string? Confirm, bool AsksMarks, string? ReasonPrompt);

/// <summary>The admin panel's rules, renderer-free (VB6 <c>frmAdminPanel</c>, <c>frmMapReport</c>, <c>HandleAdminPanel</c>).</summary>
public static class AdminPanelRules
{
    /// <summary>The tabs (VB6 <c>SSTab1</c>).</summary>
    public const int ModeratorTab = 0, MapperTab = 1, AdminTab = 2;

    private const string Permission = " Remember that you must get permission from the rest of the team first!";

    public static AdminActionInfo Info(AdminAction action) => action switch
    {
        AdminAction.Kick => Moderator("kick", "Are you sure you want to kick {0}?", "Reason for kick (leave blank if none):"),
        AdminAction.Warn => Moderator("warn", "Are you sure you want to warn {0}?", "Reason for warn (leave blank if none):"),
        AdminAction.Mute => Moderator("mute", "Are you sure you want to mute {0}?", "Reason for mute (leave blank if none):"),
        AdminAction.Jail => Moderator("jail", "Are you sure you want to jail {0}?", "Reason for jail (leave blank if none):"),
        AdminAction.IpBan => Moderator("ban", "Are you sure you want to IP ban {0}?" + Permission, "Reason for IP ban (leave blank if none):"),
        AdminAction.Mark => new(AccessLevel.Monitor, ModeratorTab, "You cannot mark yourself!", "Are you sure you want to mark {0}?", true,
            "Reason for mark (leave blank if none):"),
        AdminAction.Captcha => new(AccessLevel.Monitor, ModeratorTab, "You cannot send a captcha to yourself!",
            "Are you sure you want to send {0} a captcha?", false, null),
        AdminAction.Unmute or AdminAction.Unjail => new(AccessLevel.Monitor, ModeratorTab, null, null, false, null),
        AdminAction.RemoveMark => new(AccessLevel.Monitor, ModeratorTab, null, null, true, null),
        AdminAction.WarpMeTo or AdminAction.WarpToMe => new(AccessLevel.Mapper, MapperTab, string.Empty, null, false, null),
        AdminAction.SetSprite => new(AccessLevel.Developer, MapperTab, null, null, false, null),
        AdminAction.Freeze => new(AccessLevel.Mapper, MapperTab, "You cannot freeze yourself!", "Are you sure you want to freeze {0}?",
            false, "Reason for freeze (leave blank if none):"),
        AdminAction.Unfreeze => new(AccessLevel.Mapper, MapperTab, null, null, false, null),
        AdminAction.AccountLock => new(AccessLevel.Mapper, MapperTab, "You cannot account lock yourself!",
            "Are you sure you want to account lock {0}?" + Permission, false, "Reason for account lock (leave blank if none):"),
        AdminAction.SetAccess => new(AccessLevel.Creator, AdminTab, null, null, false, null),
        AdminAction.PermaBan => new(AccessLevel.Creator, AdminTab, "You cannot permanently ban yourself!",
            "Are you sure you want to permanently ban {0}?", false, "Reason for perma ban (leave blank if none):"),
        _ => throw new ArgumentOutOfRangeException(nameof(action)),
    };

    /// <summary>
    /// VB6's checks before a player command: access, a name that isn't empty or a number, and not ourselves.
    /// Returns null to go on, "" to stop silently, or the message box text.
    /// </summary>
    public static string? CheckTarget(AdminAction action, byte myAccess, string name, string myName)
    {
        var info = Info(action);
        if (myAccess < (byte)info.Access || name.Trim().Length < 1 || IsNumeric(name.Trim()))
        {
            return string.Empty;
        }

        return info.SelfMessage is not null && name.Trim() == myName ? info.SelfMessage : null;
    }

    /// <summary>VB6 <c>Val(InputBox("Amount of marks: "))</c>: 1 to 10, else null (the command stops).</summary>
    public static int? ParseMarks(string answer) => VbConvert.ValInt(answer) is var marks and >= 1 and <= 10 ? marks : null;

    /// <summary>VB6 <c>cmdWarpTo_Click</c>: <c>Int(Val(txtMap))</c> in 1 .. MAX_MAPS, else null ("Invalid map number.").</summary>
    public static int? ParseMap(string text)
    {
        var map = (int)Math.Clamp(Math.Floor(VbConvert.Val(text.Trim())), int.MinValue, int.MaxValue);
        return map is > 0 and <= MaxMaps ? map : null;
    }

    /// <summary>VB6 <c>If Not IsNumeric(Trim$(txt)) Then Exit Sub</c> then <c>Val</c> (set access, set sprite).</summary>
    public static int? ParseNumber(string text) => IsNumeric(text.Trim()) ? VbConvert.ValInt(text.Trim()) : null;

    /// <summary>VB6 <c>HandleAdminPanel</c>: the tab a staff member starts on.</summary>
    public static int TabFor(byte access) => access switch
    {
        (byte)AccessLevel.Monitor => ModeratorTab,
        (byte)AccessLevel.Mapper or (byte)AccessLevel.Developer => MapperTab,
        _ => AdminTab,
    };

    /// <summary>
    /// VB6 <c>SSTab1_Click</c>: the tab actually shown when <paramref name="wanted"/> is clicked, and the message box
    /// for a tab above our access (null when allowed). Null tab: not staff, the panel closes.
    /// </summary>
    public static (int? Tab, string? Message) ChangeTab(byte access, int wanted)
    {
        if (access is < (byte)AccessLevel.Monitor or > (byte)AccessLevel.Creator)
        {
            return (null, null);
        }

        return (access, wanted) switch
        {
            ((byte)AccessLevel.Monitor, MapperTab) => (ModeratorTab, "You have to have Mapper access or higher!"),
            ((byte)AccessLevel.Monitor, AdminTab) => (ModeratorTab, "You have to be an admin!"),
            ((byte)AccessLevel.Mapper or (byte)AccessLevel.Developer, AdminTab) => (MapperTab, "You have to be an admin!"),
            _ => (wanted, null),
        };
    }

    /// <summary>VB6 <c>txtSearch_Change</c>: the first line starting with the text (any case), or -1.</summary>
    public static int FindPrefix(IReadOnlyList<string> lines, string find)
    {
        find = find.Trim();
        for (var i = 0; i < lines.Count; i++)
        {
            if (lines[i].Length >= find.Length && lines[i].Trim().StartsWith(find, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>VB6 <c>frmMapReport.txtSearch_Change</c>: the first map line "n: text..." for the line's own n, or -1.</summary>
    public static int FindMap(IReadOnlyList<string> lines, string find)
    {
        for (var i = 0; i < lines.Count; i++)
        {
            var prefix = $"{(i + 1).ToString(CultureInfo.InvariantCulture)}: {find}".Trim();
            if (lines[i].Length >= prefix.Length && lines[i].Trim().StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>The packet each player command sends (VB6 <c>SendKick</c>, <c>SendBan</c> ...).</summary>
    public static void Send(AdminFeature admin, AdminAction action, string name, string reason = "", int number = 0)
    {
        switch (action)
        {
            case AdminAction.Kick: admin.SendKick(name, reason); break;
            case AdminAction.Warn: admin.SendWarn(name, reason); break;
            case AdminAction.Mute: admin.SendMutePlayer(name, reason, 1); break;
            case AdminAction.Unmute: admin.SendMutePlayer(name, string.Empty, 0); break;
            case AdminAction.Jail: admin.SendJailPlayer(name, reason, 1); break;
            case AdminAction.Unjail: admin.SendJailPlayer(name, string.Empty, 0); break;
            case AdminAction.IpBan: admin.SendBan(name, reason, 0); break;
            case AdminAction.Mark: admin.SendMark(name, number, reason); break;
            case AdminAction.RemoveMark: admin.SendRemoveMark(name, number); break;
            case AdminAction.Captcha: admin.SendCaptcha(name); break;
            case AdminAction.WarpMeTo: admin.SendWarpMeTo(name); break;
            case AdminAction.WarpToMe: admin.SendWarpToMe(name); break;
            case AdminAction.SetSprite: admin.SendSetSprite(name, number); break;
            case AdminAction.Freeze: admin.SendFreezePlayer(name, reason, 1); break;
            case AdminAction.Unfreeze: admin.SendFreezePlayer(name, string.Empty, 0); break;
            case AdminAction.AccountLock: admin.SendAccountLock(name, reason); break;
            case AdminAction.SetAccess: admin.SendSetAccess(name, (AccessLevel)number); break;
            case AdminAction.PermaBan: admin.SendBan(name, reason, 1); break;
        }
    }

    private static AdminActionInfo Moderator(string verb, string confirm, string reason) =>
        new(AccessLevel.Monitor, ModeratorTab, $"You cannot {verb} yourself!", confirm, false, reason);

    private static bool IsNumeric(string text) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out _);
}

/// <summary>
/// The GM panel (VB6 <c>frmAdminPanel</c>, opened by <c>HandleAdminPanel</c> through
/// <see cref="AdminFeature.AdminPanelOpened"/>, staff only): three tabs by access level, each with the online players
/// (searchable) and its commands.
/// </summary>
/// <remarks>
/// Changed from VB6: the controls without code (global announcements, BGM, global warp) are left out; freeze,
/// unfreeze and account lock read their own tab's player list (VB6 read the moderator tab's); the admin tab's
/// search reads its own box (VB6 read the mapper tab's); the form is laid out more compactly.
/// </remarks>
public sealed class AdminPanelWindow : FormWindow
{
    private readonly FormListBox[] _lists = new FormListBox[3];
    private readonly FormTextBox _sprite;
    private readonly FormTextBox _access;
    private readonly FormTextBox _map;
    private int _tab;

    public AdminPanelWindow(Hud hud) : base(hud, GuiWindowId.AdminPanel, "Orake Online - GM Panel")
    {
        string[] tabs = ["Moderators", "Mapper/Devs", "Admins"];
        for (var t = 0; t < 3; t++)
        {
            var tab = t;
            Button(tabs[t], 8 + (t * 116), 4, 112, 18, () => SelectTab(tab));
        }

        const int fx = 8, fy = 30;
        for (var t = 0; t < 3; t++)
        {
            var tab = t;
            OnTab(tab, Frame("Player", fx, fy, 345, 241));
            OnTab(tab, Label("Search:", fx + 8, fy + 16));
            var search = OnTab(tab, TextBox(fx + 8, fy + 32, 209, 19, 30));
            _lists[t] = OnTab(tab, ListBox(fx + 8, fy + 56, 209, 173));
            search.Changed += () => _lists[tab].Select(AdminPanelRules.FindPrefix(_lists[tab].Items, search.Text));
        }

        // Moderators (VB6 Frame5 and cmdToggleInvis).
        const int bx = fx + 224, half = 56;
        Command(AdminPanelRules.ModeratorTab, "Kick", bx, fy + 40, 113, AdminAction.Kick);
        Command(AdminPanelRules.ModeratorTab, "Warn (+1)", bx, fy + 56, 113, AdminAction.Warn);
        Command(AdminPanelRules.ModeratorTab, "Mute", bx, fy + 72, half, AdminAction.Mute);
        Command(AdminPanelRules.ModeratorTab, "Unmute", bx + half + 1, fy + 72, half, AdminAction.Unmute);
        Command(AdminPanelRules.ModeratorTab, "Jail", bx, fy + 88, half, AdminAction.Jail);
        Command(AdminPanelRules.ModeratorTab, "Unjail", bx + half + 1, fy + 88, half, AdminAction.Unjail);
        Command(AdminPanelRules.ModeratorTab, "IP ban", bx, fy + 104, 113, AdminAction.IpBan);
        Command(AdminPanelRules.ModeratorTab, "Mark", bx, fy + 120, half, AdminAction.Mark);
        Command(AdminPanelRules.ModeratorTab, "Rem mark", bx + half + 1, fy + 120, half, AdminAction.RemoveMark);
        Command(AdminPanelRules.ModeratorTab, "Captcha", bx, fy + 136, 113, AdminAction.Captcha);
        OnTab(AdminPanelRules.ModeratorTab, Button("Toggle invisibility", fx, fy + 250, 120, 17, () =>
        {
            if (MyAccess >= (byte)AccessLevel.Monitor)
            {
                Client.Admin.SendInvisible();
            }
        }));

        // Mapper/Devs (VB6 Frame1 and Frame2).
        OnTab(AdminPanelRules.MapperTab, Label("Sprite:", bx, fy + 24));
        _sprite = OnTab(AdminPanelRules.MapperTab, TextBox(bx, fy + 40, 113, 17, 6));
        Command(AdminPanelRules.MapperTab, "Change", bx, fy + 64, 113, AdminAction.SetSprite);
        Command(AdminPanelRules.MapperTab, "Goto / Warpmeto", bx, fy + 88, 113, AdminAction.WarpMeTo);
        Command(AdminPanelRules.MapperTab, "Call / Warptome", bx, fy + 104, 113, AdminAction.WarpToMe);
        Command(AdminPanelRules.MapperTab, "Freeze", bx, fy + 120, half, AdminAction.Freeze);
        Command(AdminPanelRules.MapperTab, "Unfreeze", bx + half + 1, fy + 120, half, AdminAction.Unfreeze);
        Command(AdminPanelRules.MapperTab, "Account lock", bx, fy + 136, 113, AdminAction.AccountLock);
        const int mx = fx, my = fy + 247;
        OnTab(AdminPanelRules.MapperTab, Frame("Map Options", mx, my, 185, 105));
        OnTab(AdminPanelRules.MapperTab, Button("Coords (X, Y)", mx + 8, my + 16, 89, 17, () => Mapper(() =>
            Hud.Commands.ShowLocation = !Hud.Commands.ShowLocation)));
        OnTab(AdminPanelRules.MapperTab, Button("Map report", mx + 96, my + 16, 81, 17, () => Mapper(Client.Admin.SendMapReport)));
        OnTab(AdminPanelRules.MapperTab, Button("Warp to map", mx + 8, my + 34, 89, 17, () => Mapper(WarpToMap)));
        _map = OnTab(AdminPanelRules.MapperTab, TextBox(mx + 96, my + 34, 81, 17, 6));
        OnTab(AdminPanelRules.MapperTab, Button("Toggle Night", mx + 32, my + 60, 113, 17, () =>
        {
            if (MyAccess >= (byte)AccessLevel.Monitor && Context.Map is { } map)
            {
                map.NightDisabled = !map.NightDisabled;
            }
        }));
        OnTab(AdminPanelRules.MapperTab, Button("Respawn map", mx + 32, my + 78, 113, 17, () => Mapper(Client.Admin.SendMapRespawn)));

        // Admins (VB6 Frame3).
        OnTab(AdminPanelRules.AdminTab, Label("Access / Rank:", bx, fy + 24));
        _access = OnTab(AdminPanelRules.AdminTab, TextBox(bx, fy + 40, 113, 17, 3));
        Command(AdminPanelRules.AdminTab, "Set Access", bx, fy + 64, 113, AdminAction.SetAccess);
        Command(AdminPanelRules.AdminTab, "Perma ban", bx, fy + 88, 113, AdminAction.PermaBan);

        Button("Close", 288, 366, 81, 18, Close);
        Client.Admin.AdminPanelOpened += Open;
    }

    /// <summary>The tab shown (VB6 <c>SSTab1.Tab</c>).</summary>
    public int Tab => _tab;

    private byte MyAccess => State.Me?.Access ?? 0;

    private string MyName => State.Me?.Name.Trim() ?? string.Empty;

    /// <summary>VB6 <c>HandleAdminPanel</c>: fills the three player lists, selects the first player and the tab for our access.</summary>
    public void Open()
    {
        foreach (var list in _lists)
        {
            list.Clear();
            list.Items.AddRange(State.Admin.PanelPlayers);
        }

        _lists[0].Select(0);
        _tab = AdminPanelRules.TabFor(MyAccess);
        Hud.SetVisible(GuiWindowId.AdminPanel, true);
    }

    /// <summary>The form, with the shown tab underlined.</summary>
    public override void Draw()
    {
        base.Draw();
        var x = Origin.X + 8 + (_tab * 116);
        R.Fill(new Microsoft.Xna.Framework.Rectangle(x, Origin.Y + 22, 112, 2), Microsoft.Xna.Framework.Color.Yellow);
    }

    /// <summary>VB6 <c>SSTab1_Click</c>.</summary>
    private void SelectTab(int wanted)
    {
        var (tab, message) = AdminPanelRules.ChangeTab(MyAccess, wanted);
        if (tab is null)
        {
            Close();
            return;
        }

        _tab = tab.Value;
        if (message is not null)
        {
            Notice(message);
        }
    }

    /// <summary>A player command button (VB6 <c>cmdKick_Click</c> and the rest): checks, questions, then the packet.</summary>
    private void Run(AdminAction action)
    {
        var info = AdminPanelRules.Info(action);
        var name = _lists[info.Tab].Text.Trim();
        var check = AdminPanelRules.CheckTarget(action, MyAccess, name, MyName);
        if (check is not null)
        {
            if (check.Length > 0)
            {
                Notice(check);
            }

            return;
        }

        int number;
        switch (action)
        {
            case AdminAction.SetSprite:
            case AdminAction.SetAccess:
                if (AdminPanelRules.ParseNumber((action == AdminAction.SetSprite ? _sprite : _access).Text) is not { } value)
                {
                    return;
                }

                number = value;
                break;
            default:
                number = 0;
                break;
        }

        void AskReason(int marks)
        {
            if (info.ReasonPrompt is null)
            {
                AdminPanelRules.Send(Client.Admin, action, name, string.Empty, marks == 0 ? number : marks);
                return;
            }

            Ask(info.ReasonPrompt, string.Empty, reason => AdminPanelRules.Send(Client.Admin, action, name, reason, marks));
        }

        void Go()
        {
            if (!info.AsksMarks)
            {
                AskReason(0);
                return;
            }

            Ask("Amount of marks: ", "1", answer =>
            {
                if (AdminPanelRules.ParseMarks(answer) is { } marks)
                {
                    AskReason(marks);
                }
            });
        }

        if (info.Confirm is not null)
        {
            Confirm(string.Format(CultureInfo.InvariantCulture, info.Confirm, name), Go);
        }
        else
        {
            Go();
        }
    }

    /// <summary>VB6 <c>cmdWarpTo_Click</c>.</summary>
    private void WarpToMap()
    {
        if (AdminPanelRules.ParseMap(_map.Text) is { } map)
        {
            Client.Admin.SendWarpTo(map);
        }
        else
        {
            Hud.CreateBattleMsg("Invalid map number.", ChatColor.BrightRed);
        }
    }

    private void Mapper(Action action)
    {
        if (MyAccess >= (byte)AccessLevel.Mapper)
        {
            action();
        }
    }

    private void Command(int tab, string text, int x, int y, int width, AdminAction action) =>
        OnTab(tab, Button(text, x, y, width, 17, () => Run(action)));

    private FormLabel Frame(string caption, int x, int y, int width, int height)
    {
        var label = Label(caption, x, y);
        label.FrameSize = new Microsoft.Xna.Framework.Point(width, height);
        return label;
    }

    private T OnTab<T>(int tab, T control) where T : FormControl
    {
        control.ShownWhen = () => _tab == tab;
        return control;
    }
}
