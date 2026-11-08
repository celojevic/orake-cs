using System.Globalization;
using Microsoft.Xna.Framework;
using Orake.Client.Core.Features;
using Orake.Common.Game;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.Ui.Windows;

/// <summary>
/// The guild leader's panel (VB6 <c>frmGuildAdmin</c>, shown and hidden by <c>HandleAdminGuild</c> through
/// <see cref="SocialFeature.GuildAdminToggled"/>): guild options (name, tag, colour, recruit rank, message of the
/// day), members (rank and comment) and ranks (name and permissions). Edits go straight into
/// <c>State.Social.Guild</c> as VB6 edited <c>GuildData</c>; each [Save] sends its part (<see cref="SocialFeature.SendGuildSave"/>).
/// </summary>
/// <remarks>
/// Changed from VB6: the form reloads the guild each time it opens (VB6 loaded it once, in <c>Form_Load</c>); the
/// colour and rank combo boxes and the recruit-rank scroll bar are "&lt; choice &gt;" steppers, the Can / Can't
/// option buttons are buttons; the comment and message boxes are one line high.
/// </remarks>
public sealed class GuildAdminWindow : FormWindow
{
    /// <summary>VB6 <c>cmbColor</c>'s list (from frmGuildAdmin.frx): index = guild colour.</summary>
    public static readonly string[] Colours =
    [
        "Select Option...", "Blue", "Green", "Cyan", "Red", "Magenta", "Brown", "Grey", "DarkGrey", "BrightBlue",
        "BrightGreen", "BrightCyan", "BrightRed", "Pink", "Yellow", "White", "DarkBrown",
    ];

    private const int OptionsPage = 0, UsersPage = 1, RanksPage = 2;

    private readonly FormTextBox _name;
    private readonly FormTextBox _tag;
    private readonly FormChoice _colour;
    private readonly FormLabel _recruitLabel;
    private readonly FormChoice _recruits;
    private readonly FormTextBox _motd;
    private readonly FormListBox _users;
    private readonly FormChoice _userRank;
    private readonly FormTextBox _comment;
    private readonly FormButton _saveUser;
    private readonly FormListBox _ranks;
    private readonly FormTextBox _rankName;
    private readonly FormListBox _access;
    private readonly FormButton _can;
    private readonly FormButton _cannot;
    private readonly FormButton _saveRank;
    private int _page;
    private bool _userFrame;
    private bool _rankFrame;
    private bool _accessOptions;
    private bool _loading;

    public GuildAdminWindow(Hud hud) : base(hud, GuiWindowId.GuildAdmin, "Guild Admin Panel")
    {
        Label("Guild Leader Options", 8, 8).FrameSize = new Point(265, 41);
        Button("Ranks", 24, 24, 65, 17, () => _page = RanksPage);
        Button("Users", 104, 24, 65, 17, () => _page = UsersPage);
        Button("Options", 184, 24, 65, 17, () => _page = OptionsPage);

        // Edit Options (VB6 frameMainoptions)
        const int ox = 8, oy = 56;
        Page(OptionsPage, Frame("Edit Options", ox, oy));
        Page(OptionsPage, Label("Guild Name:", ox + 16, oy + 18));
        _name = Page(OptionsPage, TextBox(ox + 88, oy + 16, 161, 19, 18));
        Page(OptionsPage, Label("Guild Tag:", ox + 16, oy + 42));
        _tag = Page(OptionsPage, TextBox(ox + 88, oy + 40, 161, 19, GuildTagLength));
        Page(OptionsPage, Label("Guild Color:", ox + 16, oy + 66));
        _colour = Page(OptionsPage, Add(new FormChoice(new Rectangle(ox + 88, oy + 64, 161, 19))));
        _colour.Items.AddRange(Colours);
        Page(OptionsPage, Label("Recruits start at rank:", ox + 16, oy + 96));
        _recruitLabel = Page(OptionsPage, Label("0", ox + 160, oy + 96));
        _recruits = Page(OptionsPage, Add(new FormChoice(new Rectangle(ox + 16, oy + 112, 233, 19))));
        for (var i = 0; i <= MaxGuildRanks; i++)
        {
            _recruits.Items.Add(i.ToString(CultureInfo.InvariantCulture));
        }

        Page(OptionsPage, Label("Motd:", ox + 16, oy + 138));
        _motd = Page(OptionsPage, TextBox(ox + 16, oy + 154, 233, 19, GuildTextLength));
        Page(OptionsPage, Button("Save Options", ox + 88, oy + 248, 97, 25, () => Client.Social.SendGuildSave(GuildSaveType.Options, 1)));

        // Edit Users (VB6 frameMainUsers, frameUser)
        Page(UsersPage, Frame("Edit Users", ox, oy));
        _users = Page(UsersPage, ListBox(ox + 8, oy + 16, 249, 106));
        Page(UsersPage, Label("Rank:", ox + 24, oy + 154)).ShownWhen = () => _page == UsersPage && _userFrame;
        _userRank = User(Add(new FormChoice(new Rectangle(ox + 64, oy + 152, 185, 19))));
        User(Label("Comment:", ox + 8, oy + 180));
        _comment = User(TextBox(ox + 64, oy + 178, 185, 19, GuildTextLength));
        _saveUser = User(Button("Save User", ox + 72, oy + 240, 113, 25, () => Client.Social.SendGuildSave(GuildSaveType.Member, _users.SelectedIndex)));

        // Edit Ranks (VB6 frameMainRanks, frameranks)
        Page(RanksPage, Frame("Edit Ranks", ox, oy));
        _ranks = Page(RanksPage, ListBox(ox + 8, oy + 16, 249, 88));
        Rank(Label("Name:", ox + 24, oy + 122));
        _rankName = Rank(TextBox(ox + 72, oy + 120, 177, 19, 30));
        Rank(Label("Access:", ox + 16, oy + 146));
        _access = Rank(ListBox(ox + 72, oy + 144, 177, 80));
        _can = Rank(Button("Can", ox + 8, oy + 166, 56, 17, () => SetPermission(1)));
        _cannot = Rank(Button("Can't", ox + 8, oy + 186, 56, 17, () => SetPermission(0)));
        _can.ShownWhen = _cannot.ShownWhen = () => _page == RanksPage && _rankFrame && _accessOptions;
        _saveRank = Rank(Button("Save Rank", ox + 72, oy + 240, 121, 25, () => Client.Social.SendGuildSave(GuildSaveType.Rank, _ranks.SelectedIndex)));

        Wire();
        Client.Social.GuildAdminToggled += open => Hud.SetVisible(GuiWindowId.GuildAdmin, open);
    }

    private Guild Guild => State.Social.Guild;

    /// <summary>VB6 <c>Load_Guild_Admin</c>.</summary>
    public override void Opened() => Load();

    /// <summary>VB6 <c>Load_Menu_Options</c>, <c>Load_Menu_Ranks</c>, <c>Load_Menu_Users</c>.</summary>
    public void Load()
    {
        _loading = true;
        var guild = Guild;
        _recruits.Set(guild.RecruitRank);
        _recruitLabel.Text = _recruits.Index.ToString(CultureInfo.InvariantCulture);
        _colour.Set(guild.Color);
        _name.Text = guild.Name.Trim('\0', ' ');
        _tag.Text = guild.Tag.Trim('\0', ' ');
        _motd.Text = guild.Welcome.Trim('\0', ' ');

        _ranks.Clear();
        _ranks.Items.Add("Select rank to edit...");
        for (var i = 1; i <= MaxGuildRanks; i++)
        {
            _ranks.Items.Add($"Rank #{i}: {guild.Ranks[i].Name}");
        }

        _accessOptions = false;
        _rankFrame = false;
        _ranks.Select(0);

        _users.Clear();
        _users.Items.Add("Select user to edit...");
        for (var i = 1; i <= MaxGuildMembers; i++)
        {
            _users.Items.Add($"User #{i}: {guild.Members[i].UserName}");
        }

        _userRank.Items.Clear();
        _userRank.Items.Add("Must Select Ranks...");
        for (var i = 1; i <= MaxGuildRanks; i++)
        {
            _userRank.Items.Add(guild.Ranks[i].Name);
        }

        _userRank.Set(0);
        _userFrame = false;
        _users.Select(0);
        _loading = false;
    }

    /// <summary>VB6 <c>isAlphaNumeric</c>: letters, digits, spaces and '_' (false for "").</summary>
    public static bool IsAlphaNumeric(string text) => text.Length > 0 && text.All(c => c is ' ' or '_' || char.IsAsciiLetterOrDigit(c));

    /// <summary>The form's change and click handlers (VB6 <c>txtGuildName_Change</c> ... <c>opAccess_Click</c>).</summary>
    private void Wire()
    {
        _name.Changed += () => Guild.Name = _name.Text;
        _tag.Changed += () =>
        {
            if (!IsAlphaNumeric(_tag.Text))
            {
                _tag.Text = string.Empty;
            }

            Guild.Tag = _tag.Text;
        };
        _motd.Changed += () => Guild.Welcome = _motd.Text.Trim();
        _colour.Changed += () => Guild.Color = (short)_colour.Index;
        _recruits.Changed += () =>
        {
            _recruitLabel.Text = _recruits.Index.ToString(CultureInfo.InvariantCulture);
            Guild.RecruitRank = (short)_recruits.Index;
        };

        _users.Clicked += () =>
        {
            var index = _users.SelectedIndex;
            if (index <= 0 || index > MaxGuildMembers)
            {
                _userFrame = false;
                return;
            }

            var member = Guild.Members[index];
            _saveUser.Text = "Save User #" + index.ToString(CultureInfo.InvariantCulture);
            _comment.Text = member.Comment.Trim('\0', ' ');
            _userRank.Set(member.Rank);
            _userFrame = member.UserName.Length > 0;
        };
        _userRank.Changed += () =>
        {
            if (_users.SelectedIndex is > 0 and <= MaxGuildMembers)
            {
                Guild.Members[_users.SelectedIndex].Rank = (short)_userRank.Index;
            }
        };
        _comment.Changed += () =>
        {
            if (_users.SelectedIndex is > 0 and <= MaxGuildMembers)
            {
                Guild.Members[_users.SelectedIndex].Comment = _comment.Text;
            }
        };

        _ranks.Clicked += () =>
        {
            var rank = _ranks.SelectedIndex;
            if (rank <= 0 || rank > MaxGuildRanks)
            {
                _rankFrame = false;
                return;
            }

            _saveRank.Text = "Save Rank #" + rank.ToString(CultureInfo.InvariantCulture);
            _rankName.Text = Guild.Ranks[rank].Name;
            _access.Clear();
            _access.Items.Add("Select permission to edit...");
            for (var i = 1; i <= MaxGuildRankPermissions; i++)
            {
                _access.Items.Add(PermissionLine(rank, i));
            }

            _accessOptions = false;
            _rankFrame = true;
        };
        _rankName.Changed += () =>
        {
            if (_ranks.SelectedIndex is > 0 and <= MaxGuildRanks)
            {
                Guild.Ranks[_ranks.SelectedIndex].Name = _rankName.Text;
            }
        };
        _access.Clicked += () => _accessOptions = _access.SelectedIndex > 0;
    }

    /// <summary>VB6 <c>opAccess_Click</c>: 1 = can, 0 = can't.</summary>
    private void SetPermission(byte value)
    {
        var (rank, permission) = (_ranks.SelectedIndex, _access.SelectedIndex);
        if (_loading || rank is <= 0 or > MaxGuildRanks || permission is <= 0 or > MaxGuildRankPermissions)
        {
            return;
        }

        Guild.Ranks[rank].Permissions[permission] = value;
        _access.Items[permission] = PermissionLine(rank, permission);
    }

    private string PermissionLine(int rank, int permission) =>
        $"{State.Social.GuildPermissionNames[rank, permission]} ({(Guild.Ranks[rank].Permissions[permission] == 1 ? "Can" : "Cannot")})";

    public override void Draw()
    {
        base.Draw();
        if (_page == RanksPage && _rankFrame && _accessOptions && !Prompting
            && _ranks.SelectedIndex is > 0 and <= MaxGuildRanks && _access.SelectedIndex is > 0 and <= MaxGuildRankPermissions)
        {
            // The checked option button (VB6 opAccess(RankPermission).Value = True).
            var can = Guild.Ranks[_ranks.SelectedIndex].Permissions[_access.SelectedIndex] == 1;
            var button = can ? _can : _cannot;
            R.Outline(new Rectangle(button.Screen.X - 2, button.Screen.Y - 2, button.Screen.Width + 4, button.Screen.Height + 4), Color.Yellow, 2);
        }
    }

    private FormLabel Frame(string caption, int x, int y)
    {
        var label = Label(caption, x, y);
        label.FrameSize = new Point(265, 281);
        return label;
    }

    private T Page<T>(int page, T control) where T : FormControl
    {
        control.ShownWhen = () => _page == page;
        return control;
    }

    private T User<T>(T control) where T : FormControl
    {
        control.ShownWhen = () => _page == UsersPage && _userFrame;
        return control;
    }

    private T Rank<T>(T control) where T : FormControl
    {
        control.ShownWhen = () => _page == RanksPage && _rankFrame;
        return control;
    }
}
