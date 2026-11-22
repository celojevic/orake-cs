using Orake.Client.Graphics;

namespace Orake.Client.Ui.Windows;

/// <summary>
/// The new-name box in the chat box's place, opened when a name change item is used (VB6 <c>HandleAskChangeName</c>,
/// <c>DrawChangeName</c>, <c>ChangeName_MouseDown</c>/<c>MouseUp</c>, the change-name part of <c>HandleKeyPresses</c>).
/// VB6's Windows message boxes (the length and character checks, "Do you want your name to be ...?") are shown in
/// the <see cref="DialogueWindow"/>.
/// </summary>
public sealed class ChangeNameWindow : HudWindow
{
    /// <summary>VB6 <c>ChangeNameText</c>.</summary>
    public const string Question = "What would you like your new name to be?";

    /// <summary>The longest text that can be typed (VB6 had no limit; names over 12 characters are refused anyway).</summary>
    public const int MaxLength = 20;

    private double _blink;
    private bool _showCaret = true;
    private bool _acceptPressed;
    private bool _closePressed;
    private int _hoverSound;

    public ChangeNameWindow(Hud hud)
        : base(hud, GuiWindowId.ChangeName)
    {
        hud.Context.Client.Session.ChangeNameRequested += Open;
    }

    /// <summary>VB6 <c>sDialogue</c>.</summary>
    public string Text { get; private set; } = string.Empty;

    public override bool WantsTextInput => true;

    /// <summary>
    /// VB6 <c>ChangeName_MouseUp</c>'s checks: null when the name can be asked about, else the message VB6 showed
    /// (blank text is ignored, so it gives an empty message).
    /// </summary>
    public static string? ValidateName(string name)
    {
        if (name.Trim().Length == 0)
        {
            return string.Empty;
        }

        if (!IsAlphaNumeric(name))
        {
            return "Invalid name, only letters, numbers, spaces, and _ allowed in names.";
        }

        var length = name.Trim().Length;
        return length is < 3 or > 12 ? "Character name must be at least three characters in length and cannot exceed 12 characters!" : null;
    }

    /// <summary>VB6 <c>isAlphaNumeric</c>: letters, digits, spaces and underscores (false for empty text).</summary>
    public static bool IsAlphaNumeric(string text) =>
        text.Length > 0 && text.All(c => c is ' ' or '_' || char.IsAsciiLetterOrDigit(c));

    /// <summary>VB6 <c>HandleAskChangeName</c>: opens the box and closes the inventory.</summary>
    public void Open()
    {
        Text = string.Empty;
        _acceptPressed = _closePressed = false;
        Hud.SetVisible(GuiWindowId.ChangeName, true);
        Hud.SetVisible(GuiWindowId.Inventory, false);
        Hud.InChat = true;
    }

    /// <summary>VB6 <c>SendChangeName</c>: sends the name and closes the box.</summary>
    public void SendName(string name)
    {
        Client.Session.SendChangeName(name.Trim());
        Hud.SetVisible(GuiWindowId.ChangeName, false);
    }

    public override void Update(double elapsedMs)
    {
        _blink += elapsedMs;
        if (_blink >= 500)
        {
            _blink -= 500;
            _showCaret = !_showCaret;
        }
    }

    /// <summary>VB6 <c>DrawChangeName</c>.</summary>
    public override void Draw()
    {
        var (x, y, width, height) = (Area.X, Area.Y, Area.Width, Area.Height);
        var georgia = R.Fonts.Georgia;
        R.RenderTexture(TextureSet.Gui, 18, x, y, 0, 0, width, height, width, height);
        R.RenderText(georgia, Question, x + ((width / 2f) - (georgia.Width(Question) / 2f)), y + 40, VbColors.White);
        R.RenderText(georgia, Text + (_showCaret ? "|" : string.Empty), x + 44, y + 64, VbColors.White);
        DrawLink("[Accept]", y + 96, 1, _acceptPressed);
        DrawLink("[Close]", y + 114, 2, _closePressed);
    }

    /// <summary>VB6 <c>ChangeName_MouseDown</c>.</summary>
    public override void MouseDown(MouseButton button)
    {
        _acceptPressed = OverButton("[Accept]", 96);
        _closePressed = OverButton("[Close]", 114);
    }

    /// <summary>VB6 <c>ChangeName_MouseUp</c>: [Accept] checks the name and asks to confirm it; [Close] closes the box.</summary>
    public override void MouseUp(MouseButton button)
    {
        if (OverButton("[Accept]", 96) && _acceptPressed)
        {
            Accept();
            Hud.PlaySound(Hud.SoundButtonClick);
        }

        if (OverButton("[Close]", 114) && _closePressed)
        {
            Hud.PlaySound(Hud.SoundButtonClick);
            Hud.SetVisible(GuiWindowId.ChangeName, false);
        }

        _acceptPressed = _closePressed = false;
    }

    /// <summary>The change-name part of VB6 <c>HandleKeyPresses</c>.</summary>
    public override void TextInput(char c)
    {
        switch (c)
        {
            case '\b':
                if (Text.Length > 0)
                {
                    Text = Text[..^1];
                }

                break;
            case '\r' or '\n':
                Accept();
                break;
            case '\t':
                break;
            default:
                if (!char.IsControl(c) && Text.Length < MaxLength)
                {
                    Text += c;
                }

                break;
        }
    }

    public override void Closed()
    {
        Text = string.Empty;
        _acceptPressed = _closePressed = false;
        Hud.InChat = false;
    }

    private void Accept()
    {
        var dialogue = Hud.Window<DialogueWindow>();
        var problem = ValidateName(Text);
        if (problem is null)
        {
            dialogue?.Show("Are you sure?", $"Do you want your name to be {Text}?", DialogueType.ChangeName, true, textData: Text);
        }
        else if (problem.Length > 0)
        {
            dialogue?.Show("NOTICE", problem, DialogueType.Notice);
        }
    }

    private bool OverButton(string caption, int offsetY)
    {
        var width = R.TextWidth(caption);
        var x = Area.X + ((Area.Width / 2f) - (width / 2f));
        return Mouse.X >= x && Mouse.X <= x + width && Mouse.Y >= Area.Y + offsetY && Mouse.Y <= Area.Y + offsetY + 14;
    }

    private void DrawLink(string caption, int y, int soundId, bool pressed)
    {
        var georgia = R.Fonts.Georgia;
        var width = georgia.Width(caption);
        var x = Area.X + ((Area.Width / 2f) - (width / 2f));
        int colour;
        if (pressed)
        {
            colour = VbColors.Grey;
        }
        else if (Mouse.X >= x && Mouse.X <= x + width && Mouse.Y >= y && Mouse.Y <= y + 14)
        {
            colour = VbColors.White;
            if (_hoverSound != soundId)
            {
                Hud.PlaySound(Hud.SoundButtonHover);
                _hoverSound = soundId;
            }
        }
        else
        {
            colour = VbColors.Black;
            if (_hoverSound == soundId)
            {
                _hoverSound = 0;
            }
        }

        R.RenderText(georgia, caption, x, y, colour);
    }
}
