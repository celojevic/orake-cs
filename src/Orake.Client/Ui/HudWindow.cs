using Microsoft.Xna.Framework;
using Orake.Client.Core;
using Orake.Client.Core.State;
using Orake.Client.Graphics;
using Orake.Client.Input;

namespace Orake.Client.Ui;

/// <summary>A mouse button (VB6 <c>vbLeftButton</c> = 1, <c>vbRightButton</c> = 2).</summary>
public enum MouseButton
{
    Left = 1,
    Right = 2,
}

/// <summary>
/// One in-game window: its drawing (the VB6 <c>DrawX</c> routine) and its mouse handling (VB6 <c>X_MouseDown</c>,
/// <c>X_MouseUp</c>, <c>X_DoubleClick</c>, its case in <c>HandleMouseScroll</c>). Subclass it under <c>Ui/Windows/</c>
/// and register it with <see cref="Hud.Register"/>; the <see cref="Hud"/> calls it in VB6's fixed order:
/// <list type="bullet">
/// <item><see cref="Draw"/> while <see cref="Visible"/>, at the window's place in VB6 <c>DrawGUI</c>;</item>
/// <item><see cref="DrawOverlay"/> after every window (drag icons, item/spell descriptions);</item>
/// <item>the mouse methods when the window is visible and the mouse is inside <see cref="Area"/>, windows checked
/// from <see cref="GuiWindowId"/> 1 upwards like VB6 <c>HandleMouseDown</c>; a mouse down stops at the first such
/// window unless it is <see cref="ClickThrough"/>, a mouse up reaches all of them;</item>
/// <item><see cref="Update"/> every frame, visible or not.</item>
/// </list>
/// Coordinates are logical screen pixels; <see cref="Mouse"/> is VB6 <c>GlobalX</c>/<c>GlobalY</c>.
/// </summary>
public abstract class HudWindow(Hud hud, GuiWindowId id)
{
    public Hud Hud { get; } = hud;

    public GuiWindowId Id { get; } = id;

    /// <summary>VB6 <c>GUIWindow(Id)</c>: the window's rectangle and visibility, shared with <see cref="Hud.Layout"/>.</summary>
    public GuiWindow Area => Hud.Layout[Id];

    /// <summary>Use <see cref="Hud.SetVisible"/> to open or close a window so its <see cref="Opened"/>/<see cref="Closed"/> run.</summary>
    public bool Visible => Area.Visible;

    /// <summary>
    /// The mouse goes on to the windows after this one and to the map (VB6 had no <c>Exit Sub</c> for
    /// <c>GUI_CHAT</c> and <c>GUI_BARS</c>).
    /// </summary>
    public virtual bool ClickThrough => false;

    /// <summary>Typed characters go to this window instead of the chat box while it is visible (VB6 currency/market/change-name input).</summary>
    public virtual bool WantsTextInput => false;

    protected ClientContext Context => Hud.Context;

    protected Renderer R => Hud.Context.Renderer;

    protected GameClient Client => Hud.Context.Client;

    protected ClientState State => Hud.Context.State;

    protected InputState Input => Hud.Context.Input;

    protected GuiLayout Layout => Hud.Layout;

    /// <summary>VB6 <c>GlobalX</c>/<c>GlobalY</c>.</summary>
    protected Point Mouse => Hud.Mouse;

    public virtual void Update(double elapsedMs)
    {
    }

    public virtual void Draw()
    {
    }

    /// <summary>Drawn after every window while visible: VB6 <c>DrawDragItem</c>, <c>DrawInventoryItemDesc</c> and the like.</summary>
    public virtual void DrawOverlay()
    {
    }

    public virtual void MouseDown(MouseButton button)
    {
    }

    public virtual void MouseUp(MouseButton button)
    {
    }

    public virtual void DoubleClick()
    {
    }

    /// <summary>The wheel turned over the window (VB6 <c>HandleMouseScroll</c>). Return false to stop the wheel there, like VB6's <c>Case Else: Exit Sub</c>.</summary>
    public virtual bool MouseScroll(bool down) => false;

    /// <summary>A typed character while <see cref="WantsTextInput"/> ('\b' backspace, '\r' enter), VB6 <c>HandleKeyPresses</c>.</summary>
    public virtual void TextInput(char c)
    {
    }

    public virtual void Opened()
    {
    }

    public virtual void Closed()
    {
    }

    /// <summary>VB6's inclusive hit test (<c>GlobalX &gt;= x And GlobalX &lt;= x + w</c> ...).</summary>
    protected bool MouseOver(int x, int y, int width, int height) => Hud.MouseOver(x, y, width, height);

    /// <summary>
    /// A placeholder look for a window nobody has ported yet: the 9-slice box (VB6 <c>RenderTextureRectangle</c>)
    /// and the window's name.
    /// </summary>
    protected void DrawPlaceholder(string title)
    {
        var a = Area;
        R.RenderTextureRectangle(a.X, a.Y, a.Width, a.Height);
        R.RenderText(title, a.X + ((a.Width - R.TextWidth(title)) / 2), a.Y + 8, VbColors.Yellow);
    }
}
