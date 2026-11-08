using System.Globalization;
using Microsoft.Xna.Framework;
using Orake.Client.Graphics;
using Orake.Client.Input;
using Orake.Client.Core.Features;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.Ui.Windows;

/// <summary>
/// The hotbar (VB6 <c>DrawHotbar</c>, <c>Hotbar_MouseDown</c>/<c>MouseUp</c>/<c>DoubleClick</c>, <c>DrawHotbarSpellDesc</c>):
/// twelve slots top right holding an item or a spell, with the key that uses each.
/// </summary>
public sealed class HotbarWindow(Hud hud) : HudWindow(hud, GuiWindowId.Hotbar)
{
    /// <summary>VB6 <c>DrawHotbar</c>.</summary>
    public override void Draw()
    {
        var state = State;
        var y = Area.Y;
        var height = Area.Height;
        for (var i = 1; i <= MaxHotbar; i++)
        {
            const int width = 36;
            var x = Layout.HotbarSlotX(i);
            R.RenderTexture(TextureSet.Gui, 2, x, y, 0, 0, width, height, width, height);
            var entry = state.Combat.Hotbar[i];
            switch (entry.SlotType)
            {
                case SpellFeature.HotbarItem:
                    if (state.Items.Item(entry.Slot) is { } item && item.Name.Trim().Length > 0)
                    {
                        Tooltips.DrawItemIcon(R, item, x + 2, y + 2);
                    }

                    break;
                case SpellFeature.HotbarSpell:
                    if (entry.Slot is >= 1 and <= MaxSpells && state.Spells[entry.Slot] is { } spell && spell.Name.Trim().Length > 0 && spell.Icon > 0)
                    {
                        R.RenderTexture(TextureSet.SpellIcon, spell.Icon, x + 2, y + 2, 0, 0, 32, 32, 32, 32);
                        var slot = OwnedSlot(entry.Slot);
                        if (slot > 0 && state.Combat.IsCoolingDown(slot))
                        {
                            R.RenderTexture(TextureSet.SpellIcon, spell.Icon, x + 2, y + 2, 0, 0, 32, 32, 32, 32, new Color(100, 100, 100));
                            R.RenderText(CooldownSeconds(slot).ToString(CultureInfo.InvariantCulture), x + 14, y + 12, VbColors.Red);
                        }
                    }

                    break;
            }

            R.RenderText(KeyBindings.ToDisplay(Hud.Keys.HotbarKey[i]), x + 4, y + 20, VbColors.White);
        }
    }

    /// <summary>
    /// VB6 <c>DrawHotbarSpellDesc</c>: the description of the hovered slot's item or spell, under the hotbar.
    /// (VB6 passed the hotbar slot as the item's "soul bound" flag, so hotbar items read "(U) name"; not kept.)
    /// </summary>
    public override void DrawOverlay()
    {
        var slot = Layout.HotbarSlotAt(Mouse.X, Mouse.Y);
        if (slot == 0)
        {
            return;
        }

        var entry = State.Combat.Hotbar[slot];
        var (x, y) = (Area.X, Area.Y + Area.Height + 10);
        if (entry.SlotType == SpellFeature.HotbarItem && State.Items.Item(entry.Slot) is { } item && item.Name.Trim().Length > 0)
        {
            Tooltips.DrawItemDesc(Hud, entry.Slot, x, y);
        }
        else if (entry.SlotType == SpellFeature.HotbarSpell && entry.Slot is >= 1 and <= MaxSpells && State.Spells[entry.Slot].Name.Trim().Length > 0)
        {
            Tooltips.DrawSpellDesc(Hud, entry.Slot, x, y, fromHotbar: true);
        }
    }

    /// <summary>VB6 <c>Hotbar_MouseDown</c>: a right click clears the slot.</summary>
    public override void MouseDown(MouseButton button)
    {
        if (button != MouseButton.Right)
        {
            return;
        }

        var slot = Layout.HotbarSlotAt(Mouse.X, Mouse.Y);
        if (slot > 0)
        {
            Client.Spells.SendHotbarChange(0, 0, slot);
        }
    }

    /// <summary>VB6 <c>Hotbar_MouseUp</c>: dropping a dragged inventory item or spell puts it on the slot.</summary>
    public override void MouseUp(MouseButton button)
    {
        var slot = Layout.HotbarSlotAt(Mouse.X, Mouse.Y);
        if (slot == 0)
        {
            return;
        }

        if (Hud.DragInvSlot > 0)
        {
            Client.Spells.SendHotbarChange(SpellFeature.HotbarItem, Hud.DragInvSlot, slot);
            Hud.DragInvSlot = 0;
            return;
        }

        if (Hud.DragSpell > 0)
        {
            Client.Spells.SendHotbarChange(SpellFeature.HotbarSpell, Hud.DragSpell, slot);
            Hud.DragSpell = 0;
        }
    }

    /// <summary>VB6 <c>Hotbar_DoubleClick</c>: uses the slot (not while a market text field has the keyboard).</summary>
    public override void DoubleClick()
    {
        var slot = Layout.HotbarSlotAt(Mouse.X, Mouse.Y);
        if (slot > 0 && !Hud.TextFieldFocused)
        {
            Hud.World.UseHotbar(slot);
        }
    }

    /// <summary>Our spell book slot holding a spell number, or 0.</summary>
    private int OwnedSlot(int spellNum)
    {
        for (var t = 1; t <= MaxPlayerSpells; t++)
        {
            if (State.Combat.PlayerSpells[t].Spell == spellNum)
            {
                return t;
            }
        }

        return 0;
    }

    /// <summary>
    /// VB6 <c>SpellCoolDown(slot)</c>: the seconds left, counted down once a second from the spell's cooldown time.
    /// Worked out from when the cooldown started rather than kept as a separate counter.
    /// </summary>
    private int CooldownSeconds(int slot)
    {
        var spell = Client.Spells.SpellOf(slot);
        var elapsed = (Environment.TickCount64 - State.Combat.SpellCooldownStarted[slot]) / 1000;
        return (int)Math.Max(0, (spell?.CooldownTime ?? 0) - elapsed);
    }
}
