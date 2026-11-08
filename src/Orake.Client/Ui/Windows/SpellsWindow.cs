namespace Orake.Client.Ui.Windows;

/// <summary>
/// Placeholder for the Spells panel (VB6 DrawSkills, Spells_MouseDown/MouseUp/DoubleClick, DrawPlayerSpellDesc, DrawDragSpell). It opens and closes from the menu and its key
/// (<see cref="Hud.OpenGuiWindow"/>) and draws a framed title until the window is ported here.
/// </summary>
public sealed class SpellsWindow(Hud hud) : HudWindow(hud, GuiWindowId.Spells), ICyclePages
{
    public override void Draw() => DrawPlaceholder("Spells");

    /// <summary>The cycle-page key (VB6 X) and the wheel turn this window's pages; to be ported with the window.</summary>
    public void CyclePage()
    {
    }
}
