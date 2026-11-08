using System.Globalization;
using Microsoft.Xna.Framework;
using Orake.Client.Graphics;

namespace Orake.Client.Ui.Windows;

/// <summary>
/// The anti-bot captcha (VB6 <c>frmCaptcha</c>, a separate form; here a window in the middle of the screen): the code
/// to type with a 60 second countdown, a text box, Submit and Refresh. The core checks the answer and counts the tries
/// (<see cref="Core.Features.SessionFeature.SubmitCaptcha"/>); three failures log out.
/// </summary>
public sealed class CaptchaWindow : HudWindow
{
    /// <summary>VB6 <c>txtCode</c>'s starting text.</summary>
    public const string Placeholder = "Enter Captcha Here";

    private const int MaxLength = 16;

    private int _lastTries;
    private bool _submitted;
    private double _blink;
    private bool _showCaret = true;

    public CaptchaWindow(Hud hud)
        : base(hud, GuiWindowId.Captcha)
    {
        var session = hud.Context.Client.Session;
        session.CaptchaShown += () => hud.SetVisible(GuiWindowId.Captcha, true);
        session.CaptchaSolved += () => hud.SetVisible(GuiWindowId.Captcha, false);
        session.CaptchaFailed += () => hud.SetVisible(GuiWindowId.Captcha, false);
    }

    /// <summary>VB6 <c>txtCode.Text</c>.</summary>
    public string Text { get; private set; } = Placeholder;

    /// <summary>VB6 <c>lvlstatus.Caption</c>.</summary>
    public string Status { get; private set; } = string.Empty;

    public override bool WantsTextInput => true;

    /// <summary>The status line after a failed try (VB6 <c>Command4_Click</c> and <c>check_captcha_time</c>).</summary>
    public static string FailureStatus(int tries, bool timedOut) =>
        $"Status: [Failed {tries} / 3] " + (timedOut ? "Timer ran out." : "Captcha was entered incorrectly.");

    private Rectangle Picture => new(Area.X + 8, Area.Y + 8, Area.Width - 16, 105);

    private Rectangle TextField => new(Area.X + 8, Area.Y + 118, Area.Width - 16, 24);

    private Rectangle SubmitButton => new(Area.X + 8, Area.Y + 150, 153, 20);

    private Rectangle RefreshButton => new(Area.X + 169, Area.Y + 150, Area.Width - 177, 20);

    /// <summary>VB6 <c>Form_Load</c> with <c>StartUpPosition = CenterOwner</c>.</summary>
    public override void Opened()
    {
        Area.X = (Layout.ScreenWidth - Area.Width) / 2;
        Area.Y = (Layout.ScreenHeight - Area.Height) / 2;
        Text = Placeholder;
        Status = string.Empty;
        _lastTries = State.Session.CaptchaTries;
    }

    /// <summary>Notices a try the countdown used up (VB6 <c>check_captcha_time</c>'s status line) and blinks the caret.</summary>
    public override void Update(double elapsedMs)
    {
        _blink += elapsedMs;
        if (_blink >= 500)
        {
            _blink -= 500;
            _showCaret = !_showCaret;
        }

        if (!Visible)
        {
            return;
        }

        var tries = State.Session.CaptchaTries;
        if (tries != _lastTries)
        {
            if (tries > _lastTries)
            {
                Status = FailureStatus(tries, timedOut: !_submitted);
                Text = string.Empty;
            }

            _lastTries = tries;
        }

        _submitted = false;
    }

    public override void Draw()
    {
        var r = R;
        var session = State.Session;
        r.RenderTextureRectangle(Area.X, Area.Y, Area.Width, Area.Height);
        DrawCode(session.CaptchaCode);
        r.RenderText(Status, Picture.X + 2, Picture.Y + 2, VbColors.Yellow);
        var countdown = session.CaptchaCountdown.ToString(CultureInfo.InvariantCulture);
        r.RenderText(countdown, Picture.Right - 8 - r.TextWidth(countdown), Picture.Bottom - 18, VbColors.Red);

        r.Fill(TextField, Color.White);
        r.Outline(TextField, new Color(90, 90, 90));
        var shown = Text + (_showCaret && Text != Placeholder ? "|" : string.Empty);
        r.RenderText(shown, TextField.X + ((TextField.Width - r.TextWidth(Text)) / 2f), TextField.Y + 5, VbColors.Black);

        DrawButton(SubmitButton, "Submit");
        DrawButton(RefreshButton, "Refresh");
    }

    /// <summary>VB6 <c>txtCode_Click</c> (clears the placeholder), <c>Command4_Click</c> (Submit) and <c>btnredo_Click</c> (Refresh).</summary>
    public override void MouseDown(MouseButton button)
    {
        if (button != MouseButton.Left)
        {
            return;
        }

        if (Input.MouseIn(TextField) && Text == Placeholder)
        {
            Text = string.Empty;
        }
        else if (Input.MouseIn(SubmitButton))
        {
            Submit();
        }
        else if (Input.MouseIn(RefreshButton))
        {
            Client.Session.NewCaptchaCode();
            Text = string.Empty;
        }
    }

    public override void TextInput(char c)
    {
        if (Text == Placeholder)
        {
            Text = string.Empty;
        }

        switch (c)
        {
            case '\b':
                if (Text.Length > 0)
                {
                    Text = Text[..^1];
                }

                break;
            case '\r' or '\n':
                Submit();
                break;
            default:
                if (!char.IsControl(c) && Text.Length < MaxLength)
                {
                    Text += c;
                }

                break;
        }
    }

    private void Submit()
    {
        _submitted = true;
        if (Client.Session.SubmitCaptcha(Text))
        {
            Status = "Status: Captcha entered correctly.";
        }
    }

    /// <summary>VB6 <c>MakeCaptchaImage</c>: the code on a noisy picture, each letter shifted a little.</summary>
    private void DrawCode(string code)
    {
        var r = R;
        var picture = Picture;
        r.Fill(picture, new Color(40, 44, 52));
        var random = new Random(code.GetHashCode(StringComparison.Ordinal));
        for (var i = 0; i < 40; i++)
        {
            var noise = new Rectangle(picture.X + random.Next(picture.Width - 4), picture.Y + random.Next(picture.Height - 2), random.Next(4, 30), 1);
            r.Fill(noise, new Color(random.Next(80, 200), random.Next(80, 200), random.Next(80, 200)));
        }

        var georgia = r.Fonts.Georgia;
        var x = picture.X + ((picture.Width - (code.Length * 22)) / 2f);
        foreach (var c in code)
        {
            var colour = new Color(random.Next(170, 256), random.Next(170, 256), random.Next(170, 256));
            r.RenderText(georgia, c.ToString(), x + random.Next(-3, 4), picture.Y + 40 + random.Next(-12, 13), colour);
            x += 22;
        }
    }

    private void DrawButton(Rectangle area, string caption)
    {
        var hover = Input.MouseIn(area);
        R.Fill(area, hover ? new Color(225, 225, 225) : new Color(212, 208, 200));
        R.Outline(area, new Color(64, 64, 64));
        R.RenderText(caption, area.X + ((area.Width - R.TextWidth(caption)) / 2f), area.Y + 3, VbColors.Black);
    }
}
