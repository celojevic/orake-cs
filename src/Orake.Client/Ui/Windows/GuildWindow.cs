using Orake.Client.Graphics;
using Orake.Common.Game;
using Orake.Common.Text;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.Ui.Windows;

/// <summary>
/// The guild panel (VB6 <c>DrawGuildMenu</c>, <c>Guild_MouseDown</c>/<c>MouseUp</c> and its <c>HandleMouseScroll</c>
/// case): name and tag in the guild colour, the message of the day, and five members at a time (online green, offline
/// red) with the scroll buttons 35 and 36. The guild admin form is a separate window.
/// </summary>
public sealed class GuildWindow(Hud hud) : HudWindow(hud, GuiWindowId.Guild)
{
    /// <summary>VB6 buttons 35 (up) and 36 (down), drawn 8 pixels left of their table position.</summary>
    public const int UpButton = 35, DownButton = 36, ButtonShiftX = -8;

    /// <summary>How many members show at once (VB6 <c>I &gt;= GuildScroll And I &lt; GuildScroll + 5</c>).</summary>
    public const int VisibleMembers = 5;

    /// <summary>VB6 <c>GuildScroll</c>: the first member shown. It started at 0 in VB6, so the first page shows members 1-4.</summary>
    public int Scroll { get; private set; }

    /// <summary>VB6's scroll step: up while above 1; down while below <c>MAX_GUILD_MEMBERS - 4</c> and the next member has a name.</summary>
    public static int ScrollStep(Guild guild, int scroll, bool down)
    {
        if (!down)
        {
            return scroll > 1 ? scroll - 1 : scroll;
        }

        return scroll < MaxGuildMembers - 4 && scroll + 1 <= MaxGuildMembers && guild.Members[scroll + 1].UserName.Length > 0
            ? scroll + 1
            : scroll;
    }

    /// <summary>The members drawn for a scroll position: (member, row) for named members from <paramref name="scroll"/> to scroll + 4.</summary>
    public static IEnumerable<(int Member, int Row)> ShownMembers(Guild guild, int scroll)
    {
        for (var i = Math.Max(1, scroll); i < scroll + VisibleMembers && i <= MaxGuildMembers; i++)
        {
            if (guild.Members[i].UserName.Length > 0)
            {
                yield return (i, i - scroll);
            }
        }
    }

    /// <summary>VB6 <c>DrawGuildMenu</c>. Headings are centred by their default-font width, as VB6 measured them.</summary>
    public override void Draw()
    {
        var a = Area;
        var georgia = R.Fonts.Georgia;
        WindowArt.Background(R, 52, a);
        Centred(R.Fonts.Default, "Guild Menu", "Guild Menu", 5, VbColors.White);
        var guild = State.Social.Guild;
        if (VbString.TrimToNull(guild.Name).Length == 0)
        {
            Centred(georgia, "You are not in a Guild.", "You are not in a Guild.", 25, VbColors.White);
            return;
        }

        var title = "Name: " + VbString.Trim(guild.Name) + " | Tag: " + VbString.TrimToNull(guild.Tag);
        Centred(georgia, title, title, 25, guild.Color);
        R.RenderText(georgia, "Message of the Day:", a.X + Half(a.Width, R.TextWidth("Message Of The Day:")) + 3, a.Y + 38, VbColors.White);
        R.RenderText(georgia, ChatBuffer.WordWrap(VbString.TrimToNull(guild.Welcome), a.Width - 20, R.TextWidth), a.X + 10, a.Y + 50, VbColors.White);
        R.RenderText(georgia, "- Guild Members -", a.X + Half(a.Width, R.TextWidth("- Guild Members -")) + 1, a.Y + 102, VbColors.White);
        if (State.Me is { } me && me.GuildName.Length > 0)
        {
            foreach (var (member, row) in ShownMembers(guild, Scroll))
            {
                var m = guild.Members[member];
                R.RenderText("-  " + m.UserName, a.X + 25, a.Y + 120 + (row * 14), m.Online ? VbColors.Green : VbColors.Red);
            }
        }

        foreach (var number in new[] { UpButton, DownButton })
        {
            var b = Layout.Buttons[number];
            Hud.DrawButton(number, a.X + b.X + ButtonShiftX, a.Y + b.Y);
        }
    }

    /// <summary>VB6 <c>Guild_MouseDown</c>: presses a scroll button.</summary>
    public override void MouseDown(MouseButton button)
    {
        foreach (var number in new[] { UpButton, DownButton })
        {
            var b = Layout.Buttons[number];
            if (b.Contains(Area.X + b.X + ButtonShiftX, Area.Y + b.Y, Mouse.X, Mouse.Y))
            {
                b.State = GuiButton.Clicked;
            }
        }
    }

    /// <summary>VB6 <c>Guild_MouseUp</c>: scrolls the member list.</summary>
    public override void MouseUp(MouseButton button)
    {
        foreach (var number in new[] { UpButton, DownButton })
        {
            var b = Layout.Buttons[number];
            if (b.Contains(Area.X + b.X + ButtonShiftX, Area.Y + b.Y, Mouse.X, Mouse.Y) && b.State == GuiButton.Clicked)
            {
                Scroll = ScrollStep(State.Social.Guild, Scroll, number == DownButton);
                Hud.PlaySound(Hud.SoundButtonClick);
            }
        }

        Layout.ResetClickedButtons();
    }

    /// <summary>VB6 <c>HandleMouseScroll</c>, <c>GUI_GUILD</c>: the wheel scrolls the members and goes on to the windows behind.</summary>
    public override bool MouseScroll(bool down)
    {
        Scroll = ScrollStep(State.Social.Guild, Scroll, down);
        return true;
    }

    private static int Half(int size, int width) => GuiLayout.VbLong((size / 2.0) - (width / 2.0));

    private void Centred(IGameFont font, string text, string measured, int offsetY, int colour) =>
        R.RenderText(font, text, Area.X + Half(Area.Width, R.TextWidth(measured)), Area.Y + offsetY, colour);
}
