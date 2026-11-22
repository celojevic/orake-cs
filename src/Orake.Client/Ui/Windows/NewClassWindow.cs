using Orake.Client.Graphics;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.Ui.Windows;

/// <summary>
/// The class (outfit) choice offered by the server (VB6 <c>HandleNewClass</c>, <c>DrawNewClass</c>,
/// <c>NewClass_MouseDown</c>/<c>MouseUp</c>): three class names; clicking one sends it and lets the player move again.
/// The screen is darkened meanwhile by <see cref="Rendering.ScreenEffects.OverlayVisible"/>.
/// </summary>
/// <remarks>VB6 also drew each class's description, but the client never received one (<c>Class().Desc</c> stayed empty).</remarks>
public sealed class NewClassWindow : HudWindow
{
    private readonly bool[] _pressed = new bool[4];
    private int _hoverSound;

    public NewClassWindow(Hud hud)
        : base(hud, GuiWindowId.NewClass)
    {
        hud.Context.Client.Combat.NewClassOffered += () => hud.SetVisible(GuiWindowId.NewClass, true);
    }

    /// <summary>VB6 <c>DrawNewClass</c>.</summary>
    public override void Draw()
    {
        var (x, y, width, height) = (Area.X, Area.Y, Area.Width, Area.Height);
        R.RenderTexture(TextureSet.Gui, 30, x, y, 0, 0, width, height, width, height);
        var current = State.Me is { Class: >= 1 and <= MaxClasses } me ? State.Classes[me.Class].Name.Trim() : string.Empty;

        // VB6 centred the caption by the width of "Select class: (...)"; kept.
        R.RenderText($"Select outfit: ({current})", x + (width / 2f) - (R.TextWidth($"Select class: ({current})") / 2f), y + 10, VbColors.Pink);
        for (var i = 1; i <= 3; i++)
        {
            var (name, bx, by) = Choice(i);
            int colour;
            if (_pressed[i])
            {
                colour = VbColors.Grey;
            }
            else if (MouseOver((int)bx, by, R.TextWidth(name), 14))
            {
                colour = VbColors.Cyan;
                if (_hoverSound != i)
                {
                    Hud.PlaySound(Hud.SoundButtonHover);
                    _hoverSound = i;
                }
            }
            else
            {
                colour = VbColors.Yellow;
                if (_hoverSound == i)
                {
                    _hoverSound = 0;
                }
            }

            R.RenderText(name, bx, by, colour);
        }
    }

    /// <summary>VB6 <c>NewClass_MouseDown</c>.</summary>
    public override void MouseDown(MouseButton button)
    {
        for (var i = 1; i <= 3; i++)
        {
            _pressed[i] = OverChoice(i);
        }
    }

    /// <summary>VB6 <c>NewClass_MouseUp</c>: sends the pressed class, closes the window and lets the player move.</summary>
    public override void MouseUp(MouseButton button)
    {
        for (var i = 1; i <= 3; i++)
        {
            if (_pressed[i] && OverChoice(i))
            {
                Client.Combat.SendNewClass(State.Combat.NewClassChoices[i]);
                Hud.SetVisible(GuiWindowId.NewClass, false);
                if (Context.Effects is { } effects)
                {
                    effects.OverlayVisible = false;
                }

                State.CanMove = true;
                Hud.PlaySound(Hud.SoundButtonClick);
            }
        }

        Array.Clear(_pressed);
    }

    /// <summary>A choice's class name and where it is drawn: centred 130 pixels left of, at, and right of the middle.</summary>
    private (string Name, float X, int Y) Choice(int i)
    {
        var classNum = State.Combat.NewClassChoices[i];
        var name = classNum is >= 1 and <= MaxClasses ? State.Classes[classNum].Name.Trim() : string.Empty;
        var middle = Area.X + (Area.Width / 2f) + ((i - 2) * 130);
        return (name, middle - (R.TextWidth(name) / 2f), Area.Y + 28);
    }

    private bool OverChoice(int i)
    {
        var (name, x, y) = Choice(i);
        var width = R.TextWidth(name);
        return Mouse.X >= x && Mouse.X <= x + width && Mouse.Y >= y && Mouse.Y <= y + 14;
    }
}
