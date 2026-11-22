using Microsoft.Xna.Framework;
using Orake.Client.Core.Features;
using Orake.Client.Core.State;
using Orake.Client.Graphics;
using Orake.Common.Game;
using Orake.Common.Text;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.Ui.Windows;

/// <summary>
/// The pet panel (VB6 <c>DrawPetMenu</c>, <c>DrawPetSpellDesc</c>, <c>IsPItem</c>, <c>Pets_MouseDown</c>/<c>MouseUp</c>/
/// <c>DoubleClick</c>): our pet's name, level, sprite, HP and MP bars, "Release Pet", its four spells (double-click to
/// cast) and the behaviour buttons 41-43 (attack on sight, guard, do nothing).
/// </summary>
public sealed class PetWindow(Hud hud) : HudWindow(hud, GuiWindowId.Pet)
{
    /// <summary>VB6 <c>PTop</c>, <c>PLeft</c>, <c>POffsetX</c>, <c>PColumns</c>.</summary>
    public const int PTop = 150, PLeft = 50, POffsetX = 10, PColumns = 4;

    /// <summary>VB6 buttons 41-43; button n sets behaviour n - 40.</summary>
    public const int FirstBehaviourButton = 41, LastBehaviourButton = 43;

    /// <summary>The top-left of pet spell slot <paramref name="slot"/> (1-4).</summary>
    public static Point SpellPosition(GuiWindow area, int slot) =>
        new(area.X + PLeft + ((POffsetX + 32) * ((slot - 1) % PColumns)), area.Y + PTop);

    /// <summary>VB6 <c>IsPItem</c>: the pet spell slot under the point (only slots holding a spell, only while the pet lives), or 0.</summary>
    public static int SpellAt(GuiWindow area, ClientPet pet, int x, int y)
    {
        if (!pet.Alive)
        {
            return 0;
        }

        for (var i = 1; i <= MaxPetSpells; i++)
        {
            if (pet.Spells[i] is >= 1 and <= MaxSpells && ItemGrid.IconContains(SpellPosition(area, i), x, y))
            {
                return i;
            }
        }

        return 0;
    }

    /// <summary>VB6's bar width: <c>(value / 120) / (max / 120) * 120</c> (0 when the maximum is unknown, where VB6 divided by zero).</summary>
    public static int BarWidth(int value, int max) => max > 0 ? (int)(value / (double)max * 120) : 0;

    /// <summary>The chat line for a new behaviour (VB6 <c>Pets_MouseUp</c>).</summary>
    public static (string Text, ChatColor Color) BehaviourMessage(int behaviour) => behaviour switch
    {
        PetFeature.AttackOnSight => ("Your pet is now set to attack on sight.", ChatColor.BrightRed),
        PetFeature.Guard => ("Your pet is now set to guard you.", ChatColor.BrightBlue),
        _ => ("Your pet is now set to not attack.", ChatColor.White),
    };

    /// <summary>VB6 <c>DrawPetMenu</c>.</summary>
    public override void Draw()
    {
        var a = Area;
        WindowArt.Background(R, 6, a);
        CentredText("Pet", 5);
        if (State.Me?.Pet is not { Alive: true } pet)
        {
            CentredText("You do not currently have a pet.", 35);
            return;
        }

        CentredText(VbString.TrimToNull(pet.Name) + " - Level " + pet.Level, 30);
        R.RenderTexture(TextureSet.Character, pet.Sprite, a.X, a.Y + 40, 0, 0, 64, 64, 64, 64);
        CentredText("HP: " + pet.Health + " / " + pet.MaxHp, 46);
        DrawBar(a.Y + 60, 1, 0, pet.Health, pet.MaxHp);
        CentredText("MP: " + pet.Mana + " / " + pet.MaxMp, 74);
        DrawBar(a.Y + 88, 3, 2, pet.Mana, pet.MaxMp);
        R.RenderText("Release Pet", a.X + 10, a.Y + 10, VbColors.White);

        for (var i = 1; i <= MaxPetSpells; i++)
        {
            var at = SpellPosition(a, i);
            R.RenderTexture(TextureSet.Gui, 2, at.X, at.Y, 0, 0, 32, 32, 36, 36);
            if (pet.Spells[i] is >= 1 and <= MaxSpells)
            {
                R.RenderTexture(TextureSet.SpellIcon, State.Spells[pet.Spells[i]].Icon, at.X, at.Y, 0, 0, 32, 32, 32, 32);
            }
            else
            {
                R.RenderTexture(TextureSet.Gui, 2, at.X, at.Y, 0, 0, 32, 32, 32, 32, new Color(20, 20, 20));
            }
        }

        for (var i = FirstBehaviourButton; i <= LastBehaviourButton; i++)
        {
            var b = Layout.Buttons[i];
            var (x, y) = (a.X + b.X, a.Y + b.Y);
            R.RenderTexture(TextureSet.Gui, 2, x, y, 0, 0, 32, 32, 36, 36);

            // VB6 drew no hover picture; a pressed button is the normal one at alpha 200.
            var tint = b.State == GuiButton.Clicked ? Tooltips.Argb(200, 255, 255, 255) : (Color?)null;
            R.RenderTexture(TextureSet.Button, b.PicNum, x, y, 0, 0, b.Width, b.Height, b.Width, b.Height, tint);
        }
    }

    /// <summary>VB6 <c>DrawPetSpellDesc</c>: the hovered spell's description left of the panel.</summary>
    public override void DrawOverlay()
    {
        if (State.Me?.Pet is not { } pet)
        {
            return;
        }

        var slot = SpellAt(Area, pet, Mouse.X, Mouse.Y);
        if (slot > 0)
        {
            Tooltips.DrawSpellDesc(Hud, pet.Spells[slot], Area.X - Layout[GuiWindowId.Description].Width - 10, Area.Y);
        }
    }

    /// <summary>VB6 <c>Pets_MouseDown</c>: presses a behaviour button.</summary>
    public override void MouseDown(MouseButton button)
    {
        for (var i = FirstBehaviourButton; i <= LastBehaviourButton; i++)
        {
            var b = Layout.Buttons[i];
            if (b.Contains(Area.X + b.X, Area.Y + b.Y, Mouse.X, Mouse.Y))
            {
                b.State = GuiButton.Clicked;
            }
        }
    }

    /// <summary>VB6 <c>Pets_MouseUp</c>: a pressed behaviour button sets the pet's behaviour; "Release Pet" releases it.</summary>
    public override void MouseUp(MouseButton button)
    {
        if (State.Me?.Pet is not { Alive: true } pet)
        {
            return;
        }

        var a = Area;
        for (var i = FirstBehaviourButton; i <= LastBehaviourButton; i++)
        {
            var b = Layout.Buttons[i];
            var behaviour = i - 40;
            if (MouseOver(a.X + b.X, a.Y + b.Y, 32, 32) && b.State == GuiButton.Clicked && pet.AttackBehaviour != behaviour)
            {
                var (text, color) = BehaviourMessage(behaviour);
                Hud.AddText(text, color);
                Client.Pets.SendPetBehaviour(behaviour);
            }
        }

        if (Mouse.X >= a.X + 5 && Mouse.X <= a.X + 70 && Mouse.Y >= a.Y + 5 && Mouse.Y <= a.Y + 20)
        {
            Client.Pets.SendReleasePet();
        }
    }

    /// <summary>VB6 <c>Pets_DoubleClick</c>: the pet casts the spell.</summary>
    public override void DoubleClick()
    {
        if (State.Me?.Pet is { } pet && SpellAt(Area, pet, Mouse.X, Mouse.Y) is > 0 and var slot)
        {
            Client.Pets.CastPetSpell(slot);
        }
    }

    private void CentredText(string text, int offsetY) =>
        R.RenderText(text, Area.X + GuiLayout.VbLong((Area.Width / 2.0) - (R.TextWidth(text) / 2.0)), Area.Y + offsetY, VbColors.White);

    /// <summary>
    /// A pet bar from <c>Tex_Bars</c> (four rows): the empty row at x + 65, then the full row clipped to the value at
    /// x + 63, 120 wide and 12 high, as VB6 drew them.
    /// </summary>
    private void DrawBar(int y, int emptyRow, int fullRow, int value, int max)
    {
        var bars = R.Textures.Get(MiscTexture.Bars);
        if (bars is null)
        {
            return;
        }

        var rowHeight = bars.Height / 4f;
        R.RenderTexture(bars, Area.X + 65, y, 0, rowHeight * emptyRow, 120, 12, bars.Width, rowHeight);
        if (value > 0)
        {
            R.RenderTexture(bars, Area.X + 63, y, 0, rowHeight * fullRow, BarWidth(value, max), 12, bars.Width, rowHeight);
        }
    }
}
