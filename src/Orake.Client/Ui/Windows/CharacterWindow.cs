namespace Orake.Client.Ui.Windows;

/// <summary>
/// Placeholder for the Character panel (VB6 DrawCharacter, DrawEquipment, Character_MouseDown/MouseUp/DoubleClick, DrawCharacterItemDesc, DrawSkillTooltip). It opens and closes from the menu and its key
/// (<see cref="Hud.OpenGuiWindow"/>) and draws a framed title until the window is ported here.
/// </summary>
public sealed class CharacterWindow(Hud hud) : HudWindow(hud, GuiWindowId.Character), ICyclePages
{
    public override void Draw() => DrawPlaceholder("Character");

    /// <summary>The cycle-page key (VB6 X) and the wheel turn this window's pages; to be ported with the window.</summary>
    public void CyclePage()
    {
    }
}
