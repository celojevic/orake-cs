using Orake.Client.Graphics;
using Orake.Client.Input;

namespace Orake.Client.Ui.Windows;

/// <summary>
/// The chat box (VB6 <c>GUI_CHAT</c>): its drawing in <c>DrawGUI</c> and <c>RenderChatTextBuffer</c>, typing
/// (<c>HandleKeyPresses</c>: <c>chatOn</c>, <c>MyText</c>), the scroll buttons (<c>ChatScroll_MouseDown</c>,
/// <c>ChatButtonUp</c>/<c>Down</c> every 50 ms) and the wheel (<c>HandleMouseScroll</c>).
/// </summary>
/// <remarks>
/// Added: Up and Down recall lines sent earlier while typing (VB6 had no chat history; the arrow keys did nothing
/// while the chat line was open).
/// </remarks>
public sealed class ChatWindow(Hud hud) : HudWindow(hud, GuiWindowId.Chat)
{
    /// <summary>VB6 <c>MyText</c>'s limit.</summary>
    public const int MaxTextLength = 250;

    private const int HistorySize = 50;

    private readonly List<string> _history = new();
    private int _historyIndex;
    private double _blinkTimer;
    private double _scrollTimer;
    private bool _showCaret = true;
    private bool _scrollUp;
    private bool _scrollDown;

    /// <summary>VB6 <c>chatOn</c>.</summary>
    public bool ChatOn { get; private set; }

    /// <summary>VB6 <c>MyText</c>: what is being typed.</summary>
    public string Text { get; private set; } = string.Empty;

    /// <summary>The chat box is click-through, as in VB6 (its buttons are checked after the window loop).</summary>
    public override bool ClickThrough => true;

    /// <summary>VB6 GameLoop: the caret blink (<c>tmr500</c>) and held scroll buttons (<c>chattmr</c>, 50 ms).</summary>
    public override void Update(double elapsedMs)
    {
        _blinkTimer += elapsedMs;
        if (_blinkTimer >= 500)
        {
            _blinkTimer -= 500;
            _showCaret = !_showCaret;
        }

        _scrollTimer += elapsedMs;
        if (_scrollTimer >= 50)
        {
            _scrollTimer = 0;
            if (_scrollUp)
            {
                Hud.ChatText.ScrollBy(up: true);
            }

            if (_scrollDown)
            {
                Hud.ChatText.ScrollBy(up: false);
            }
        }
    }

    /// <summary>
    /// The chat part of VB6 <c>HandleKeyPresses</c>: Escape (the close-chat key) closes the line and forgets the text;
    /// Enter (the open-chat key) toggles the line and sends what was typed (<see cref="ChatCommands.Submit"/>);
    /// other characters are typed while the line is open.
    /// </summary>
    public void HandleKeys(InputState input)
    {
        var keys = Hud.Keys;
        if (KeyBindings.WasPressed(input, keys.ChatOffKey))
        {
            if (ChatOn)
            {
                ChatOn = false;
                Text = string.Empty;
                return;
            }

            // Added: with the chat closed, Escape closes the right-click menu (VB6 only closed it with [Close]).
            Hud.SetVisible(GuiWindowId.RightMenu, false);
        }

        var enter = KeyBindings.WasPressed(input, keys.ChatOnKey);
        foreach (var c in input.TypedText)
        {
            if (c is '\r' or '\n')
            {
                enter |= keys.ChatOnKey[1] == KeyBindings.VkReturn || keys.ChatOnKey[2] == KeyBindings.VkReturn;
                continue;
            }

            if (!ChatOn)
            {
                continue;
            }

            if (c == '\b')
            {
                if (Text.Length > 0)
                {
                    Text = Text[..^1];
                }
            }
            else if (!char.IsControl(c) && Text.Length < MaxTextLength)
            {
                Text += c;
            }
        }

        if (ChatOn)
        {
            RecallHistory(input);
        }

        if (enter)
        {
            Submit();
        }
    }

    /// <summary>VB6: Enter flips <c>chatOn</c> and sends <c>MyText</c>.</summary>
    private void Submit()
    {
        ChatOn = !ChatOn;
        var text = Text;
        Text = string.Empty;
        if (text.Length == 0)
        {
            return;
        }

        _history.Add(text);
        if (_history.Count > HistorySize)
        {
            _history.RemoveAt(0);
        }

        _historyIndex = _history.Count;
        Hud.Commands.Submit(text);
    }

    private void RecallHistory(InputState input)
    {
        if (_history.Count == 0)
        {
            return;
        }

        if (input.Pressed(Microsoft.Xna.Framework.Input.Keys.Up))
        {
            _historyIndex = Math.Max(0, _historyIndex - 1);
            Text = _history[_historyIndex];
        }
        else if (input.Pressed(Microsoft.Xna.Framework.Input.Keys.Down))
        {
            _historyIndex = Math.Min(_history.Count, _historyIndex + 1);
            Text = _historyIndex < _history.Count ? _history[_historyIndex] : string.Empty;
        }
    }

    /// <summary>Closes the chat line (VB6 <c>chatOn = False</c> from other windows, e.g. the market).</summary>
    public void Close()
    {
        ChatOn = false;
    }

    /// <summary>VB6 <c>ChatScroll_MouseDown</c>: the scroll buttons work while the chat line is open.</summary>
    public void ScrollButtonsMouseDown()
    {
        if (!ChatOn || Hud.IsVisible(GuiWindowId.Currency))
        {
            return;
        }

        for (var i = 21; i <= 22; i++)
        {
            var at = Layout.ChatButtonPosition(i);
            var button = Layout.Buttons[i];
            if (button.Contains(at.X, at.Y, Mouse.X, Mouse.Y))
            {
                button.State = GuiButton.Clicked;
                if (i == 21)
                {
                    _scrollUp = true;
                }
                else
                {
                    _scrollDown = true;
                }
            }
        }
    }

    /// <summary>VB6 <c>HandleMouseUp</c>: <c>ChatButtonUp = ChatButtonDown = False</c>.</summary>
    public void StopScrolling()
    {
        _scrollUp = false;
        _scrollDown = false;
    }

    /// <summary>VB6 <c>HandleMouseScroll</c> over the chat box.</summary>
    public override bool MouseScroll(bool down)
    {
        Hud.ChatText.ScrollBy(up: !down);
        return true;
    }

    /// <summary>VB6 <c>DrawGUI</c>'s chat box and <c>RenderChatTextBuffer</c>.</summary>
    public override void Draw()
    {
        var area = Area;
        var dy = Layout.ScreenHeight - area.Height;
        if (ChatOn)
        {
            R.RenderTexture(TextureSet.Gui, 1, 0, dy, 0, 0, area.Width, area.Height, area.Width, area.Height);
            var shown = ChatBuffer.VisibleInput(Text, area.Width, R.TextWidth) + (_showCaret ? "|" : string.Empty);
            R.RenderText(shown, 38, dy + 128, VbColors.White);
            for (var i = 21; i <= 22; i++)
            {
                var at = Layout.ChatButtonPosition(i);
                Hud.DrawButton(i, at.X, at.Y);
            }
        }
        else
        {
            R.RenderTexture(TextureSet.Gui, 15, area.X, area.Y, 0, 0, area.Width, area.Height, area.Width, area.Height);
            R.RenderText("Press 'ENTER' to start chatting...", 38, area.Y + 128, VbColors.White);
        }

        foreach (var (line, offset) in Hud.ChatText.VisibleWithOffsets())
        {
            R.RenderText(line.Text, area.X + ChatBuffer.OffsetX, area.Y + offset, (int)line.Color);
        }
    }
}
