namespace Orake.Client.Ui.Windows;

/// <summary>
/// Placeholder for the Guild panel (VB6 DrawGuildMenu, Guild_MouseDown/MouseUp). It opens and closes from the menu and its key
/// (<see cref="Hud.OpenGuiWindow"/>) and draws a framed title until the window is ported here.
/// </summary>
public sealed class GuildWindow(Hud hud) : HudWindow(hud, GuiWindowId.Guild)
{
    public override void Draw() => DrawPlaceholder("Guild");
}
