using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Orake.Client.Graphics;
using Orake.Client.Input;

namespace Orake.Client.Ui.Windows;

/// <summary>
/// A VB6 form (<c>frmAdminPanel</c>, <c>frmDM</c> ...) shown as an in-game window: a 9-slice box with a title bar and
/// form controls placed relative to the client area below the title (VB6 <c>ScaleMode = 3</c> pixel coordinates).
/// <para>
/// Forms take their input in <see cref="Update"/>, which the HUD runs before its window-number mouse loop, so a form
/// on top of a HUD window gets the click; a click, right click or wheel turn anywhere on the form is used up. They are
/// drawn after the HUD (<see cref="Hud.FormDrawOrder"/>). <see cref="Notice"/>, <see cref="Confirm"/> and
/// <see cref="Ask"/> stand in for VB6 <c>MsgBox</c> and <c>InputBox</c>: a modal box inside the form.
/// </para>
/// </summary>
public abstract class FormWindow(Hud hud, GuiWindowId id, string title) : HudWindow(hud, id)
{
    /// <summary>The title bar's height; control coordinates start below it.</summary>
    public const int TitleHeight = 20;

    private readonly List<FormControl> _controls = new();
    private readonly Queue<FormPrompt> _prompts = new();

    public string Title { get; set; } = title;

    /// <summary>A message box is open in the form.</summary>
    public bool Prompting => _prompts.Count > 0;

    /// <summary>The form's client area origin on the screen.</summary>
    protected Point Origin => new(Area.X, Area.Y + TitleHeight);

    public override void Update(double elapsedMs)
    {
        if (!Visible)
        {
            return;
        }

        var input = Input;
        foreach (var control in _controls)
        {
            control.Place(Origin);
        }

        if (_prompts.TryPeek(out var prompt))
        {
            prompt.Update(this, input, elapsedMs);
            input.MouseHandled = true;
            input.KeyboardCaptured = true;
            return;
        }

        foreach (var control in _controls)
        {
            if (control.IsShown)
            {
                control.Update(input, elapsedMs);
            }
        }

        if ((input.LeftClicked || input.RightClicked || input.ScrollDelta != 0) && Area.Contains(Mouse.X, Mouse.Y))
        {
            input.MouseHandled = true;
        }
    }

    public override void Draw()
    {
        var a = Area;
        R.RenderTextureRectangle(a.X, a.Y, a.Width, a.Height);
        R.Fill(new Rectangle(a.X + 4, a.Y + 3, a.Width - 8, TitleHeight - 4), new Color(40, 50, 90, 230));
        R.RenderText(Title, a.X + 8, a.Y + 4, VbColors.White);
        foreach (var control in _controls)
        {
            if (control.IsShown)
            {
                control.Place(Origin);
                control.Draw(R, Input);
            }
        }

        if (_prompts.TryPeek(out var prompt))
        {
            prompt.Draw(this, R, Input);
        }
    }

    /// <summary>Closing the form drops open message boxes and text focus.</summary>
    public override void Closed()
    {
        _prompts.Clear();
        foreach (var control in _controls.OfType<FormTextBox>())
        {
            control.Box.Focused = false;
        }
    }

    /// <summary>VB6 <c>MsgBox text</c>.</summary>
    public void Notice(string text) => _prompts.Enqueue(new FormPrompt(text, FormPromptKind.Notice, null, null));

    /// <summary>VB6 <c>If MsgBox(text, vbYesNo) = vbYes Then ...</c>.</summary>
    public void Confirm(string text, Action yes) => _prompts.Enqueue(new FormPrompt(text, FormPromptKind.YesNo, null, _ => yes()));

    /// <summary>VB6 <c>InputBox(text, , default)</c>; <paramref name="ok"/> gets the answer (VB6 gave "" for Cancel, which is passed too).</summary>
    public void Ask(string text, string defaultAnswer, Action<string> ok) =>
        _prompts.Enqueue(new FormPrompt(text, FormPromptKind.Input, defaultAnswer, ok));

    internal void EndPrompt() => _prompts.Dequeue();

    protected T Add<T>(T control) where T : FormControl
    {
        _controls.Add(control);
        return control;
    }

    protected FormButton Button(string text, int x, int y, int width, int height, Action click) =>
        Add(new FormButton(text, new Rectangle(x, y, width, height), click));

    protected FormLabel Label(string text, int x, int y) => Add(new FormLabel(text, new Rectangle(x, y, 0, 0)));

    protected FormTextBox TextBox(int x, int y, int width, int height, int maxLength = 64) =>
        Add(new FormTextBox(new Rectangle(x, y, width, height), maxLength));

    protected FormListBox ListBox(int x, int y, int width, int height) => Add(new FormListBox(new Rectangle(x, y, width, height)));

    protected void Close() => Hud.SetVisible(Id, false);
}

/// <summary>A control on a <see cref="FormWindow"/>; <see cref="Bounds"/> is relative to the form's client area.</summary>
public abstract class FormControl(Rectangle bounds)
{
    public Rectangle Bounds { get; set; } = bounds;

    /// <summary>VB6 <c>.Visible</c> (also checked through <see cref="ShownWhen"/>, for controls on a tab or frame).</summary>
    public bool Visible { get; set; } = true;

    public Func<bool>? ShownWhen { get; set; }

    public bool IsShown => Visible && (ShownWhen?.Invoke() ?? true);

    /// <summary>The screen rectangle, set by <see cref="Place"/>.</summary>
    public Rectangle Screen { get; private set; }

    public virtual void Place(Point origin) => Screen = new Rectangle(origin.X + Bounds.X, origin.Y + Bounds.Y, Bounds.Width, Bounds.Height);

    public virtual void Update(InputState input, double elapsedMs)
    {
    }

    public abstract void Draw(Renderer r, InputState input);
}

/// <summary>VB6 <c>CommandButton</c> (a <see cref="TextButton"/>).</summary>
public sealed class FormButton : FormControl
{
    private readonly TextButton _button = new();

    public FormButton(string text, Rectangle bounds, Action click) : base(bounds)
    {
        _button.Text = text;
        _button.Clicked += click;
    }

    public string Text
    {
        get => _button.Text;
        set => _button.Text = value;
    }

    public bool Enabled
    {
        get => _button.Enabled;
        set => _button.Enabled = value;
    }

    public override void Place(Point origin)
    {
        base.Place(origin);
        _button.Bounds = Screen;
    }

    public override void Update(InputState input, double elapsedMs) => _button.Update(input);

    public override void Draw(Renderer r, InputState input) => _button.Draw(r, input);
}

/// <summary>VB6 <c>Label</c> (and a <c>Frame</c>'s caption when <see cref="FrameSize"/> is set).</summary>
public sealed class FormLabel(string text, Rectangle bounds) : FormControl(bounds)
{
    public string Text { get; set; } = text;

    public int Colour { get; set; } = VbColors.White;

    /// <summary>Draws a frame outline of this size from the label's position, the caption on its top edge.</summary>
    public Point? FrameSize { get; set; }

    public override void Draw(Renderer r, InputState input)
    {
        if (FrameSize is { } size)
        {
            r.Outline(new Rectangle(Screen.X, Screen.Y + 6, size.X, size.Y - 6), new Color(150, 140, 120));
            r.Fill(new Rectangle(Screen.X + 6, Screen.Y, r.TextWidth(Text) + 6, 14), new Color(30, 30, 30, 220));
            r.RenderText(Text, Screen.X + 9, Screen.Y - 1, Colour);
            return;
        }

        r.RenderText(Text, Screen.X, Screen.Y, Colour);
    }
}

/// <summary>VB6 <c>TextBox</c> (a <see cref="Ui.TextBox"/>) with its <c>_Change</c> event.</summary>
public sealed class FormTextBox(Rectangle bounds, int maxLength) : FormControl(bounds)
{
    public Ui.TextBox Box { get; } = new() { MaxLength = maxLength };

    public string Text
    {
        get => Box.Text;
        set => Box.Text = value;
    }

    /// <summary>VB6 <c>txt_Change</c>: the text was edited.</summary>
    public event Action? Changed;

    public override void Place(Point origin)
    {
        base.Place(origin);
        Box.Bounds = Screen;
    }

    public override void Update(InputState input, double elapsedMs)
    {
        var before = Box.Text;
        Box.Update(input, elapsedMs);
        if (Box.Text != before)
        {
            Changed?.Invoke();
        }
    }

    public override void Draw(Renderer r, InputState input) => Box.Draw(r);
}

/// <summary>VB6 <c>ListBox</c>: click selects (<see cref="Clicked"/>), double click (<see cref="DoubleClicked"/>), the wheel scrolls.</summary>
public sealed class FormListBox(Rectangle bounds) : FormControl(bounds)
{
    private long _lastClick = -Hud.DoubleClickMs;
    private int _lastClickIndex = -1;

    public List<string> Items { get; } = new();

    /// <summary>VB6 <c>ListIndex</c>: -1 for none.</summary>
    public int SelectedIndex { get; private set; } = -1;

    /// <summary>The first row shown (VB6 <c>TopIndex</c>).</summary>
    public int TopIndex { get; set; }

    /// <summary>VB6 <c>.Text</c>: the selected line, or "".</summary>
    public string Text => SelectedIndex >= 0 && SelectedIndex < Items.Count ? Items[SelectedIndex] : string.Empty;

    public event Action? Clicked;

    public event Action? DoubleClicked;

    private static int RowHeight => 14;

    private int Rows => Math.Max(1, (Bounds.Height - 4) / RowHeight);

    /// <summary>VB6 <c>.ListIndex = n</c>: selects a row (scrolled into view) and raises <see cref="Clicked"/>, as VB6 raised <c>_Click</c>.</summary>
    public void Select(int index)
    {
        SelectedIndex = index >= 0 && index < Items.Count ? index : -1;
        if (SelectedIndex >= 0 && (SelectedIndex < TopIndex || SelectedIndex >= TopIndex + Rows))
        {
            TopIndex = Math.Clamp(SelectedIndex, 0, Math.Max(0, Items.Count - Rows));
        }

        Clicked?.Invoke();
    }

    /// <summary>VB6 <c>.Clear</c>.</summary>
    public void Clear()
    {
        Items.Clear();
        SelectedIndex = -1;
        TopIndex = 0;
    }

    public override void Update(InputState input, double elapsedMs)
    {
        if (input.MouseHandled || !input.MouseIn(Screen))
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
        var index = TopIndex + ((input.Mouse.Y - Screen.Y - 2) / RowHeight);
        if (index < 0 || index >= Items.Count)
        {
            return;
        }

        var now = Environment.TickCount64;
        var doubleClick = index == _lastClickIndex && now - _lastClick <= Hud.DoubleClickMs;
        _lastClick = doubleClick ? -Hud.DoubleClickMs : now;
        _lastClickIndex = index;
        Select(index);
        if (doubleClick)
        {
            DoubleClicked?.Invoke();
        }
    }

    public override void Draw(Renderer r, InputState input)
    {
        r.Fill(Screen, new Color(255, 255, 255, 235));
        r.Outline(Screen, new Color(90, 90, 90));
        for (var row = 0; row < Rows && TopIndex + row < Items.Count; row++)
        {
            var index = TopIndex + row;
            var y = Screen.Y + 2 + (row * RowHeight);
            if (index == SelectedIndex)
            {
                r.Fill(new Rectangle(Screen.X + 1, y, Screen.Width - 2, RowHeight), new Color(0, 0, 128));
            }

            r.RenderText(Fit(r, Items[index], Screen.Width - 6), Screen.X + 3, y, index == SelectedIndex ? VbColors.White : VbColors.Black);
        }

        if (Items.Count > Rows)
        {
            // A scroll position marker in place of VB6's scroll bar.
            var track = Screen.Height - 4;
            var thumb = Math.Max(8, track * Rows / Items.Count);
            var top = Screen.Y + 2 + ((track - thumb) * TopIndex / Math.Max(1, Items.Count - Rows));
            r.Fill(new Rectangle(Screen.Right - 5, top, 3, thumb), new Color(120, 120, 120));
        }
    }

    private static string Fit(Renderer r, string text, int width)
    {
        while (text.Length > 0 && r.TextWidth(text) > width)
        {
            text = text[..^1];
        }

        return text;
    }
}

/// <summary>
/// A list of choices stepped with the mouse: VB6 <c>OptionButton</c> groups, <c>ComboBox</c> (Style 2) and
/// <c>HScrollBar</c> become "&lt; choice &gt;" (left half steps back, right half forward).
/// </summary>
public sealed class FormChoice(Rectangle bounds) : FormControl(bounds)
{
    public List<string> Items { get; } = new();

    /// <summary>VB6 <c>ListIndex</c>/<c>Value</c>.</summary>
    public int Index { get; private set; }

    /// <summary>VB6 <c>_Click</c>/<c>_Change</c>: the user stepped the choice.</summary>
    public event Action? Changed;

    /// <summary>Sets the choice without raising <see cref="Changed"/> (VB6 code setting <c>.ListIndex</c> before the form handles events).</summary>
    public void Set(int index) => Index = Items.Count == 0 ? 0 : Math.Clamp(index, 0, Items.Count - 1);

    public override void Update(InputState input, double elapsedMs)
    {
        if (!input.LeftClicked || input.MouseHandled || !input.MouseIn(Screen) || Items.Count == 0)
        {
            return;
        }

        input.MouseHandled = true;
        var forward = input.Mouse.X >= Screen.X + (Screen.Width / 2);
        var next = Math.Clamp(Index + (forward ? 1 : -1), 0, Items.Count - 1);
        if (next != Index)
        {
            Index = next;
            Changed?.Invoke();
        }
    }

    public override void Draw(Renderer r, InputState input)
    {
        r.Fill(Screen, new Color(255, 255, 255, 235));
        r.Outline(Screen, new Color(90, 90, 90));
        r.RenderText("<", Screen.X + 3, Screen.Y + 1, Index > 0 ? VbColors.Black : VbColors.Grey);
        r.RenderText(">", Screen.Right - 9, Screen.Y + 1, Index < Items.Count - 1 ? VbColors.Black : VbColors.Grey);
        var text = Index < Items.Count ? Items[Index] : string.Empty;
        r.RenderText(text, Screen.X + ((Screen.Width - r.TextWidth(text)) / 2), Screen.Y + 1, VbColors.Black);
    }
}

internal enum FormPromptKind
{
    Notice,
    YesNo,
    Input,
}

/// <summary>A modal message inside a form (VB6 <c>MsgBox</c>/<c>InputBox</c>).</summary>
internal sealed class FormPrompt(string text, FormPromptKind kind, string? answer, Action<string>? done)
{
    private readonly TextBox? _box = kind == FormPromptKind.Input ? new TextBox { Text = answer ?? string.Empty, Focused = true, MaxLength = 100 } : null;
    private readonly TextButton _ok = new() { Text = kind == FormPromptKind.YesNo ? "Yes" : "OK" };
    private readonly TextButton _no = new() { Text = kind == FormPromptKind.YesNo ? "No" : "Cancel" };
    private bool? _result;

    public void Update(FormWindow form, InputState input, double elapsedMs)
    {
        Place(form, form.Hud.Context.Renderer);
        _ok.Clicked += Accept;
        _no.Clicked += Decline;
        try
        {
            _ok.Update(input);
            if (kind != FormPromptKind.Notice)
            {
                _no.Update(input);
            }

            if (_box is not null)
            {
                _box.Focused = true;
                _box.Update(input, elapsedMs);
            }

            if (input.Pressed(Keys.Enter) || input.TypedText.Contains('\r'))
            {
                Accept();
            }
            else if (input.Pressed(Keys.Escape))
            {
                Decline();
            }
        }
        finally
        {
            _ok.Clicked -= Accept;
            _no.Clicked -= Decline;
        }

        if (_result is { } accepted)
        {
            form.EndPrompt();
            if (kind == FormPromptKind.YesNo && accepted)
            {
                done?.Invoke(string.Empty);
            }
            else if (kind == FormPromptKind.Input)
            {
                done?.Invoke(accepted ? _box!.Text : string.Empty);
            }
        }
    }

    public void Draw(FormWindow form, Renderer r, InputState input)
    {
        var (box, lines) = Place(form, r);
        r.Fill(box, new Color(235, 225, 200));
        r.Outline(box, new Color(60, 40, 20), 2);
        for (var i = 0; i < lines.Count; i++)
        {
            r.RenderText(lines[i], box.X + 10, box.Y + 8 + (i * 14), VbColors.Black);
        }

        _box?.Draw(r);
        _ok.Draw(r, input);
        if (kind != FormPromptKind.Notice)
        {
            _no.Draw(r, input);
        }
    }

    private void Accept() => _result ??= true;

    private void Decline() => _result ??= false;

    private (Rectangle Box, List<string> Lines) Place(FormWindow form, Renderer r)
    {
        var area = form.Area;
        var width = Math.Min(area.Width - 16, 300);
        var lines = MessageBox.Wrap(r, text, width - 20);
        var height = 8 + (lines.Count * 14) + (_box is null ? 0 : 26) + 32;
        var box = new Rectangle(area.X + ((area.Width - width) / 2), area.Y + ((area.Height - height) / 2), width, height);
        var y = box.Y + 8 + (lines.Count * 14) + 4;
        if (_box is not null)
        {
            _box.Bounds = new Rectangle(box.X + 10, y, width - 20, 18);
            y += 26;
        }

        if (kind == FormPromptKind.Notice)
        {
            _ok.Bounds = new Rectangle(box.X + ((width - 70) / 2), y, 70, 20);
        }
        else
        {
            _ok.Bounds = new Rectangle(box.X + (width / 2) - 75, y, 70, 20);
            _no.Bounds = new Rectangle(box.X + (width / 2) + 5, y, 70, 20);
        }

        return (box, lines);
    }
}
