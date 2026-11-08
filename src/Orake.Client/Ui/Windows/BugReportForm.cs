using Microsoft.Xna.Framework;
using Orake.Client.Graphics;

namespace Orake.Client.Ui.Windows;

/// <summary>
/// The bug report form (VB6 <c>frmBugReport</c>, opened by /bugreport or the "Report a Bug" text): a description, "Can
/// you replicate the above bug?" Yes/No, Send and Cancel. VB6's message boxes (the warning on opening, "You must fill
/// out all of the information or click cancel.") are shown inside the form.
/// </summary>
public sealed class BugReportForm(Hud hud) : HudForm(hud)
{
    /// <summary>VB6 <c>txtBugReport</c>'s starting text (frmBugReport.frx).</summary>
    public const string Placeholder =
        "Please describe in detail the bug you are reporting and how to replicate the bug. The more information you provide for us the better.";

    /// <summary>The other starting text VB6 checked for (suggestions; the check box was hidden).</summary>
    public const string SuggestionPlaceholder =
        "Please describe in detail the suggestion you are submitting. This is a submissin only and may or may not be added/changed.";

    public const string Warning = "Abusing this system will result in punishment!";

    public const string Incomplete = "You must fill out all of the information or click cancel.";

    /// <summary>The longest report that can be typed.</summary>
    public const int MaxLength = 2000;

    private double _blink;

    /// <summary>VB6 <c>txtBugReport.Text</c>.</summary>
    public string Text { get; set; } = Placeholder;

    /// <summary>VB6 <c>OptYes</c>/<c>OptNo</c>: null until one is picked.</summary>
    public bool? CanReplicate { get; set; }

    /// <summary>The form's message line (VB6 <c>MsgBox</c>).</summary>
    public string Message { get; private set; } = Warning;

    /// <summary>VB6 <c>btnSend_Click</c>'s checks: the "replicate" answer to send, or null when something is missing.</summary>
    public static string? Validate(string text, bool? canReplicate)
    {
        if (text.Length == 0 || text == Placeholder || text == SuggestionPlaceholder || canReplicate is null)
        {
            return null;
        }

        return canReplicate.Value ? "Yes" : "No";
    }

    private Rectangle Bounds => new((R.ScreenWidth - 440) / 2, (R.ScreenHeight - 260) / 2, 440, 260);

    private Rectangle TextArea => new(Bounds.X + 10, Bounds.Y + 50, Bounds.Width - 20, 120);

    private Rectangle YesOption => new(Bounds.X + 30, Bounds.Y + 196, 60, 16);

    private Rectangle NoOption => new(Bounds.X + 104, Bounds.Y + 196, 60, 16);

    private Rectangle SendButton => new(Bounds.X + 10, Bounds.Bottom - 32, 170, 24);

    private Rectangle CancelButton => new(Bounds.Right - 180, Bounds.Bottom - 32, 170, 24);

    /// <summary>VB6 <c>Form_Load</c>: the warning, no answer picked.</summary>
    protected override void Opened()
    {
        Text = Placeholder;
        CanReplicate = null;
        Message = Warning;
    }

    public override void Update(double elapsedMs)
    {
        _blink += elapsedMs;
        var input = Input;
        if (input.LeftClicked)
        {
            if (input.MouseIn(TextArea) && (Text == Placeholder || Text == SuggestionPlaceholder))
            {
                // VB6 txtBugReport_Click.
                Text = string.Empty;
            }
            else if (input.MouseIn(YesOption))
            {
                CanReplicate = true;
            }
            else if (input.MouseIn(NoOption))
            {
                CanReplicate = false;
            }
            else if (input.MouseIn(SendButton))
            {
                Send();
                return;
            }
            else if (input.MouseIn(CancelButton))
            {
                // VB6 btnCancel_Click.
                Hud.PlaySound("C2.mp3");
                Close();
                return;
            }
        }

        foreach (var c in input.TypedText)
        {
            if (Text == Placeholder || Text == SuggestionPlaceholder)
            {
                Text = string.Empty;
            }

            switch (c)
            {
                case '\b':
                    if (Text.EndsWith("\r\n", StringComparison.Ordinal))
                    {
                        Text = Text[..^2];
                    }
                    else if (Text.Length > 0)
                    {
                        Text = Text[..^1];
                    }

                    break;
                case '\r' or '\n':
                    if (Text.Length < MaxLength - 1)
                    {
                        Text += "\r\n";
                    }

                    break;
                default:
                    if (!char.IsControl(c) && Text.Length < MaxLength)
                    {
                        Text += c;
                    }

                    break;
            }
        }
    }

    public override void Draw()
    {
        var r = R;
        var bounds = Bounds;
        DrawFrame(bounds, "Bug Report");
        r.RenderText(Message, bounds.X + 10, bounds.Y + 30, Message == Warning ? VbColors.Red : VbColors.BrightRed);

        var area = TextArea;
        r.Fill(area, Color.White);
        r.Outline(area, new Color(128, 128, 128));
        var lineHeight = r.Fonts.Default.LineHeight;
        var lines = Wrap(Text + ((_blink % 1000) < 500 && Text != Placeholder ? "|" : string.Empty), area.Width - 8);
        var visible = Math.Max(1, (area.Height - 6) / lineHeight);
        var first = Math.Max(0, lines.Count - visible);
        for (var i = first; i < lines.Count; i++)
        {
            r.RenderText(lines[i], area.X + 4, area.Y + 3 + ((i - first) * lineHeight), Text == Placeholder ? VbColors.DarkGrey : VbColors.Black);
        }

        r.RenderText("Can you replicate the above bug?", bounds.X + 10, bounds.Y + 178, VbColors.Black);
        DrawOption(YesOption, "Yes", CanReplicate == true);
        DrawOption(NoOption, "No", CanReplicate == false);
        DrawButton(SendButton, "Send");
        DrawButton(CancelButton, "Cancel");
    }

    /// <summary>VB6 <c>btnSend_Click</c>.</summary>
    private void Send()
    {
        Hud.PlaySound("C1.mp3");
        var answer = Validate(Text, CanReplicate);
        if (answer is null)
        {
            Message = Incomplete;
            return;
        }

        // VB6 sent the hidden "Is Suggestion?" check box's value, always 0.
        Client.Session.SendBugReport(Text.Trim(), false, answer);
        Close();
    }

    private List<string> Wrap(string text, int width)
    {
        var lines = new List<string>();
        foreach (var paragraph in text.Split("\r\n"))
        {
            var line = string.Empty;
            foreach (var word in paragraph.Split(' '))
            {
                var candidate = line.Length == 0 ? word : line + " " + word;
                if (line.Length > 0 && R.TextWidth(candidate) > width)
                {
                    lines.Add(line);
                    line = word;
                }
                else
                {
                    line = candidate;
                }
            }

            lines.Add(line);
        }

        return lines;
    }

    private void DrawOption(Rectangle area, string caption, bool selected)
    {
        var circle = new Rectangle(area.X, area.Y + 2, 11, 11);
        R.Fill(circle, Color.White);
        R.Outline(circle, new Color(64, 64, 64));
        if (selected)
        {
            R.Fill(new Rectangle(circle.X + 3, circle.Y + 3, 5, 5), Color.Black);
        }

        R.RenderText(caption, area.X + 16, area.Y, VbColors.Black);
    }

    private void DrawButton(Rectangle area, string caption)
    {
        var hover = Input.MouseIn(area);
        R.Fill(area, hover ? new Color(225, 225, 225) : new Color(212, 208, 200));
        R.Outline(area, new Color(64, 64, 64));
        R.RenderText(caption, area.X + ((area.Width - R.TextWidth(caption)) / 2f), area.Y + 5, VbColors.Black);
    }
}
