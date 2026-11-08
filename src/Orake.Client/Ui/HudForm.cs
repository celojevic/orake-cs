using Microsoft.Xna.Framework;
using Orake.Client.Core;
using Orake.Client.Core.State;
using Orake.Client.Graphics;
using Orake.Client.Input;

namespace Orake.Client.Ui;

/// <summary>
/// A modal box drawn over the HUD, standing in for one of the VB6 client's separate forms (<c>frmKeybinds</c>,
/// <c>frmBugReport</c> ...). Register it with <see cref="Hud.RegisterForm"/>. While one is <see cref="Visible"/> the
/// most recently shown form gets the mouse and keyboard and nothing behind it does; it is drawn after the HUD, also
/// while the GUI is hidden (the VB6 forms were windows of their own).
/// </summary>
public abstract class HudForm(Hud hud)
{
    public Hud Hud { get; } = hud;

    public bool Visible { get; private set; }

    /// <summary>When the form was last shown, so the newest one is on top.</summary>
    internal long ShownAt { get; private set; }

    protected ClientContext Context => Hud.Context;

    protected Renderer R => Hud.Context.Renderer;

    protected GameClient Client => Hud.Context.Client;

    protected ClientState State => Hud.Context.State;

    protected InputState Input => Hud.Context.Input;

    /// <summary>VB6 <c>frmX.Show</c>; showing a visible form brings it to the front.</summary>
    public void Show()
    {
        ShownAt = Environment.TickCount64;
        if (!Visible)
        {
            Visible = true;
            Opened();
        }
    }

    /// <summary>VB6 <c>Unload Me</c> / <c>Me.Visible = False</c>.</summary>
    public void Close()
    {
        if (Visible)
        {
            Visible = false;
            Closed();
        }
    }

    /// <summary>Input for this frame; called only for the top visible form.</summary>
    public abstract void Update(double elapsedMs);

    public abstract void Draw();

    protected virtual void Opened()
    {
    }

    protected virtual void Closed()
    {
    }

    /// <summary>The usual form frame: a dimmed screen, a panel and a title bar (VB6 form caption).</summary>
    protected void DrawFrame(Rectangle bounds, string title)
    {
        var r = R;
        r.Fill(new Rectangle(0, 0, r.ScreenWidth, r.ScreenHeight), new Color(0, 0, 0, 110));
        r.Fill(bounds, new Color(236, 233, 216));
        r.Outline(bounds, new Color(40, 40, 40), 2);
        var bar = new Rectangle(bounds.X, bounds.Y, bounds.Width, 22);
        r.Fill(bar, new Color(10, 36, 106));
        r.RenderText(title, bounds.X + 8, bounds.Y + 4, VbColors.White);
    }
}
