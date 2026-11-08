namespace Orake.Client.Ui.Windows;

/// <summary>
/// Placeholder for the Inventory panel (VB6 DrawInventory, Inventory_MouseDown/MouseUp/DoubleClick, DrawInventoryItemDesc, DrawDragItem). It opens and closes from the menu and its key
/// (<see cref="Hud.OpenGuiWindow"/>) and draws a framed title until the window is ported here.
/// </summary>
public sealed class InventoryWindow(Hud hud) : HudWindow(hud, GuiWindowId.Inventory)
{
    public override void Draw() => DrawPlaceholder("Inventory");
}
