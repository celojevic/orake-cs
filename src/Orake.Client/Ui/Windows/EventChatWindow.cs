using Orake.Client.Graphics;
using Orake.Common.Game;
using Orake.Common.Text;

namespace Orake.Client.Ui.Windows;

/// <summary>
/// An NPC conversation in the chat box's place (VB6 <c>DrawEventChat</c>, <c>Chat_MouseDown</c>/<c>Chat_MouseUp</c>, and
/// the window part of <c>Events_HandleEventUpdate</c>): the face above the box, the text, and either [Continue] or the
/// menu choices. Shown by the core's <c>ConversationUpdated</c>, hidden by <c>ConversationClosed</c>.
/// </summary>
public sealed class EventChatWindow : HudWindow
{
    /// <summary>The y of the [Continue] text and of the lowest menu choice (choices go up 15 pixels each).</summary>
    public const int ContinueY = 100, LastOptionY = 115, OptionSpacing = 15;

    private int _pressedOption;
    private bool _continuePressed;

    public EventChatWindow(Hud hud)
        : base(hud, GuiWindowId.EventChat)
    {
        var events = Client.EventSystem;
        events.ConversationUpdated += _ =>
        {
            _pressedOption = 0;
            _continuePressed = false;
            Hud.SetVisible(GuiWindowId.EventChat, true);
            Hud.InChat = true;
        };
        events.ConversationClosed += () =>
        {
            Hud.SetVisible(GuiWindowId.EventChat, false);
            Hud.InChat = false;
        };
    }

    /// <summary>
    /// While the quest dialogue is up, the conversation neither draws nor takes clicks (VB6 <c>Exit Sub</c>), so the
    /// click goes on to the quest dialogue behind it. (VB6 stopped the mouse here, leaving the dialogue unclickable.)
    /// </summary>
    public override bool ClickThrough => Hud.IsVisible(GuiWindowId.QuestDialogue);

    /// <summary>
    /// VB6 <c>Chat_MouseDown</c>/<c>Chat_MouseUp</c>'s hit test for menu choices: choice n (text line n + 1, when not
    /// empty) is "[text]" in the default font, centred, at y + 115 - (n - 1) * 15, 14 pixels high. Returns the choice
    /// under the point, or 0.
    /// </summary>
    public static int MenuOptionAt(GuiWindow area, SubEvent? current, int x, int y, Func<string, int> textWidth)
    {
        if (current is not { Command: EventCommand.Menu })
        {
            return 0;
        }

        for (var i = 1; i <= current.Text.Length - 2; i++)
        {
            var text = current.Text[i + 1];
            if (VbString.TrimToNull(text).Length == 0)
            {
                continue;
            }

            var width = textWidth("[" + VbString.Trim(text) + "]");
            var left = area.X + GuiLayout.VbLong((area.Width / 2.0) - (width / 2.0));
            var top = area.Y + LastOptionY - ((i - 1) * OptionSpacing);
            if (x >= left && x <= left + width && y >= top && y <= top + 14)
            {
                return i;
            }
        }

        return 0;
    }

    /// <summary>VB6's hit test for [Continue] (default font, centred, at y + 100).</summary>
    public static bool OnContinue(GuiWindow area, int x, int y, Func<string, int> textWidth)
    {
        var width = textWidth("[Continue]");
        var left = area.X + GuiLayout.VbLong((area.Width / 2.0) - (width / 2.0));
        var top = area.Y + ContinueY;
        return x >= left && x <= left + width && y >= top && y <= top + 14;
    }

    /// <summary>VB6 <c>DrawEventChat</c>.</summary>
    public override void Draw()
    {
        if (Hud.IsVisible(GuiWindowId.QuestDialogue) || State.Events.Current is not { } current)
        {
            return;
        }

        var a = Area;
        var georgia = R.Fonts.Georgia;

        // The face above the box: data value 1 when set (for a menu that is choice 1's step, as in VB6), else our sprite.
        var face = current.Data.Length > 1 && current.Data[1] > 0 ? current.Data[1] : State.Me?.Sprite ?? 0;
        R.RenderTexture(TextureSet.NpcFace, face, a.X, a.Y - 288, 32, 0, 272, 288, 272, 288);
        WindowArt.Background(R, 19, a);
        var first = current.Text.Length > 1 ? VbString.Trim(current.Text[1]) : string.Empty;
        switch (current.Command)
        {
            case EventCommand.Menu:
                R.RenderText(georgia, ChatBuffer.WordWrap(first, a.Width - 20, R.TextWidth), a.X + 10, a.Y + 10, VbColors.White);
                for (var i = 1; i <= current.Text.Length - 2; i++)
                {
                    if (VbString.TrimToNull(current.Text[i + 1]).Length > 0)
                    {
                        DrawChoice(VbString.Trim(current.Text[i + 1]), a.Y + LastOptionY - ((i - 1) * OptionSpacing), _pressedOption == i);
                    }
                }

                break;
            case EventCommand.Message:
                R.RenderText(georgia, ChatBuffer.WordWrap(first, a.Width - 62, R.TextWidth), a.X + 35, a.Y + 15, VbColors.White);
                DrawChoice("Continue", a.Y + ContinueY, _continuePressed);
                break;
        }
    }

    /// <summary>VB6 <c>Chat_MouseDown</c>: presses a choice or [Continue].</summary>
    public override void MouseDown(MouseButton button)
    {
        if (Hud.IsVisible(GuiWindowId.QuestDialogue))
        {
            return;
        }

        var current = State.Events.Current;
        if (current?.Command == EventCommand.Menu)
        {
            var option = MenuOptionAt(Area, current, Mouse.X, Mouse.Y, R.TextWidth);
            if (option > 0)
            {
                _pressedOption = option;
            }
        }
        else if (current?.Command == EventCommand.Message && OnContinue(Area, Mouse.X, Mouse.Y, R.TextWidth))
        {
            _continuePressed = true;
        }
    }

    /// <summary>VB6 <c>Chat_MouseUp</c>: a pressed choice goes to its step (<c>Data(n)</c>), [Continue] to the next step.</summary>
    public override void MouseUp(MouseButton button)
    {
        if (Hud.IsVisible(GuiWindowId.QuestDialogue))
        {
            return;
        }

        var current = State.Events.Current;
        if (current?.Command == EventCommand.Menu)
        {
            var option = MenuOptionAt(Area, current, Mouse.X, Mouse.Y, R.TextWidth);
            if (option > 0 && option == _pressedOption && Client.EventSystem.ChooseMenuOption(option))
            {
                Hud.PlaySound(Hud.SoundButtonClick);
            }
        }
        else if (current?.Command == EventCommand.Message && _continuePressed && OnContinue(Area, Mouse.X, Mouse.Y, R.TextWidth))
        {
            Client.EventSystem.Continue();
            Hud.PlaySound(Hud.SoundButtonClick);
        }

        _pressedOption = 0;
        _continuePressed = false;
    }

    /// <summary>
    /// A choice in Georgia, centred: "&gt;&gt;&gt;text&lt;&lt;&lt;" dark grey while pressed or black while hovered, else plain
    /// black (VB6 drew it from the chat box's x, the same place).
    /// </summary>
    private void DrawChoice(string text, int y, bool pressed)
    {
        var a = Area;
        var georgia = R.Fonts.Georgia;
        var width = georgia.Width(text);
        var x = a.X + GuiLayout.VbLong((a.Width / 2.0) - (width / 2.0));
        var arrows = georgia.Width(">>>");
        if (pressed)
        {
            R.RenderText(georgia, ">>>" + text + "<<<", x - arrows, y, VbColors.DarkGrey);
        }
        else if (MouseOver(x, y, width, 14))
        {
            R.RenderText(georgia, ">>>" + text + "<<<", x - arrows, y, VbColors.Black);
        }
        else
        {
            R.RenderText(georgia, text, x, y, VbColors.Black);
        }
    }
}
