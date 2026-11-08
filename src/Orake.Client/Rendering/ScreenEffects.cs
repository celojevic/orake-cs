namespace Orake.Client.Rendering;

/// <summary>Whole-screen effects: thunder flash, the dark overlay, "YOU ARE DEAD", fades and flashes (VB6 <c>Render_Graphics</c>, <c>SpecialEffect</c>).</summary>
public sealed partial class ScreenEffects(ClientContext context)
{
    private ClientContext Context { get; } = context;

    public void Update(double elapsedMs)
    {
    }

    public void DrawThunder()
    {
    }

    /// <summary>VB6 <c>DrawOverlay</c> while <c>OverlayVisible</c>.</summary>
    public void DrawOverlay()
    {
    }

    /// <summary>VB6: the dark screen and "YOU ARE DEAD" while we're dead.</summary>
    public void DrawDeath()
    {
    }

    /// <summary>VB6 <c>FadeAmount</c> and <c>FlashTimer</c>.</summary>
    public void DrawFadeAndFlash()
    {
    }
}
