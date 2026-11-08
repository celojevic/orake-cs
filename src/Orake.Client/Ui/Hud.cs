namespace Orake.Client.Ui;

/// <summary>
/// The in-game interface (VB6 <c>DrawGUI</c> and the mouse/keyboard handling in <c>modInput</c>/<c>frmMain</c>): chat,
/// bars, hotbar, menus and every window. Input is handled before the world so the GUI gets clicks first.
/// </summary>
public sealed partial class Hud(ClientContext context)
{
    /// <summary>Handles GUI input for this frame (sets <c>Input.MouseHandled</c>/<c>KeyboardCaptured</c> when it used them).</summary>
    public void Update(double elapsedMs)
    {
    }

    /// <summary>Game keys and clicks on the map: movement, attack, hotbar keys, targeting (VB6 <c>CheckKeys</c>, <c>CheckMovement</c>, <c>CheckAttack</c>, map clicks).</summary>
    public void UpdateWorldInput(double elapsedMs)
    {
    }

    /// <summary>VB6 <c>DrawGUI</c>.</summary>
    public void Draw()
    {
    }

    /// <summary>The mouse cursor (drawn last).</summary>
    public void DrawCursor()
    {
        var r = context.Renderer;
        var mouse = context.Input.Mouse;
        var tint = context.Input.LeftDown ? new Microsoft.Xna.Framework.Color(150, 150, 150) : (Microsoft.Xna.Framework.Color?)null;
        r.RenderTexture(Graphics.TextureSet.Gui, 3, mouse.X, mouse.Y, 0, 0, 32, 32, 32, 32, tint);
    }
}
