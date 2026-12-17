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
        // Every box looks at every click, so clicking another box (even one updated earlier, which marks the
        // click handled) takes the focus away from this one. Otherwise two boxes stay focused and both get the typing.
        if (input.LeftClicked)
        {
            Focused = !input.MouseHandled && input.MouseIn(Bounds);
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
        while (input.TypedTaken < input.TypedText.Count)
        {
            var c = input.TypedText[input.TypedTaken++];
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
                    // The typing after the Tab is for the box it moves to (updated after this one, or next frame).
                    input.TabTaken = true;
                    TabPressed?.Invoke();
                    return;
                default:
                    if (!char.IsControl(c) && Text.Length < MaxLength)
                    {
                        Text += c;
                    }

                    break;
            }
        }

        if (!input.TabTaken && input.Pressed(Keys.Tab) && !input.TypedText.Contains('\t'))
        {
            input.TabTaken = true;
            TabPressed?.Invoke();
        }
    }

    public void Draw(Renderer r)
    {
        // VB6 TextBox with BorderStyle None: a flat white field.
        r.Fill(Bounds, Color.White);
        if (Focused)
        {
            r.Outline(Bounds, new Color(60, 90, 160));
        }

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

    /// <summary>Drawn like the VB6 menu's label buttons: white text, yellow on hover, no box.</summary>
    public bool LabelStyle { get; set; }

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
        if (LabelStyle)
        {
            var labelWidth = r.TextWidth(Text);
            r.RenderText(Text, Bounds.X + ((Bounds.Width - labelWidth) / 2), Bounds.Y + 2,
                !Enabled ? VbColors.Grey : hover ? VbColors.Yellow : VbColors.White);
            return;
        }

        r.Fill(Bounds, hover ? new Color(120, 90, 50, 220) : new Color(70, 55, 35, 200));
        r.Outline(Bounds, new Color(30, 20, 10));
        var width = r.TextWidth(Text);
        var font = r.Fonts.Default;
        r.RenderText(font, Text, Bounds.X + ((Bounds.Width - width) / 2), Bounds.Y + Math.Max(0, (Bounds.Height - font.LineHeight) / 2),
            Enabled ? VbColors.White : VbColors.Grey);
    }
}

/// <summary>
/// A VB6 picture button (<c>Tex_Buttons</c>/<c>_h</c>/<c>_c</c> by <c>PicNum</c>): normal, hover and pressed images, with
/// the hover sound. Falls back to a text button when the game's art is missing.
/// </summary>
public sealed class ImageButton
{
    private bool _pressed;
    private bool _hovered;

    public Rectangle Bounds { get; set; }

    public int Picture { get; set; }

    /// <summary>Shown only when there is no art.</summary>
    public string FallbackText { get; set; } = string.Empty;

    public event Action? Clicked;

    /// <summary>Played when the mouse comes over the button (VB6 <c>Sound_ButtonHover</c>).</summary>
    public Action? HoverSound { get; set; }

    public void Update(InputState input)
    {
        var over = input.MouseIn(Bounds);
        if (over && !_hovered)
        {
            HoverSound?.Invoke();
        }

        _hovered = over;
        if (input.LeftClicked && over && !input.MouseHandled)
        {
            _pressed = true;
            input.MouseHandled = true;
        }

        if (input.LeftReleased)
        {
            if (_pressed && over)
            {
                Clicked?.Invoke();
            }

            _pressed = false;
        }
    }

    public void Draw(Renderer r, InputState input)
    {
        if (!r.Textures.HasArt)
        {
            new TextButton { Bounds = Bounds, Text = FallbackText }.Draw(r, input);
            return;
        }

        var set = _pressed ? TextureSet.ButtonClicked : input.MouseIn(Bounds) ? TextureSet.ButtonHover : TextureSet.Button;
        r.RenderTexture(set, Picture, Bounds.X, Bounds.Y, 0, 0, Bounds.Width, Bounds.Height, Bounds.Width, Bounds.Height);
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
