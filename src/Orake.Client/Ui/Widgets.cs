using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Orake.Client.Graphics;
using Orake.Client.Input;

namespace Orake.Client.Ui;

/// <summary>A one-line text field (stands in for the VB6 TextBox controls on the forms).</summary>
public sealed class TextBox
{
    private double _blink;

    public Rectangle Bounds { get; set; }

    public string Text { get; set; } = string.Empty;

    public int MaxLength { get; set; } = 64;

    /// <summary>VB6 <c>PasswordChar</c>.</summary>
    public char? PasswordChar { get; set; }

    public bool Focused { get; set; }

    /// <summary>Enter was pressed while focused.</summary>
    public event Action? Submitted;

    /// <summary>Tab was pressed while focused.</summary>
    public event Action? TabPressed;

    public void Update(InputState input, double elapsedMs)
    {
        if (input.LeftClicked && !input.MouseHandled)
        {
            Focused = input.MouseIn(Bounds);
            if (Focused)
            {
                input.MouseHandled = true;
            }
        }

        if (!Focused)
        {
            return;
        }

        _blink += elapsedMs;
        input.KeyboardCaptured = true;
        foreach (var c in input.TypedText)
        {
            switch (c)
            {
                case '\b':
                    if (Text.Length > 0)
                    {
                        Text = Text[..^1];
                    }

                    break;
                case '\r':
                case '\n':
                    Submitted?.Invoke();
                    break;
                case '\t':
                    TabPressed?.Invoke();
                    break;
                default:
                    if (!char.IsControl(c) && Text.Length < MaxLength)
                    {
                        Text += c;
                    }

                    break;
            }
        }

        if (input.Pressed(Keys.Tab) && !input.TypedText.Contains('\t'))
        {
            TabPressed?.Invoke();
        }
    }

    public void Draw(Renderer r)
    {
        r.Fill(Bounds, new Color(255, 255, 255, 230));
        r.Outline(Bounds, Focused ? new Color(60, 90, 160) : new Color(90, 90, 90));
        var shown = PasswordChar is { } mask ? new string(mask, Text.Length) : Text;
        if (Focused && (_blink % 1000) < 500)
        {
            shown += "|";
        }

        var font = r.Fonts.Default;
        r.RenderText(font, shown, Bounds.X + 3, Bounds.Y + Math.Max(0, (Bounds.Height - font.LineHeight) / 2), VbColors.Black);
    }
}

/// <summary>A clickable text label (the VB6 forms used labels as buttons, e.g. <c>lblLAccept</c>).</summary>
public sealed class TextButton
{
    public Rectangle Bounds { get; set; }

    public string Text { get; set; } = string.Empty;

    public bool Enabled { get; set; } = true;

    public event Action? Clicked;

    public void Update(InputState input)
    {
        if (Enabled && input.LeftClicked && !input.MouseHandled && input.MouseIn(Bounds))
        {
            input.MouseHandled = true;
            Clicked?.Invoke();
        }
    }

    public void Draw(Renderer r, InputState input)
    {
        var hover = Enabled && input.MouseIn(Bounds);
        r.Fill(Bounds, hover ? new Color(120, 90, 50, 220) : new Color(70, 55, 35, 200));
        r.Outline(Bounds, new Color(30, 20, 10));
        var width = r.TextWidth(Text);
        var font = r.Fonts.Default;
        r.RenderText(font, Text, Bounds.X + ((Bounds.Width - width) / 2), Bounds.Y + Math.Max(0, (Bounds.Height - font.LineHeight) / 2),
            Enabled ? VbColors.White : VbColors.Grey);
    }
}

/// <summary>A modal message (VB6 <c>MsgBox</c>); click or press Enter to close.</summary>
public sealed class MessageBox
{
    private readonly Queue<string> _messages = new();

    public bool Visible => _messages.Count > 0;

    public void Show(string message) => _messages.Enqueue(message);

    /// <summary>Takes all input while visible.</summary>
    public void Update(InputState input)
    {
        if (!Visible)
        {
            return;
        }

        if (input.LeftClicked || input.Pressed(Keys.Enter) || input.Pressed(Keys.Escape))
        {
            _messages.Dequeue();
        }

        input.MouseHandled = true;
        input.KeyboardCaptured = true;
    }

    public void Draw(Renderer r)
    {
        if (!Visible)
        {
            return;
        }

        var lines = Wrap(r, _messages.Peek(), 360);
        var height = 40 + (lines.Count * r.Fonts.Default.LineHeight);
        var box = new Rectangle((r.ScreenWidth - 400) / 2, (r.ScreenHeight - height) / 2, 400, height);
        r.Fill(new Rectangle(0, 0, r.ScreenWidth, r.ScreenHeight), new Color(0, 0, 0, 120));
        r.Fill(box, new Color(235, 225, 200));
        r.Outline(box, new Color(60, 40, 20), 2);
        for (var i = 0; i < lines.Count; i++)
        {
            r.RenderText(lines[i], box.X + 20, box.Y + 14 + (i * r.Fonts.Default.LineHeight), VbColors.Black);
        }

        r.RenderText("(click to close)", box.Right - 20 - r.TextWidth("(click to close)"), box.Bottom - 18, VbColors.DarkGrey);
    }

    /// <summary>Word-wraps text to a pixel width with the default font.</summary>
    public static List<string> Wrap(Renderer r, string text, int width)
    {
        var lines = new List<string>();
        foreach (var paragraph in text.Replace("\r\n", "\n").Split('\n'))
        {
            var line = string.Empty;
            foreach (var word in paragraph.Split(' '))
            {
                var candidate = line.Length == 0 ? word : line + " " + word;
                if (line.Length > 0 && r.TextWidth(candidate) > width)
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
}
