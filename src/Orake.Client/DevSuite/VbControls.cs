using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Orake.Client.Graphics;
using Orake.Client.Input;

namespace Orake.Client.DevSuite;

/// <summary>
/// The VB6 intrinsic controls the DevSuite forms are made of, with VB6's event rules: setting <c>.Value</c>,
/// <c>.Text</c> or <c>.ListIndex</c> in code raises the same event as the user changing it (when the value changes),
/// so the ported form code can stay as VB6 wrote it. <see cref="Bounds"/> is relative to the form's client area.
/// </summary>
public abstract class VbControl(VbControl? parent, int x, int y, int width, int height)
{
    public static readonly Color Face = new(212, 208, 200);
    public static readonly Color Light = new(255, 255, 255);
    public static readonly Color Shadow = new(128, 128, 128);
    public static readonly Color DarkShadow = new(64, 64, 64);
    public static readonly Color Ink = new(0, 0, 0);
    public static readonly Color GreyText = new(128, 128, 128);
    public static readonly Color Selection = new(10, 36, 106);

    /// <summary>The frame, picture box or tab strip this control sits in.</summary>
    public VbControl? Parent { get; } = parent;

    /// <summary>The tab of a <see cref="VbTabStrip"/> parent this control is on (-1: not on a tab strip).</summary>
    public int TabPage { get; init; } = -1;

    /// <summary>VB6 control array index (0 when not in an array).</summary>
    public int Index { get; init; }

    public Rectangle Bounds { get; set; } = new(x, y, width, height);

    /// <summary>The screen rectangle, set before each update and draw.</summary>
    public Rectangle Screen { get; private set; }

    public bool Visible { get; set; } = true;

    public bool Enabled { get; set; } = true;

    public object? Tag { get; set; }

    public bool IsShown =>
        Visible && (Parent is null || (Parent.IsShown && (TabPage < 0 || Parent is not VbTabStrip tabs || tabs.Tab == TabPage)));

    public bool IsEnabled => Enabled && (Parent?.IsEnabled ?? true);

    /// <summary>VB6 <c>.Left</c>/<c>.Top</c>/<c>.Width</c>/<c>.Height</c> (pixels, relative to the form).</summary>
    public int Left
    {
        get => Bounds.X;
        set => Bounds = Bounds with { X = value };
    }

    public int Top
    {
        get => Bounds.Y;
        set => Bounds = Bounds with { Y = value };
    }

    public int Width
    {
        get => Bounds.Width;
        set => Bounds = Bounds with { Width = value };
    }

    public int Height
    {
        get => Bounds.Height;
        set => Bounds = Bounds with { Height = value };
    }

    internal void Place(Point origin) => Screen = new Rectangle(origin.X + Bounds.X, origin.Y + Bounds.Y, Bounds.Width, Bounds.Height);

    /// <summary>Takes this frame's input. <paramref name="form"/> owns keyboard focus and popups.</summary>
    public virtual void Update(VbForm form, InputState input, double elapsedMs)
    {
    }

    public abstract void Draw(Renderer r, InputState input);

    /// <summary>Drawn after every control (a combo box's open list).</summary>
    public virtual void DrawPopup(Renderer r, InputState input)
    {
    }

    /// <summary>Takes input before every other control while the popup is open; true when it used the click.</summary>
    public virtual bool UpdatePopup(VbForm form, InputState input) => false;

    protected static void Raised(Renderer r, Rectangle a, bool pressed = false)
    {
        r.Fill(a, Face);
        r.Fill(new Rectangle(a.X, a.Y, a.Width, 1), pressed ? DarkShadow : Light);
        r.Fill(new Rectangle(a.X, a.Y, 1, a.Height), pressed ? DarkShadow : Light);
        r.Fill(new Rectangle(a.X, a.Bottom - 1, a.Width, 1), pressed ? Light : DarkShadow);
        r.Fill(new Rectangle(a.Right - 1, a.Y, 1, a.Height), pressed ? Light : DarkShadow);
        if (!pressed && a.Width > 2 && a.Height > 2)
        {
            r.Fill(new Rectangle(a.X + 1, a.Bottom - 2, a.Width - 2, 1), Shadow);
            r.Fill(new Rectangle(a.Right - 2, a.Y + 1, 1, a.Height - 2), Shadow);
        }
    }

    protected static void Sunken(Renderer r, Rectangle a, Color fill)
    {
        r.Fill(a, fill);
        r.Fill(new Rectangle(a.X, a.Y, a.Width, 1), Shadow);
        r.Fill(new Rectangle(a.X, a.Y, 1, a.Height), Shadow);
        r.Fill(new Rectangle(a.X, a.Bottom - 1, a.Width, 1), Light);
        r.Fill(new Rectangle(a.Right - 1, a.Y, 1, a.Height), Light);
    }

    protected static int LineHeight(Renderer r) => r.Fonts.Default.LineHeight;

    protected static void Text_(Renderer r, string text, int x, int y, Color color) => r.RenderText(r.Fonts.Default, text, x, y, color);

    /// <summary>Text cut to fit <paramref name="width"/>.</summary>
    public static string Fit(Renderer r, string text, int width)
    {
        if (r.TextWidth(text) <= width)
        {
            return text;
        }

        var low = 0;
        var high = text.Length;
        while (low < high)
        {
            var mid = (low + high + 1) / 2;
            if (r.TextWidth(text[..mid]) <= width)
            {
                low = mid;
            }
            else
            {
                high = mid - 1;
            }
        }

        return text[..low];
    }

    protected bool Clicked(InputState input) => input.LeftClicked && !input.MouseHandled && IsEnabled && input.MouseIn(Screen);
}

/// <summary>VB6 <c>Label</c>.</summary>
public sealed class VbLabel(VbControl? parent, int x, int y, int width, int height) : VbControl(parent, x, y, width, height)
{
    public string Caption { get; set; } = string.Empty;

    /// <summary>VB6 <c>Alignment</c>: 0 left, 1 right, 2 centre.</summary>
    public int Alignment { get; set; }

    public bool WordWrap { get; set; }

    public Color? ForeColor { get; set; }

    public event Action? Click;

    public override void Update(VbForm form, InputState input, double elapsedMs)
    {
        if (Click is not null && Clicked(input))
        {
            input.MouseHandled = true;
            Click();
        }
    }

    public override void Draw(Renderer r, InputState input)
    {
        var color = IsEnabled ? ForeColor ?? Ink : GreyText;
        var lines = Caption.Replace("\r\n", "\n").Split('\n');
        if (WordWrap || (lines.Length == 1 && Screen.Height >= 2 * LineHeight(r) && r.TextWidth(Caption) > Screen.Width && Screen.Width > 0))
        {
            lines = lines.SelectMany(l => Ui.MessageBox.Wrap(r, l, Math.Max(10, Screen.Width))).ToArray();
        }

        var y = Screen.Y;
        foreach (var line in lines)
        {
            var w = r.TextWidth(line);
            var x = Alignment switch
            {
                1 => Screen.Right - w,
                2 => Screen.X + ((Screen.Width - w) / 2),
                _ => Screen.X,
            };
            Text_(r, line, x, y, color);
            y += LineHeight(r);
        }
    }
}

/// <summary>VB6 <c>Line</c> (decoration).</summary>
public sealed class VbLine(VbControl? parent, int x1, int y1, int x2, int y2) : VbControl(parent, x1, y1, x2 - x1, y2 - y1)
{
    public override void Draw(Renderer r, InputState input) =>
        r.Fill(new Rectangle(Math.Min(Screen.X, Screen.Right), Math.Min(Screen.Y, Screen.Bottom), Math.Max(1, Math.Abs(Screen.Width)), Math.Max(1, Math.Abs(Screen.Height))), DarkShadow);
}

/// <summary>VB6 <c>CommandButton</c>.</summary>
public sealed class VbButton(VbControl? parent, int x, int y, int width, int height) : VbControl(parent, x, y, width, height)
{
    private bool _pressed;

    public string Caption { get; set; } = string.Empty;

    public event Action? Click;

    /// <summary>VB6 <c>cmd_Click</c> from code (<c>Call cmd_Click</c>, <c>.Value = True</c>).</summary>
    public void PerformClick() => Click?.Invoke();

    public override void Update(VbForm form, InputState input, double elapsedMs)
    {
        if (Clicked(input))
        {
            input.MouseHandled = true;
            _pressed = true;
        }

        if (_pressed && !input.LeftDown)
        {
            _pressed = false;
            if (input.MouseIn(Screen) && IsEnabled)
            {
                Click?.Invoke();
            }
        }
    }

    public override void Draw(Renderer r, InputState input)
    {
        var down = _pressed && input.MouseIn(Screen);
        Raised(r, Screen, down);
        var caption = Caption.Replace("&&", "\u0001").Replace("&", string.Empty).Replace("\u0001", "&");
        var lines = Ui.MessageBox.Wrap(r, caption, Math.Max(10, Screen.Width - 6));
        var y = Screen.Y + ((Screen.Height - (lines.Count * LineHeight(r))) / 2) + (down ? 1 : 0);
        foreach (var line in lines)
        {
            Text_(r, line, Screen.X + ((Screen.Width - r.TextWidth(line)) / 2) + (down ? 1 : 0), y, IsEnabled ? Ink : GreyText);
            y += LineHeight(r);
        }
    }
}

/// <summary>VB6 <c>Frame</c>: a captioned outline that holds other controls.</summary>
public sealed class VbFrame(VbControl? parent, int x, int y, int width, int height) : VbControl(parent, x, y, width, height)
{
    public string Caption { get; set; } = string.Empty;

    /// <summary>A click on the frame stops here, so it doesn't reach a control the frame covers.</summary>
    public override void Update(VbForm form, InputState input, double elapsedMs)
    {
        if (!input.MouseHandled && input.MouseIn(Screen) && (input.LeftClicked || input.RightClicked || input.ScrollDelta != 0))
        {
            input.MouseHandled = true;
        }
    }

    public override void Draw(Renderer r, InputState input)
    {
        var top = Screen.Y + (LineHeight(r) / 2);
        var box = new Rectangle(Screen.X, top, Screen.Width, Screen.Bottom - top);
        r.Fill(Screen, Face); // VB6 frames are opaque: one drawn over another control hides it
        r.Outline(box, Shadow);
        r.Outline(new Rectangle(box.X + 1, box.Y + 1, box.Width - 2, box.Height - 2), Light);
        if (Caption.Length > 0)
        {
            var caption = Caption.Replace("&", string.Empty);
            r.Fill(new Rectangle(Screen.X + 6, Screen.Y, r.TextWidth(caption) + 4, LineHeight(r)), Face);
            Text_(r, caption, Screen.X + 8, Screen.Y, IsEnabled ? Ink : GreyText);
        }
    }
}

/// <summary>VB6 <c>PictureBox</c>: drawn by the form (<see cref="Paint"/>), with mouse events in pixels from its corner.</summary>
public sealed class VbPicture(VbControl? parent, int x, int y, int width, int height) : VbControl(parent, x, y, width, height)
{
    private bool _leftDown, _rightDown;

    public Color BackColor { get; set; } = Color.Black;

    /// <summary>Whether to fill <see cref="BackColor"/> and draw a sunken border first.</summary>
    public bool Border { get; set; } = true;

    /// <summary>Draws the picture's content in <see cref="VbControl.Screen"/>.</summary>
    public Action<Renderer, Rectangle>? Paint { get; set; }

    /// <summary>VB6 <c>_MouseDown(Button, Shift, X, Y)</c>; button 1 left, 2 right.</summary>
    public event Action<int, int, int>? MouseDown;

    /// <summary>VB6 <c>_MouseMove</c>: the buttons held (0, 1, 2) and the position.</summary>
    public event Action<int, int, int>? MouseMove;

    public event Action<int, int, int>? MouseUp;

    public event Action<bool>? Scroll;

    public override void Update(VbForm form, InputState input, double elapsedMs)
    {
        var x = input.Mouse.X - Screen.X;
        var y = input.Mouse.Y - Screen.Y;
        var inside = input.MouseIn(Screen) && !input.MouseHandled && IsEnabled;
        if (inside && input.LeftClicked)
        {
            _leftDown = true;
            input.MouseHandled = true;
            MouseDown?.Invoke(1, x, y);
        }
        else if (inside && input.RightClicked)
        {
            _rightDown = true;
            input.MouseHandled = true;
            MouseDown?.Invoke(2, x, y);
        }
        else if (inside && input.ScrollDelta != 0 && Scroll is not null)
        {
            input.MouseHandled = true;
            Scroll(input.ScrollDelta < 0);
        }

        if ((_leftDown || _rightDown || inside) && MouseMove is not null)
        {
            MouseMove((_leftDown ? 1 : 0) | (_rightDown ? 2 : 0), x, y);
        }

        if (_leftDown && !input.LeftDown)
        {
            _leftDown = false;
            MouseUp?.Invoke(1, x, y);
        }

        if (_rightDown && !input.RightDown)
        {
            _rightDown = false;
            MouseUp?.Invoke(2, x, y);
        }
    }

    public override void Draw(Renderer r, InputState input)
    {
        if (Border)
        {
            Sunken(r, Screen, BackColor);
        }

        Paint?.Invoke(r, Screen);
    }
}

/// <summary>VB6 <c>CheckBox</c>: <see cref="Value"/> 0 or 1, <see cref="Click"/> when it changes.</summary>
public sealed class VbCheckBox(VbControl? parent, int x, int y, int width, int height) : VbControl(parent, x, y, width, height)
{
    private int _value;

    public string Caption { get; set; } = string.Empty;

    public int Value
    {
        get => _value;
        set
        {
            var v = value != 0 ? 1 : 0;
            if (v != _value)
            {
                _value = v;
                Click?.Invoke();
            }
        }
    }

    public bool Checked => _value != 0;

    public event Action? Click;

    public override void Update(VbForm form, InputState input, double elapsedMs)
    {
        if (Clicked(input))
        {
            input.MouseHandled = true;
            Value = _value == 0 ? 1 : 0;
        }
    }

    public override void Draw(Renderer r, InputState input)
    {
        var size = Math.Min(13, Screen.Height);
        var box = new Rectangle(Screen.X, Screen.Y + ((Screen.Height - size) / 2), size, size);
        Sunken(r, box, IsEnabled ? Light : Face);
        if (_value != 0)
        {
            Text_(r, "x", box.X + 3, box.Y + ((size - LineHeight(r)) / 2), Ink);
        }

        Text_(r, Fit(r, Caption.Replace("&", string.Empty), Screen.Width - size - 4), box.Right + 4, Screen.Y + ((Screen.Height - LineHeight(r)) / 2), IsEnabled ? Ink : GreyText);
    }
}

/// <summary>VB6 <c>OptionButton</c>: choosing one clears the others with the same <see cref="Group"/> (VB6: the same container).</summary>
public sealed class VbOption(VbControl? parent, int x, int y, int width, int height) : VbControl(parent, x, y, width, height)
{
    private bool _value;

    public string Caption { get; set; } = string.Empty;

    /// <summary>The option buttons that clear each other.</summary>
    public List<VbOption> Group { get; set; } = [];

    public bool Value
    {
        get => _value;
        set
        {
            if (value == _value)
            {
                return;
            }

            _value = value;
            if (value)
            {
                foreach (var other in Group)
                {
                    if (other != this)
                    {
                        other._value = false;
                    }
                }

                Click?.Invoke();
            }
        }
    }

    public event Action? Click;

    public override void Update(VbForm form, InputState input, double elapsedMs)
    {
        if (Clicked(input))
        {
            input.MouseHandled = true;
            if (_value)
            {
                Click?.Invoke(); // VB6 raised Click on every click of an option button
            }
            else
            {
                Value = true;
            }
        }
    }

    public override void Draw(Renderer r, InputState input)
    {
        var size = Math.Min(12, Screen.Height);
        var box = new Rectangle(Screen.X, Screen.Y + ((Screen.Height - size) / 2), size, size);
        Sunken(r, box, IsEnabled ? Light : Face);
        if (_value)
        {
            r.Fill(new Rectangle(box.X + 4, box.Y + 4, size - 8, size - 8), Ink);
        }

        Text_(r, Fit(r, Caption.Replace("&", string.Empty), Screen.Width - size - 4), box.Right + 4, Screen.Y + ((Screen.Height - LineHeight(r)) / 2), IsEnabled ? Ink : GreyText);
    }
}

/// <summary>VB6 <c>HScrollBar</c>/<c>VScrollBar</c>: <see cref="Change"/> whenever <see cref="Value"/> changes.</summary>
public sealed class VbScrollBar(VbControl? parent, int x, int y, int width, int height, bool vertical) : VbControl(parent, x, y, width, height)
{
    private const double RepeatDelayMs = 400, RepeatMs = 50;
    private int _value;
    private int _held; // -1 / +1 arrow, -2 / +2 page, 3 thumb
    private double _repeat;
    private int _dragOffset;

    public bool Vertical { get; } = vertical;

    private int _min;
    private int _max = 32767;

    /// <summary>VB6 <c>.Min</c>/<c>.Max</c>: changing them moves the value into range without an event.</summary>
    public int Min
    {
        get => _min;
        set
        {
            _min = value;
            _value = Math.Clamp(_value, Math.Min(_min, _max), Math.Max(_min, _max));
        }
    }

    public int Max
    {
        get => _max;
        set
        {
            _max = value;
            _value = Math.Clamp(_value, Math.Min(_min, _max), Math.Max(_min, _max));
        }
    }

    public int SmallChange { get; set; } = 1;

    public int LargeChange { get; set; } = 1;

    /// <summary>VB6 <c>.Value</c>; out-of-range values are clamped (VB6 raised "Invalid property value").</summary>
    public int Value
    {
        get => _value;
        set
        {
            var v = Math.Clamp(value, Math.Min(Min, Max), Math.Max(Min, Max));
            if (v != _value)
            {
                _value = v;
                Change?.Invoke();
            }
        }
    }

    public event Action? Change;

    /// <summary>VB6 <c>_Scroll</c> (the thumb is being dragged); also raises <see cref="Change"/>.</summary>
    public event Action? Scroll;

    private int Length => Vertical ? Screen.Height : Screen.Width;

    private int Breadth => Vertical ? Screen.Width : Screen.Height;

    private int Arrow => Math.Min(Breadth, Length / 3);

    private int Range => Math.Abs(Max - Min);

    private int ThumbSize => Math.Max(8, Math.Min(Length - (2 * Arrow), Breadth));

    private int ThumbPos
    {
        get
        {
            var track = Length - (2 * Arrow) - ThumbSize;
            return Arrow + (Range == 0 ? 0 : (int)((long)track * Math.Abs(_value - Min) / Range));
        }
    }

    private int Along(Point p) => Vertical ? p.Y - Screen.Y : p.X - Screen.X;

    private void Step(int direction)
    {
        var sign = Max >= Min ? 1 : -1;
        var amount = Math.Abs(direction) == 1 ? SmallChange : LargeChange;
        Value = _value + (Math.Sign(direction) * amount * sign);
    }

    public override void Update(VbForm form, InputState input, double elapsedMs)
    {
        if (Clicked(input))
        {
            input.MouseHandled = true;
            var at = Along(input.Mouse);
            _held = at < Arrow ? -1 : at >= Length - Arrow ? 1 : at < ThumbPos ? -2 : at >= ThumbPos + ThumbSize ? 2 : 3;
            if (_held == 3)
            {
                _dragOffset = at - ThumbPos;
            }
            else
            {
                Step(_held);
                _repeat = -RepeatDelayMs;
            }
        }
        else if (input.ScrollDelta != 0 && !input.MouseHandled && IsEnabled && input.MouseIn(Screen))
        {
            input.MouseHandled = true;
            Step(input.ScrollDelta < 0 ? 1 : -1);
        }

        if (_held == 0)
        {
            return;
        }

        if (!input.LeftDown)
        {
            _held = 0;
            return;
        }

        if (_held == 3)
        {
            var track = Length - (2 * Arrow) - ThumbSize;
            if (track > 0)
            {
                var pos = Math.Clamp(Along(input.Mouse) - _dragOffset - Arrow, 0, track);
                var v = Min + ((int)Math.Round((double)pos * Range / track) * (Max >= Min ? 1 : -1));
                if (v != _value)
                {
                    Value = v;
                    Scroll?.Invoke();
                }
            }

            return;
        }

        _repeat += elapsedMs;
        while (_repeat >= RepeatMs)
        {
            _repeat -= RepeatMs;
            var at = Along(input.Mouse);
            if (Math.Abs(_held) == 2 && (_held < 0 ? at >= ThumbPos : at < ThumbPos + ThumbSize))
            {
                break; // the page steps stop under the mouse, like Windows
            }

            Step(_held);
        }
    }

    public override void Draw(Renderer r, InputState input)
    {
        var s = Screen;
        r.Fill(s, new Color(236, 233, 226));
        var a = Arrow;
        var first = Vertical ? new Rectangle(s.X, s.Y, s.Width, a) : new Rectangle(s.X, s.Y, a, s.Height);
        var last = Vertical ? new Rectangle(s.X, s.Bottom - a, s.Width, a) : new Rectangle(s.Right - a, s.Y, a, s.Height);
        Raised(r, first, _held == -1);
        Raised(r, last, _held == 1);
        var color = IsEnabled ? Ink : GreyText;
        Text_(r, Vertical ? "^" : "<", first.X + ((first.Width - r.TextWidth(Vertical ? "^" : "<")) / 2), first.Y + ((first.Height - LineHeight(r)) / 2), color);
        Text_(r, Vertical ? "v" : ">", last.X + ((last.Width - r.TextWidth(Vertical ? "v" : ">")) / 2), last.Y + ((last.Height - LineHeight(r)) / 2), color);
        if (IsEnabled && Length > (2 * a) + 8)
        {
            var thumb = Vertical ? new Rectangle(s.X, s.Y + ThumbPos, s.Width, ThumbSize) : new Rectangle(s.X + ThumbPos, s.Y, ThumbSize, s.Height);
            Raised(r, thumb);
        }
    }
}

/// <summary>VB6 <c>TextBox</c>: <see cref="Change"/> whenever <see cref="Text"/> changes, by typing or from code.</summary>
public sealed class VbTextBox(VbControl? parent, int x, int y, int width, int height) : VbControl(parent, x, y, width, height)
{
    private string _text = string.Empty;
    private double _blink;
    private int _scrollLine;

    public string Text
    {
        get => _text;
        set
        {
            value ??= string.Empty;
            if (MaxLength > 0 && value.Length > MaxLength && !Multiline)
            {
                value = value[..MaxLength];
            }

            if (value != _text)
            {
                _text = value;
                Change?.Invoke();
            }
        }
    }

    /// <summary>VB6 <c>MaxLength</c> (0: no limit).</summary>
    public int MaxLength { get; set; }

    public bool Multiline { get; set; }

    public bool Locked { get; set; }

    /// <summary>VB6 <c>Alignment</c>: 0 left, 1 right, 2 centre (single line only).</summary>
    public int Alignment { get; set; }

    public event Action? Change;

    /// <summary>VB6 <c>_KeyPress</c> for Enter.</summary>
    public event Action? EnterPressed;

    /// <summary>VB6 <c>_LostFocus</c>/<c>_Validate</c>.</summary>
    public event Action? LostFocus;

    public bool Focused { get; private set; }

    internal void SetFocus(bool focused)
    {
        if (Focused && !focused)
        {
            Focused = false;
            LostFocus?.Invoke();
            return;
        }

        Focused = focused;
    }

    public override void Update(VbForm form, InputState input, double elapsedMs)
    {
        if (Clicked(input))
        {
            input.MouseHandled = true;
            form.Focus(this);
        }

        if (Multiline && input.ScrollDelta != 0 && !input.MouseHandled && input.MouseIn(Screen))
        {
            input.MouseHandled = true;
            _scrollLine = Math.Max(0, _scrollLine + (input.ScrollDelta < 0 ? 3 : -3));
        }

        if (!Focused || !IsShown || !IsEnabled)
        {
            return;
        }

        _blink += elapsedMs;
        input.KeyboardCaptured = true;
        while (input.TypedTaken < input.TypedText.Count)
        {
            var c = input.TypedText[input.TypedTaken++];
            if (Locked)
            {
                continue;
            }

            switch (c)
            {
                case '\b':
                    if (_text.Length > 0)
                    {
                        Text = _text.EndsWith("\r\n", StringComparison.Ordinal) ? _text[..^2] : _text[..^1];
                    }

                    break;
                case '\r':
                case '\n':
                    if (Multiline)
                    {
                        Type("\r\n");
                    }
                    else
                    {
                        EnterPressed?.Invoke();
                    }

                    break;
                case '\t':
                    input.TabTaken = true;
                    form.FocusNext(this);
                    return;
                default:
                    if (!char.IsControl(c))
                    {
                        Type(c.ToString());
                    }

                    break;
            }
        }

        if (!input.TabTaken && input.Pressed(Keys.Tab) && !input.TypedText.Contains('\t'))
        {
            input.TabTaken = true;
            form.FocusNext(this);
        }
    }

    private void Type(string s)
    {
        if (MaxLength > 0 && _text.Length + s.Length > MaxLength)
        {
            return;
        }

        Text = _text + s;
    }

    public override void Draw(Renderer r, InputState input)
    {
        Sunken(r, Screen, IsEnabled && !Locked ? Light : Face);
        var color = IsEnabled ? Ink : GreyText;
        var caret = Focused && (_blink % 1000) < 500 ? "|" : string.Empty;
        var lh = LineHeight(r);
        if (!Multiline)
        {
            var shown = _text + caret;
            var w = r.TextWidth(shown);
            var room = Screen.Width - 6;
            var x = w > room ? Screen.Right - 3 - w : Alignment switch
            {
                1 => Screen.Right - 3 - w,
                2 => Screen.X + ((Screen.Width - w) / 2),
                _ => Screen.X + 3,
            };
            if (w > room)
            {
                shown = Focused ? FitEnd(r, shown, room) : Fit(r, _text, room);
                x = Focused ? Screen.Right - 3 - r.TextWidth(shown) : Screen.X + 3;
            }

            Text_(r, shown, x, Screen.Y + Math.Max(0, (Screen.Height - lh) / 2), color);
            return;
        }

        var lines = WrapAll(r, _text, Screen.Width - 8);
        var rows = Math.Max(1, (Screen.Height - 4) / lh);
        if (Focused)
        {
            _scrollLine = Math.Max(0, lines.Count - rows);
        }

        _scrollLine = Math.Clamp(_scrollLine, 0, Math.Max(0, lines.Count - rows));
        for (var i = 0; i < rows && _scrollLine + i < lines.Count; i++)
        {
            var line = lines[_scrollLine + i];
            if (_scrollLine + i == lines.Count - 1)
            {
                line += caret;
            }

            Text_(r, line, Screen.X + 3, Screen.Y + 2 + (i * lh), color);
        }
    }


    private static string FitEnd(Renderer r, string text, int width)
    {
        while (text.Length > 0 && r.TextWidth(text) > width)
        {
            text = text[1..];
        }

        return text;
    }

    private static List<string> WrapAll(Renderer r, string text, int width)
    {
        var result = new List<string>();
        foreach (var paragraph in text.Replace("\r\n", "\n").Split('\n'))
        {
            if (paragraph.Length == 0)
            {
                result.Add(string.Empty);
                continue;
            }

            var current = string.Empty;
            foreach (var word in paragraph.Split(' '))
            {
                var candidate = current.Length == 0 ? word : current + " " + word;
                if (r.TextWidth(candidate) <= width || current.Length == 0)
                {
                    current = candidate;
                    while (r.TextWidth(current) > width && current.Length > 1)
                    {
                        var fit = Fit(r, current, width);
                        if (fit.Length == 0)
                        {
                            break;
                        }

                        result.Add(fit);
                        current = current[fit.Length..];
                    }
                }
                else
                {
                    result.Add(current);
                    current = word;
                }
            }

            result.Add(current);
        }

        return result;
    }
}

/// <summary>VB6 <c>ListBox</c>: <see cref="Click"/> whenever <see cref="ListIndex"/> changes, <see cref="DblClick"/>.</summary>
public sealed class VbListBox(VbControl? parent, int x, int y, int width, int height) : VbControl(parent, x, y, width, height)
{
    private int _listIndex = -1;
    private long _lastClick = -10_000;
    private int _lastClickIndex = -1;
    private int _rowHeight = 13;
    private readonly HashSet<int> _selected = [];
    private int _anchor = -1;

    public List<string> Items { get; } = [];

    /// <summary>VB6 <c>MultiSelect = 2</c> (Extended): Ctrl+click adds or removes a row, Shift+click selects a range.</summary>
    public bool MultiSelect { get; init; }

    /// <summary>VB6 <c>.Selected(i)</c>.</summary>
    public bool Selected(int index) => MultiSelect ? _selected.Contains(index) : index == _listIndex && index >= 0;

    /// <summary>VB6 <c>ItemData</c>, parallel to <see cref="Items"/>.</summary>
    public List<int> ItemData { get; } = [];

    public int TopIndex { get; set; }

    public int ListCount => Items.Count;

    /// <summary>VB6 <c>.Text</c>.</summary>
    public string Text => _listIndex >= 0 && _listIndex < Items.Count ? Items[_listIndex] : string.Empty;

    public int ListIndex
    {
        get => _listIndex;
        set
        {
            var v = value >= 0 && value < Items.Count ? value : -1;
            if (MultiSelect)
            {
                _selected.Clear();
                if (v >= 0)
                {
                    _selected.Add(v);
                }

                _anchor = v;
            }

            if (v == _listIndex)
            {
                return;
            }

            _listIndex = v;
            ScrollIntoView();
            Click?.Invoke();
        }
    }

    public event Action? Click;

    public event Action? DblClick;

    public void AddItem(string item)
    {
        Items.Add(item);
        ItemData.Add(0);
    }

    /// <summary>VB6 <c>.AddItem item, index</c>.</summary>
    public void AddItem(string item, int index)
    {
        Items.Insert(index, item);
        ItemData.Insert(index, 0);
        if (_listIndex >= index)
        {
            _listIndex++;
        }
    }

    public void RemoveItem(int index)
    {
        if (index < 0 || index >= Items.Count)
        {
            return;
        }

        Items.RemoveAt(index);
        ItemData.RemoveAt(index);
        _selected.Clear();
        if (_listIndex == index)
        {
            _listIndex = -1;
        }
        else if (_listIndex > index)
        {
            _listIndex--;
        }
    }

    /// <summary>VB6 <c>.List(i) = text</c> (no event).</summary>
    public void SetItem(int index, string text)
    {
        if (index >= 0 && index < Items.Count)
        {
            Items[index] = text;
        }
    }

    public void Clear()
    {
        Items.Clear();
        ItemData.Clear();
        _listIndex = -1;
        _selected.Clear();
        _anchor = -1;
        TopIndex = 0;
    }

    private int Rows => Math.Max(1, (Bounds.Height - 4) / _rowHeight);

    private void ScrollIntoView()
    {
        if (_listIndex >= 0 && (_listIndex < TopIndex || _listIndex >= TopIndex + Rows))
        {
            TopIndex = Math.Clamp(_listIndex - (Rows / 2), 0, Math.Max(0, Items.Count - Rows));
        }
    }

    public override void Update(VbForm form, InputState input, double elapsedMs)
    {
        if (!IsEnabled || input.MouseHandled || !input.MouseIn(Screen))
        {
            return;
        }

        if (input.ScrollDelta != 0)
        {
            TopIndex = Math.Clamp(TopIndex + (input.ScrollDelta < 0 ? 3 : -3), 0, Math.Max(0, Items.Count - Rows));
            input.MouseHandled = true;
        }

        if (!input.LeftClicked)
        {
            return;
        }

        input.MouseHandled = true;
        if (Items.Count > Rows && input.Mouse.X >= Screen.Right - 12)
        {
            // The scroll bar: the top half pages up, the bottom half down.
            var up = input.Mouse.Y < Screen.Y + (Screen.Height / 2);
            TopIndex = Math.Clamp(TopIndex + (up ? -Rows : Rows), 0, Items.Count - Rows);
            return;
        }

        var index = TopIndex + ((input.Mouse.Y - Screen.Y - 2) / _rowHeight);
        if (index < 0 || index >= Items.Count)
        {
            return;
        }

        var now = Environment.TickCount64;
        var doubleClick = index == _lastClickIndex && now - _lastClick <= 500;
        _lastClick = doubleClick ? -10_000 : now;
        _lastClickIndex = index;
        if (MultiSelect)
        {
            if (input.Control)
            {
                if (!_selected.Remove(index))
                {
                    _selected.Add(index);
                }

                _anchor = index;
            }
            else if (input.Shift && _anchor >= 0)
            {
                _selected.Clear();
                for (var i = Math.Min(_anchor, index); i <= Math.Max(_anchor, index); i++)
                {
                    _selected.Add(i);
                }
            }
            else
            {
                _selected.Clear();
                _selected.Add(index);
                _anchor = index;
            }

            _listIndex = index;
            Click?.Invoke();
        }
        else if (index != _listIndex)
        {
            ListIndex = index;
        }
        else
        {
            Click?.Invoke(); // VB6 raised Click on a click of the selected row too
        }

        if (doubleClick)
        {
            DblClick?.Invoke();
        }
    }

    public override void Draw(Renderer r, InputState input)
    {
        _rowHeight = LineHeight(r) + 1;
        Sunken(r, Screen, IsEnabled ? Light : Face);
        var scroll = Items.Count > Rows;
        var width = Screen.Width - (scroll ? 16 : 4);
        for (var row = 0; row < Rows && TopIndex + row < Items.Count; row++)
        {
            var index = TopIndex + row;
            var y = Screen.Y + 2 + (row * _rowHeight);
            var selected = Selected(index);
            if (selected)
            {
                r.Fill(new Rectangle(Screen.X + 2, y, width, _rowHeight), Selection);
            }

            Text_(r, Fit(r, Items[index], width - 2), Screen.X + 3, y, selected ? Light : Ink);
        }

        if (scroll)
        {
            var bar = new Rectangle(Screen.Right - 13, Screen.Y + 1, 12, Screen.Height - 2);
            r.Fill(bar, new Color(236, 233, 226));
            var track = bar.Height;
            var thumb = Math.Max(10, track * Rows / Items.Count);
            var top = bar.Y + ((track - thumb) * TopIndex / Math.Max(1, Items.Count - Rows));
            Raised(r, new Rectangle(bar.X, top, bar.Width, thumb));
        }
    }
}

/// <summary>VB6 <c>ComboBox</c> (Style 2, dropdown list): <see cref="Click"/> whenever <see cref="ListIndex"/> changes.</summary>
public sealed class VbComboBox(VbControl? parent, int x, int y, int width, int height) : VbControl(parent, x, y, width, height)
{
    private const int MaxRows = 16;
    private int _listIndex = -1;
    private bool _open;
    private int _top;
    private int _rowHeight = 13;

    public List<string> Items { get; } = [];

    public List<int> ItemData { get; } = [];

    public int ListCount => Items.Count;

    public string Text => _listIndex >= 0 && _listIndex < Items.Count ? Items[_listIndex] : string.Empty;

    public int ListIndex
    {
        get => _listIndex;
        set
        {
            var v = value >= 0 && value < Items.Count ? value : -1;
            if (v != _listIndex)
            {
                _listIndex = v;
                Click?.Invoke();
            }
        }
    }

    public event Action? Click;

    public void AddItem(string item)
    {
        Items.Add(item);
        ItemData.Add(0);
    }

    public void Clear()
    {
        Items.Clear();
        ItemData.Clear();
        _listIndex = -1;
        _open = false;
    }

    private Rectangle ListArea(int screenHeight)
    {
        var rows = Math.Min(MaxRows, Math.Max(1, Items.Count));
        var height = (rows * _rowHeight) + 4;
        var y = Screen.Bottom + height <= screenHeight ? Screen.Bottom : Screen.Y - height;
        return new Rectangle(Screen.X, y, Math.Max(Screen.Width, 120), height);
    }

    public override void Update(VbForm form, InputState input, double elapsedMs)
    {
        if (Clicked(input))
        {
            input.MouseHandled = true;
            _open = !_open && Items.Count > 0;
            _top = Math.Clamp(_listIndex - (MaxRows / 2), 0, Math.Max(0, Items.Count - MaxRows));
            form.SetPopup(_open ? this : null);
        }
        else if (input.ScrollDelta != 0 && !input.MouseHandled && IsEnabled && input.MouseIn(Screen) && Items.Count > 0)
        {
            input.MouseHandled = true;
            ListIndex = Math.Clamp(_listIndex + (input.ScrollDelta < 0 ? 1 : -1), 0, Items.Count - 1);
        }
    }

    public override bool UpdatePopup(VbForm form, InputState input)
    {
        var area = ListArea(form.ScreenHeight);
        if (input.MouseIn(area))
        {
            if (input.ScrollDelta != 0)
            {
                _top = Math.Clamp(_top + (input.ScrollDelta < 0 ? 3 : -3), 0, Math.Max(0, Items.Count - MaxRows));
                input.MouseHandled = true;
            }

            if (input.LeftClicked)
            {
                var index = _top + ((input.Mouse.Y - area.Y - 2) / _rowHeight);
                _open = false;
                form.SetPopup(null);
                input.MouseHandled = true;
                if (index >= 0 && index < Items.Count)
                {
                    ListIndex = index;
                }
            }

            return true;
        }

        if (input.LeftClicked || input.RightClicked)
        {
            _open = false;
            form.SetPopup(null);
            input.MouseHandled = input.MouseIn(Screen); // a click on the box itself only closes the list
            return input.MouseHandled;
        }

        return false;
    }

    internal void ClosePopup() => _open = false;

    public override void Draw(Renderer r, InputState input)
    {
        _rowHeight = LineHeight(r) + 1;
        Sunken(r, Screen, IsEnabled ? Light : Face);
        var button = new Rectangle(Screen.Right - Screen.Height + 1, Screen.Y + 1, Screen.Height - 2, Screen.Height - 2);
        Raised(r, button);
        Text_(r, "v", button.X + ((button.Width - r.TextWidth("v")) / 2), button.Y + ((button.Height - LineHeight(r)) / 2), IsEnabled ? Ink : GreyText);
        Text_(r, Fit(r, Text, Screen.Width - button.Width - 6), Screen.X + 3, Screen.Y + ((Screen.Height - LineHeight(r)) / 2), IsEnabled ? Ink : GreyText);
    }

    public override void DrawPopup(Renderer r, InputState input)
    {
        if (!_open)
        {
            return;
        }

        var area = ListArea(r.ScreenHeight);
        r.Fill(area, Light);
        r.Outline(area, Ink);
        var hover = input.MouseIn(area) ? _top + ((input.Mouse.Y - area.Y - 2) / _rowHeight) : _listIndex;
        for (var row = 0; row < MaxRows && _top + row < Items.Count; row++)
        {
            var index = _top + row;
            var y = area.Y + 2 + (row * _rowHeight);
            if (index == hover)
            {
                r.Fill(new Rectangle(area.X + 1, y, area.Width - 2, _rowHeight), Selection);
            }

            Text_(r, Fit(r, Items[index], area.Width - 6), area.X + 3, y, index == hover ? Light : Ink);
        }
    }
}

/// <summary>VB6 <c>SSTab</c>: tabs along the top; controls with a <see cref="VbControl.TabPage"/> show on their tab only.</summary>
public sealed class VbTabStrip(VbControl? parent, int x, int y, int width, int height) : VbControl(parent, x, y, width, height)
{
    private int _tab;

    public List<string> Captions { get; } = [];

    public int TabHeight { get; set; } = 20;

    public int Tab
    {
        get => _tab;
        set
        {
            if (value != _tab && value >= 0 && value < Captions.Count)
            {
                _tab = value;
                Click?.Invoke();
            }
        }
    }

    public event Action? Click;

    private Rectangle TabRect(int i)
    {
        var width = Captions.Count == 0 ? Screen.Width : Screen.Width / Captions.Count;
        return new Rectangle(Screen.X + (i * width), Screen.Y, width, TabHeight);
    }

    public override void Update(VbForm form, InputState input, double elapsedMs)
    {
        if (!input.LeftClicked || input.MouseHandled || !IsEnabled)
        {
            return;
        }

        for (var i = 0; i < Captions.Count; i++)
        {
            if (input.MouseIn(TabRect(i)))
            {
                input.MouseHandled = true;
                Tab = i;
                return;
            }
        }
    }

    public override void Draw(Renderer r, InputState input)
    {
        var body = new Rectangle(Screen.X, Screen.Y + TabHeight - 1, Screen.Width, Screen.Height - TabHeight + 1);
        Raised(r, body);
        for (var i = 0; i < Captions.Count; i++)
        {
            var t = TabRect(i);
            if (i == _tab)
            {
                t = new Rectangle(t.X, t.Y - 2, t.Width, t.Height + 3);
            }

            Raised(r, t);
            if (i == _tab)
            {
                r.Fill(new Rectangle(t.X + 1, t.Bottom - 3, t.Width - 2, 3), Face);
            }

            var caption = Fit(r, Captions[i].Replace("&", string.Empty), t.Width - 6);
            Text_(r, caption, t.X + ((t.Width - r.TextWidth(caption)) / 2), t.Y + ((t.Height - LineHeight(r)) / 2), Ink);
        }
    }
}
