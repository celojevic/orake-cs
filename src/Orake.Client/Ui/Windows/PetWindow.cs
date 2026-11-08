namespace Orake.Client.Ui.Windows;

/// <summary>
/// Placeholder for the Pet panel (VB6 DrawPetMenu, Pets_MouseDown/MouseUp/DoubleClick, DrawPetSpellDesc). It opens and closes from the menu and its key
/// (<see cref="Hud.OpenGuiWindow"/>) and draws a framed title until the window is ported here.
/// </summary>
public sealed class PetWindow(Hud hud) : HudWindow(hud, GuiWindowId.Pet)
{
    public override void Draw() => DrawPlaceholder("Pet");
}
