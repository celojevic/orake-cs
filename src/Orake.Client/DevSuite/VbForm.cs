using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Orake.Client.Core;
using Orake.Client.Core.State;
using Orake.Client.Graphics;
using Orake.Client.Input;
using Orake.Client.Ui;

namespace Orake.Client.DevSuite;

/// <summary>
/// A DevSuite form (VB6 <c>frmEditor_*</c>, <c>frmMapProperties</c>) as a window over the game: a title bar to drag
/// it by, a close box (VB6's [X], which runs <see cref="OnCloseBox"/>), and its controls. <see cref="MsgBox"/>,
/// <see cref="MsgBoxYesNo"/> and <see cref="InputBox"/> stand in for VB6's, as a box inside the form.
/// </summary>
public abstract class VbForm
{
    public const int TitleHeight = 20;
    public const int Border = 3;

    private readonly List<VbControl> _controls = [];
    private readonly Queue<Prompt> _prompts = new();
    private VbControl? _popup;
    private VbTextBox? _focus;
    private bool _placed;
    private Point? _drag;

    protected VbForm(DevSuiteHost host, string caption, int clientWidth, int clientHeight)
    {
        Host = host;
        Caption = caption;
        ClientWidth = clientWidth;
        ClientHeight = clientHeight;
    }

    public DevSuiteHost Host { get; }

    public string Caption { get; set; }

    public int ClientWidth { get; protected set; }

    public int ClientHeight { get; protected set; }

    public int X { get; set; }

    public int Y { get; set; }

    public bool Visible { get; private set; }

    public Rectangle Area => new(X, Y, ClientWidth + (2 * Border), ClientHeight + TitleHeight + Border);

    public Point Origin => new(X + Border, Y + TitleHeight);

    public int ScreenHeight => R.ScreenHeight;

    public IReadOnlyList<VbControl> Controls => _controls;

    protected ClientContext Context => Host.Context;

    protected GameClient Client => Host.Context.Client;

    protected ClientState State => Host.Context.State;

    protected Renderer R => Host.Context.Renderer;

    /// <summary>VB6 <c>.Show</c>: opens the form in front (centred the first time, VB6 <c>CenterOwner</c>).</summary>
    public void Show()
    {
        if (!_placed)
        {
            _placed = true;
            X = Math.Max(0, (R.ScreenWidth - Area.Width) / 2);
            Y = Math.Max(DevSuiteMenu.Height, (R.ScreenHeight - Area.Height) / 2);
        }

        Visible = true;
        Host.BringToFront(this);
    }

    /// <summary>VB6 <c>Unload Me</c>/<c>.Hide</c>: closes without asking.</summary>
    public void Hide()
    {
        if (!Visible)
        {
            return;
        }

        Visible = false;
        _prompts.Clear();
        SetPopup(null);
        Focus(null);
        OnHidden();
    }

    /// <summary>VB6 <c>Form_Unload</c> when the form's [X] is clicked; the default just closes it.</summary>
    protected virtual void OnCloseBox() => Hide();

    protected virtual void OnHidden()
    {
    }

    /// <summary>Called every frame while shown (VB6 timers on the form, previews).</summary>
    protected virtual void Tick(double elapsedMs)
    {
    }

    public void MsgBox(string text) => _prompts.Enqueue(new Prompt(text, PromptKind.Notice, null, null, null));

    /// <summary>VB6 <c>If MsgBox(text, vbYesNo) = vbYes Then yes Else no</c>.</summary>
    public void MsgBoxYesNo(string text, Action yes, Action? no = null) => _prompts.Enqueue(new Prompt(text, PromptKind.YesNo, null, _ => yes(), no));

    /// <summary>VB6 <c>InputBox(text, , default)</c>: <paramref name="ok"/> gets the answer, "" for Cancel like VB6.</summary>
    public void InputBox(string text, string defaultAnswer, Action<string> ok) =>
        _prompts.Enqueue(new Prompt(text, PromptKind.Input, defaultAnswer, ok, null));

    protected T Add<T>(T control) where T : VbControl
    {
        _controls.Add(control);
        _zOrder = null;
        return control;
    }

    private List<VbControl>? _zOrder;

    /// <summary>
    /// The controls from the bottom up. A .frm lists the topmost control first among its siblings (a frame written
    /// before an overlapping sibling covers it), and every control lies over its container.
    /// </summary>
    private List<VbControl> ZOrder
    {
        get
        {
            if (_zOrder is null)
            {
                var children = _controls.ToLookup(c => c.Parent);
                _zOrder = new List<VbControl>(_controls.Count);
                void Visit(VbControl? parent)
                {
                    foreach (var child in children[parent].Reverse())
                    {
                        _zOrder.Add(child);
                        Visit(child);
                    }
                }

                Visit(null);
            }

            return _zOrder;
        }
    }

    /// <summary>Makes the option buttons in <paramref name="options"/> clear each other.</summary>
    protected static void Group(params VbOption[] options)
    {
        var group = options.ToList();
        foreach (var o in options)
        {
            o.Group = group;
        }
    }

    internal void Focus(VbTextBox? box)
    {
        if (_focus == box)
        {
            return;
        }

        var old = _focus;
        _focus = box;
        old?.SetFocus(false);
        box?.SetFocus(true);
    }

    internal void FocusNext(VbTextBox from)
    {
        var boxes = _controls.OfType<VbTextBox>().Where(b => b.IsShown && b.IsEnabled).ToList();
        var i = boxes.IndexOf(from);
        Focus(boxes.Count == 0 ? null : boxes[(i + 1) % boxes.Count]);
    }

    internal void SetPopup(VbControl? control)
    {
        if (_popup is VbComboBox old && old != control)
        {
            old.ClosePopup();
        }

        _popup = control;
    }

    /// <summary>The form takes this frame's input (only the front form gets the keyboard).</summary>
    internal void Update(InputState input, double elapsedMs, bool front)
    {
        foreach (var c in _controls)
        {
            c.Place(Origin);
        }

        Tick(elapsedMs);
        if (!Visible)
        {
            return;
        }

        if (_prompts.TryPeek(out var prompt))
        {
            if (front)
            {
                prompt.Update(this, input, elapsedMs);
            }

            if (input.MouseIn(Area))
            {
                input.MouseHandled = true;
            }

            input.KeyboardCaptured |= front;
            return;
        }

        if (_drag is { } grab)
        {
            if (input.LeftDown)
            {
                X = Math.Clamp(input.Mouse.X - grab.X, -Area.Width + 60, R.ScreenWidth - 60);
                Y = Math.Clamp(input.Mouse.Y - grab.Y, 0, R.ScreenHeight - TitleHeight);
                foreach (var c in _controls)
                {
                    c.Place(Origin);
                }
            }
            else
            {
                _drag = null;
            }

            input.MouseHandled = true;
            return;
        }

        if (!front)
        {
            // Behind another form: the mouse only lifts it to the front (handled by the host).
            if (input.MouseIn(Area))
            {
                input.MouseHandled = true;
            }

            return;
        }

        if (_popup is { } popup && (!popup.IsShown || popup.UpdatePopup(this, input)))
        {
            if (!popup.IsShown)
            {
                SetPopup(null);
            }
        }

        if (input.LeftClicked && !input.MouseHandled && TitleBar.Contains(input.Mouse))
        {
            input.MouseHandled = true;
            if (CloseBox.Contains(input.Mouse))
            {
                OnCloseBox();
            }
            else
            {
                _drag = new Point(input.Mouse.X - X, input.Mouse.Y - Y);
            }

            return;
        }

        if (input.LeftClicked && !input.MouseHandled && input.MouseIn(Area))
        {
            // A click outside every text box takes the focus away (VB6 moved it to the clicked control).
            Focus(null);
        }

        var order = ZOrder;
        for (var i = order.Count - 1; i >= 0; i--)
        {
            var c = order[i];
            if (c.IsShown)
            {
                c.Update(this, input, elapsedMs);
            }

            if (!Visible)
            {
                return; // a handler closed the form
            }
        }

        if (_focus is not null && (!_focus.IsShown || !_focus.IsEnabled))
        {
            Focus(null);
        }

        if (_focus is not null)
        {
            input.KeyboardCaptured = true;
            if (input.Pressed(Keys.Escape))
            {
                Focus(null);
            }
        }

        if (input.MouseIn(Area) && (input.LeftClicked || input.RightClicked || input.ScrollDelta != 0 || input.LeftDown))
        {
            input.MouseHandled = true;
        }
    }

    private Rectangle TitleBar => new(X, Y, Area.Width, TitleHeight);

    private Rectangle CloseBox => new(X + Area.Width - 20, Y + 3, 16, 14);

    internal void Draw(Renderer r, InputState input)
    {
        var a = Area;
        r.Fill(a, VbControl.Face);
        r.Outline(a, VbControl.DarkShadow);
        r.Fill(new Rectangle(a.X + 2, a.Y + 2, a.Width - 4, TitleHeight - 3), Host.Front == this ? new Color(10, 36, 106) : new Color(128, 128, 128));
        r.RenderText(r.Fonts.Default, VbControl.Fit(r, Caption, a.Width - 40), a.X + 6, a.Y + 2 + ((TitleHeight - 3 - r.Fonts.Default.LineHeight) / 2), Color.White);
        var close = CloseBox;
        r.Fill(close, VbControl.Face);
        r.Outline(close, VbControl.DarkShadow);
        r.RenderText(r.Fonts.Default, "x", close.X + ((close.Width - r.TextWidth("x")) / 2), close.Y + ((close.Height - r.Fonts.Default.LineHeight) / 2), Color.Black);
        foreach (var c in ZOrder)
        {
            if (c.IsShown)
            {
                c.Place(Origin);
                c.Draw(r, input);
            }
        }

        if (_popup is { IsShown: true } popup)
        {
            popup.DrawPopup(r, input);
        }

        if (_prompts.TryPeek(out var prompt))
        {
            prompt.Draw(this, r, input);
        }
    }

    internal void EndPrompt() => _prompts.Dequeue();

    private enum PromptKind
    {
        Notice,
        YesNo,
        Input,
    }

    private sealed class Prompt(string text, PromptKind kind, string? answer, Action<string>? done, Action? declined)
    {
        private readonly Ui.TextBox? _box = kind == PromptKind.Input ? new Ui.TextBox { Text = answer ?? string.Empty, Focused = true, MaxLength = 255 } : null;
        private readonly TextButton _ok = new() { Text = kind == PromptKind.YesNo ? "Yes" : "OK" };
        private readonly TextButton _no = new() { Text = kind == PromptKind.YesNo ? "No" : "Cancel" };
        private bool? _result;

        public void Update(VbForm form, InputState input, double elapsedMs)
        {
            Place(form, form.R);
            _ok.Clicked += Accept;
            _no.Clicked += Decline;
            try
            {
                _ok.Update(input);
                if (kind != PromptKind.Notice)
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

            input.TypedTaken = input.TypedText.Count;
            if (_result is not { } accepted)
            {
                return;
            }

            form.EndPrompt();
            if (kind == PromptKind.YesNo)
            {
                if (accepted)
                {
                    done?.Invoke(string.Empty);
                }
                else
                {
                    declined?.Invoke();
                }
            }
            else if (kind == PromptKind.Input)
            {
                done?.Invoke(accepted ? _box!.Text : string.Empty);
            }
        }

        public void Draw(VbForm form, Renderer r, InputState input)
        {
            var (box, lines) = Place(form, r);
            r.Fill(form.Area, new Color(0, 0, 0, 60));
            r.Fill(box, VbControl.Face);
            r.Outline(box, VbControl.DarkShadow, 2);
            var lh = r.Fonts.Default.LineHeight;
            for (var i = 0; i < lines.Count; i++)
            {
                r.RenderText(r.Fonts.Default, lines[i], box.X + 10, box.Y + 8 + (i * lh), Color.Black);
            }

            _box?.Draw(r);
            _ok.Draw(r, input);
            if (kind != PromptKind.Notice)
            {
                _no.Draw(r, input);
            }
        }

        private void Accept() => _result ??= true;

        private void Decline() => _result ??= false;

        private (Rectangle Box, List<string> Lines) Place(VbForm form, Renderer r)
        {
            var area = form.Area;
            var width = Math.Clamp(area.Width - 16, 200, 360);
            var lh = r.Fonts.Default.LineHeight;
            var lines = Ui.MessageBox.Wrap(r, text, width - 20);
            var height = 8 + (lines.Count * lh) + (_box is null ? 0 : 26) + 34;
            var box = new Rectangle(area.X + ((area.Width - width) / 2), area.Y + Math.Max(TitleHeight, (area.Height - height) / 2), width, height);
            var y = box.Y + 8 + (lines.Count * lh) + 4;
            if (_box is not null)
            {
                _box.Bounds = new Rectangle(box.X + 10, y, width - 20, 18);
                y += 26;
            }

            if (kind == PromptKind.Notice)
            {
                _ok.Bounds = new Rectangle(box.X + ((width - 70) / 2), y, 70, 22);
            }
            else
            {
                _ok.Bounds = new Rectangle(box.X + (width / 2) - 75, y, 70, 22);
                _no.Bounds = new Rectangle(box.X + (width / 2) + 5, y, 70, 22);
            }

            return (box, lines);
        }
    }
}
