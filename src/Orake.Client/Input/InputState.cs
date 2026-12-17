using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Orake.Client.Input;

/// <summary>
/// Keyboard, mouse and typed text for one frame. The VB6 client reacted to form events (KeyDown, MouseDown, KeyPress);
/// here components poll this once per frame: <see cref="Pressed(Keys)"/> is true on the frame a key goes down,
/// <see cref="TypedText"/> holds the characters typed this frame (with repeat and keyboard layout applied).
/// </summary>
public sealed class InputState
{
    private KeyboardState _keys;
    private KeyboardState _previousKeys;
    private MouseState _mouse;
    private MouseState _previousMouse;
    private readonly List<char> _typedPending = new();
    private readonly List<Keys> _repeatPending = new();

    /// <summary>The window's back buffer is scaled to this logical size; mouse positions are converted to it.</summary>
    public Func<Point, Point> ToLogical { get; set; } = p => p;

    /// <summary>Characters typed this frame (printable characters, plus '\b' for backspace and '\r' for enter).</summary>
    public IReadOnlyList<char> TypedText { get; private set; } = [];

    /// <summary>
    /// How much of <see cref="TypedText"/> a text box has taken this frame. A box takes the typing up to a Tab and
    /// leaves the rest for the box the Tab moves to, so the same keys never reach two boxes.
    /// </summary>
    public int TypedTaken { get; set; }

    /// <summary>A text box has acted on this frame's Tab already.</summary>
    public bool TabTaken { get; set; }

    /// <summary>Keys that went down or auto-repeated this frame (from the OS key repeat).</summary>
    public IReadOnlyList<Keys> RepeatedKeys { get; private set; } = [];

    public Point Mouse { get; private set; }

    public int ScrollDelta { get; private set; }

    /// <summary>Set by whoever handled a click this frame, so the layers below don't also react (VB6 <c>Exit Sub</c> chains).</summary>
    public bool MouseHandled { get; set; }

    /// <summary>Set by a focused text box so key bindings don't fire while typing (VB6 <c>inChat</c>).</summary>
    public bool KeyboardCaptured { get; set; }

    /// <summary>Called from the window's TextInput event.</summary>
    public void OnTextInput(char character, Keys key)
    {
        _typedPending.Add(character);
        _repeatPending.Add(key);
    }

    public void Update(bool windowActive) =>
        Update(windowActive ? Keyboard.GetState() : default, windowActive ? Microsoft.Xna.Framework.Input.Mouse.GetState() : _mouse);

    /// <summary>Advances a frame with the given device states (the window passes the real ones; tests their own).</summary>
    public void Update(KeyboardState keys, MouseState mouse)
    {
        _previousKeys = _keys;
        _previousMouse = _mouse;
        _keys = keys;
        _mouse = mouse;
        Mouse = ToLogical(_mouse.Position);
        ScrollDelta = _mouse.ScrollWheelValue - _previousMouse.ScrollWheelValue;
        TypedText = _typedPending.ToArray();
        RepeatedKeys = _repeatPending.ToArray();
        _typedPending.Clear();
        _repeatPending.Clear();
        MouseHandled = false;
        KeyboardCaptured = false;
        TypedTaken = 0;
        TabTaken = false;
    }

    public bool Down(Keys key) => _keys.IsKeyDown(key);

    public bool Pressed(Keys key) => _keys.IsKeyDown(key) && !_previousKeys.IsKeyDown(key);

    public bool Released(Keys key) => !_keys.IsKeyDown(key) && _previousKeys.IsKeyDown(key);

    public bool Shift => Down(Keys.LeftShift) || Down(Keys.RightShift);

    public bool Control => Down(Keys.LeftControl) || Down(Keys.RightControl);

    public bool LeftDown => _mouse.LeftButton == ButtonState.Pressed;

    public bool RightDown => _mouse.RightButton == ButtonState.Pressed;

    public bool LeftClicked => _mouse.LeftButton == ButtonState.Pressed && _previousMouse.LeftButton == ButtonState.Released;

    public bool RightClicked => _mouse.RightButton == ButtonState.Pressed && _previousMouse.RightButton == ButtonState.Released;

    public bool LeftReleased => _mouse.LeftButton == ButtonState.Released && _previousMouse.LeftButton == ButtonState.Pressed;

    public bool RightReleased => _mouse.RightButton == ButtonState.Released && _previousMouse.RightButton == ButtonState.Pressed;

    public bool MouseIn(Rectangle area) => area.Contains(Mouse);

    public bool MouseIn(int x, int y, int width, int height) => MouseIn(new Rectangle(x, y, width, height));
}
