namespace Orake.Client.Ui.Windows;

/// <summary>
/// Placeholder for the Quest Log panel (VB6 DrawQuestLog, QUESTLOG_MouseDown/MouseUp (VB6 also showed the lstQuestLog list box)). It opens and closes from the menu and its key
/// (<see cref="Hud.OpenGuiWindow"/>) and draws a framed title until the window is ported here.
/// </summary>
public sealed class QuestLogWindow(Hud hud) : HudWindow(hud, GuiWindowId.QuestLog)
{
    public override void Draw() => DrawPlaceholder("Quest Log");
}
