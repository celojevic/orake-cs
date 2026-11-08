namespace Orake.Client.Ui.Windows;

/// <summary>
/// The menu buttons bottom right (VB6 <c>DrawMenu</c>, <c>Menu_MouseDown</c>, <c>Menu_MouseUp</c>): inventory, spells,
/// character, options, quest log, guild, (hidden) friends and pet, each opening its panel with <see cref="Hud.OpenGuiWindow"/>.
/// </summary>
public sealed class MenuWindow(Hud hud) : HudWindow(hud, GuiWindowId.Menu)
{
    /// <summary>VB6 <c>DrawMenu</c>.</summary>
    public override void Draw()
    {
        foreach (var number in GuiLayout.MenuButtons)
        {
            if (Layout.Buttons[number].Visible)
            {
                var at = Layout.MenuButtonPosition(number);
                Hud.DrawButton(number, at.X, at.Y);
            }
        }
    }

    /// <summary>VB6 <c>Menu_MouseDown</c>: presses the button under the mouse.</summary>
    public override void MouseDown(MouseButton button)
    {
        var number = Layout.MenuButtonAt(Mouse.X, Mouse.Y);
        if (number > 0)
        {
            Layout.Buttons[number].State = GuiButton.Clicked;
        }
    }

    /// <summary>VB6 <c>Menu_MouseUp</c>: releasing on a pressed button opens its panel, with the click sound.</summary>
    public override void MouseUp(MouseButton button)
    {
        var number = Layout.MenuButtonAt(Mouse.X, Mouse.Y);
        if (number > 0 && Layout.Buttons[number].State == GuiButton.Clicked)
        {
            switch (number)
            {
                case >= 1 and <= 6:
                    Hud.OpenGuiWindow(number);
                    break;
                case 44:
                    Hud.OpenGuiWindow(7);
                    break;

                // 38 (friends) did nothing in VB6; its button is hidden.
            }

            Hud.PlaySound(Hud.SoundButtonClick);
        }

        Layout.ResetClickedButtons();
    }
}
