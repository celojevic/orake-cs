using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Orake.Client.Core.State;
using Orake.Client.Graphics;

namespace Orake.Client.Ui.Windows;

/// <summary>
/// The friends panel (VB6 <c>DrawFriendsList</c>, <c>FRIENDS_MouseDown</c>/<c>MouseUp</c>, <c>HandleFriendList</c>'s
/// list, and frmMain's <c>lstFriendslist</c> list box, drawn here as a list in the window): the friends who are online,
/// and the add (39) and remove (40) buttons. VB6 asked for the name with an <c>InputBox</c>; here a name field opens
/// over the bottom of the list (Enter sends, Escape or the button again cancels).
/// </summary>
public sealed class FriendsWindow : HudWindow
{
    /// <summary>VB6 buttons 39 (add friend) and 40 (remove friend).</summary>
    public const int AddButton = 39, RemoveButton = 40;

    /// <summary>VB6 <c>HandleFriendList</c>'s line when nobody is online.</summary>
    public const string NoFriendsOnline = "No friends Online";

    private readonly TextBox _name = new() { MaxLength = 20 };
    private List<string> _rows = [NoFriendsOnline];
    private int _selected = -1;
    private int _scroll;

    public FriendsWindow(Hud hud)
        : base(hud, GuiWindowId.Friends)
    {
        Client.Social.FriendsListChanged += () =>
        {
            _rows = BuildList(State.Social);
            _selected = -1;
            _scroll = 0;
        };
        _name.Submitted += SubmitName;
    }

    /// <summary>The name prompt that is open: <see cref="AddButton"/>, <see cref="RemoveButton"/>, or 0.</summary>
    public int Prompt { get; private set; }

    /// <summary>VB6 <c>HandleFriendList</c>: the online friends, or "No friends Online" when there are none.</summary>
    public static List<string> BuildList(SocialState social)
    {
        var rows = social.FriendCount == 0 ? [] : social.OnlineFriends.ToList();
        return rows.Count > 0 ? rows : [NoFriendsOnline];
    }

    /// <summary>VB6 <c>DrawFriendsList</c>, with the list box over it.</summary>
    public override void Draw()
    {
        var a = Area;
        WindowArt.Background(R, 38, a);
        R.RenderText("Friends", a.X + GuiLayout.VbLong((a.Width / 2.0) - (R.TextWidth("Friends") / 2.0)), a.Y + 5, VbColors.White);
        foreach (var number in new[] { AddButton, RemoveButton })
        {
            var b = Layout.Buttons[number];
            Hud.DrawButton(number, a.X + b.X, a.Y + b.Y);
        }

        var list = QuestLogWindow.ListBounds(a);

        // VB6 lstFriendslist's ForeColor was the system's inactive title text colour; white here.
        QuestLogWindow.DrawList(R, list, _rows, _scroll, _selected);
        if (Prompt != 0)
        {
            var label = Prompt == AddButton ? "Add Friend - name:" : "Remove Friend - name:";
            var field = PromptBounds(list);
            R.Fill(new Rectangle(list.X, field.Y - 16, list.Width, 16 + field.Height), new Color(40, 40, 40));
            R.RenderText(label, list.X + 2, field.Y - 15, VbColors.Yellow);
            _name.Draw(R);
        }
    }

    /// <summary>VB6 <c>FRIENDS_MouseDown</c>: presses a button or picks a row.</summary>
    public override void MouseDown(MouseButton button)
    {
        var a = Area;
        foreach (var number in new[] { AddButton, RemoveButton })
        {
            var b = Layout.Buttons[number];
            if (b.Contains(a.X + b.X, a.Y + b.Y, Mouse.X, Mouse.Y))
            {
                b.State = GuiButton.Clicked;
            }
        }

        var lineHeight = Math.Max(1, R.Fonts.Georgia.LineHeight);
        var row = QuestLogWindow.RowAt(QuestLogWindow.ListBounds(a), lineHeight, _scroll, _rows.Count, Mouse.X, Mouse.Y);
        if (row >= 0 && Prompt == 0)
        {
            _selected = row;
        }
    }

    /// <summary>VB6 <c>FRIENDS_MouseUp</c>: add or remove asks for a name (VB6 <c>InputBox</c>).</summary>
    public override void MouseUp(MouseButton button)
    {
        var a = Area;
        foreach (var number in new[] { AddButton, RemoveButton })
        {
            var b = Layout.Buttons[number];
            if (b.Contains(a.X + b.X, a.Y + b.Y, Mouse.X, Mouse.Y))
            {
                OpenPrompt(Prompt == number ? 0 : number);
            }
        }
    }

    /// <summary>The wheel scrolls the list.</summary>
    public override bool MouseScroll(bool down)
    {
        var visible = Math.Max(1, QuestLogWindow.ListBounds(Area).Height / Math.Max(1, R.Fonts.Georgia.LineHeight));
        _scroll = Math.Clamp(_scroll + (down ? 1 : -1), 0, Math.Max(0, _rows.Count - visible));
        return false;
    }

    /// <summary>Types into the name field while it is open (it takes the keyboard from the chat line and the game keys).</summary>
    public override void Update(double elapsedMs)
    {
        if (Prompt == 0)
        {
            return;
        }

        if (!Visible || Input.Pressed(Keys.Escape))
        {
            OpenPrompt(0);
            Input.KeyboardCaptured = true;
            return;
        }

        _name.Bounds = PromptBounds(QuestLogWindow.ListBounds(Area));
        _name.Focused = true;
        _name.Update(Input, elapsedMs);
    }

    public override void Closed() => OpenPrompt(0);

    private static Rectangle PromptBounds(Rectangle list) => new(list.X + 2, list.Bottom - 22, list.Width - 4, 20);

    private void OpenPrompt(int prompt)
    {
        Prompt = prompt;
        _name.Text = string.Empty;
        _name.Focused = prompt != 0;
    }

    /// <summary>VB6: <c>AddFriend Trim$(name)</c> or <c>RemoveFriend Trim$(name)</c>; an empty name does nothing.</summary>
    private void SubmitName()
    {
        var name = _name.Text.Trim();
        if (name.Length > 0)
        {
            if (Prompt == AddButton)
            {
                Client.Social.SendAddFriend(name);
            }
            else if (Prompt == RemoveButton)
            {
                Client.Social.SendRemoveFriend(name);
            }
        }

        OpenPrompt(0);
    }
}
