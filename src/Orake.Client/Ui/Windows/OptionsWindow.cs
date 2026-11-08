namespace Orake.Client.Ui.Windows;

/// <summary>
/// Placeholder for the Options panel (VB6 DrawOptions, Options_MouseDown/MouseUp). It opens and closes from the menu and its key
/// (<see cref="Hud.OpenGuiWindow"/>) and draws a framed title until the window is ported here.
/// </summary>
public sealed class OptionsWindow(Hud hud) : HudWindow(hud, GuiWindowId.Options)
{
    public override void Draw() => DrawPlaceholder("Options");
}
