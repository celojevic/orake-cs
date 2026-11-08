namespace Orake.Client.Ui.Windows;

/// <summary>
/// Placeholder for the Friends panel (VB6 DrawFriendsList, FRIENDS_MouseDown/MouseUp (VB6 also showed the lstFriendslist list box)). It opens and closes from the menu and its key
/// (<see cref="Hud.OpenGuiWindow"/>) and draws a framed title until the window is ported here.
/// </summary>
public sealed class FriendsWindow(Hud hud) : HudWindow(hud, GuiWindowId.Friends)
{
    public override void Draw() => DrawPlaceholder("Friends");
}
