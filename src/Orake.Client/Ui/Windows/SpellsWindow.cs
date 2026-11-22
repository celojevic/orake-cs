using System.Globalization;
using Microsoft.Xna.Framework;
using Orake.Client.Graphics;
using Orake.Client.Input;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.Ui.Windows;

/// <summary>
/// The spell book (VB6 <c>DrawSkills</c>, <c>Spells_MouseDown</c>/<c>MouseUp</c>/<c>DoubleClick</c>,
/// <c>DrawDragSpell</c>, <c>DrawPlayerSpellDesc</c>): two pages of 35 spells (VB6 <c>Spellbook.CurrentWindow</c>,
/// turned by the cycle-page key). A double click casts; spells are dragged to other slots or the hotbar; a right click
/// asks to forget the spell.
/// </summary>
public sealed class SpellsWindow(Hud hud) : HudWindow(hud, GuiWindowId.Spells), ICyclePages
{
    /// <summary>VB6 <c>SpellTop</c>, <c>SpellLeft</c>, <c>SpellOffsetY</c>, <c>SpellOffsetX</c>, <c>SpellColumns</c>.</summary>
    public const int SpellTop = 26, SpellLeft = 5, SpellOffsetY = 3, SpellOffsetX = 3, SpellColumns = 7;

    /// <summary>Spells per page (VB6 drew 1-35, then 36-<c>MAX_PLAYER_SPELLS</c>).</summary>
    public const int PageSize = 35;

    /// <summary>VB6 <c>Spellbook.CurrentWindow</c>: 0 or 1.</summary>
    public int Page { get; set; }

    /// <summary>The first spell slot of a page.</summary>
    public static int FirstSlot(int page) => page == 0 ? 1 : PageSize + 1;

    /// <summary>The last spell slot of a page.</summary>
    public static int LastSlot(int page) => page == 0 ? PageSize : MaxPlayerSpells;

    /// <summary>The top-left corner of a spell slot on its page, in a window at (<paramref name="left"/>, <paramref name="top"/>).</summary>
    public static Point SlotPosition(int left, int top, int slot)
    {
        var index = (slot - 1) % PageSize;
        return new Point(left + SpellLeft + ((SpellOffsetX + 32) * (index % SpellColumns)), top + SpellTop + ((SpellOffsetY + 32) * (index / SpellColumns)));
    }

    /// <summary>
    /// VB6 <c>IsPlayerSpell</c>: the slot on the page under the point, or 0. VB6's empty-slot test
    /// (<c>spell &lt;= 0 And spell &gt; MAX_PLAYER_SPELLS</c>) could never be true, so empty slots count as well; kept.
    /// </summary>
    public static int SlotAt(GuiWindow area, int page, int x, int y)
    {
        for (var i = FirstSlot(page); i <= LastSlot(page); i++)
        {
            var p = SlotPosition(area.X, area.Y, i);
            if (x >= p.X && x <= p.X + InventoryWindow.PicSize && y >= p.Y && y <= p.Y + InventoryWindow.PicSize)
            {
                return i;
            }
        }

        return 0;
    }

    /// <summary>VB6 <c>IsPlayerSpell(GlobalX, GlobalY)</c>.</summary>
    public int SlotUnderMouse() => SlotAt(Area, Page, Mouse.X, Mouse.Y);

    /// <summary>The cycle-page key: VB6 <c>HandleKeyUp</c> flipped <c>Spellbook.CurrentWindow</c> between 0 and 1.</summary>
    public void CyclePage() => Page = Page == 0 ? 1 : 0;

    /// <summary>VB6 <c>DrawSkills</c>.</summary>
    public override void Draw()
    {
        var (x, y, width, height) = (Area.X, Area.Y, Area.Width, Area.Height);
        R.RenderTexture(TextureSet.Gui, 57, x, y, 0, 0, width, height, width, height);
        R.RenderText("Spells", x + (width / 2f) - (R.TextWidth("Spells") / 2f), y + 5, VbColors.White);
        R.RenderText("Press 'X'", x - 84 + (width / 2f) - (R.TextWidth("Press 'X'") / 2f), y + 11, VbColors.Yellow);

        var combat = State.Combat;
        for (var i = FirstSlot(Page); i <= LastSlot(Page); i++)
        {
            var spellNum = combat.PlayerSpells[i].Spell;
            if (Hud.DragSpell == i || spellNum is < 1 or > MaxSpells || State.Spells[spellNum].Icon <= 0)
            {
                continue;
            }

            var icon = State.Spells[spellNum].Icon;
            var p = SlotPosition(x, y, i);
            if (combat.IsCoolingDown(i))
            {
                R.RenderTexture(TextureSet.SpellIcon, icon, p.X, p.Y, 0, 0, 32, 32, 32, 32, new Color(100, 100, 100));
                R.RenderText(CooldownSeconds(i).ToString(CultureInfo.InvariantCulture), p.X + 14, p.Y + 12, VbColors.Red);
            }
            else
            {
                R.RenderTexture(TextureSet.SpellIcon, icon, p.X, p.Y, 0, 0, 32, 32, 32, 32);
            }
        }
    }

    /// <summary>VB6 <c>DrawDragSpell</c> and <c>DrawPlayerSpellDesc</c>.</summary>
    public override void DrawOverlay()
    {
        var combat = State.Combat;
        if (Hud.DragSpell > 0)
        {
            var dragged = combat.PlayerSpells[Hud.DragSpell].Spell;
            if (dragged is >= 1 and <= MaxSpells && State.Spells[dragged].Icon > 0)
            {
                R.RenderTexture(TextureSet.SpellIcon, State.Spells[dragged].Icon, Mouse.X - 16, Mouse.Y - 16, 0, 0, 32, 32, 32, 32);
            }

            return;
        }

        var slot = SlotUnderMouse();
        if (slot > 0 && combat.PlayerSpells[slot].Spell > 0)
        {
            Tooltips.DrawSpellDesc(Hud, combat.PlayerSpells[slot].Spell, Area.X - Layout[GuiWindowId.Description].Width - 10, Area.Y, slot);
        }
    }

    /// <summary>VB6 <c>Spells_MouseDown</c>: drag with the left button (or open the wiki with the wiki keys); forget with the right.</summary>
    public override void MouseDown(MouseButton button)
    {
        var slot = SlotUnderMouse();
        if (slot == 0)
        {
            return;
        }

        var spellNum = State.Combat.PlayerSpells[slot].Spell;
        if (button == MouseButton.Left)
        {
            var keys = Hud.Keys;
            if (KeyBindings.IsDown(Input, keys.WikiKey[1]) && KeyBindings.IsDown(Input, keys.WikiKey[2]))
            {
                if (spellNum is >= 1 and <= MaxSpells)
                {
                    Hud.OpenUrl("https://orake.fandom.com/wiki/" + State.Spells[spellNum].Name.Trim());
                }

                return;
            }

            Hud.DragSpell = slot;
        }
        else if (button == MouseButton.Right && spellNum is >= 1 and <= MaxSpells)
        {
            Hud.Window<DialogueWindow>()?.Show(
                "Forget Spell", $"Are you sure you want to forget how to cast {State.Spells[spellNum].Name.Trim()}?", DialogueType.Forget, true, slot);
        }
    }

    /// <summary>VB6 <c>Spells_MouseUp</c>: a dragged spell dropped on another slot swaps with it.</summary>
    public override void MouseUp(MouseButton button)
    {
        if (Hud.DragSpell == 0)
        {
            return;
        }

        var target = SlotUnderMouse();
        if (target == 0 || target == Hud.DragSpell)
        {
            // VB6 skipped the swap on its own slot so a double click doesn't say "cannot swap spells".
            return;
        }

        Client.Spells.SendChangeSpellSlots(Hud.DragSpell, target);
        Hud.DragSpell = 0;
    }

    /// <summary>VB6 <c>Spells_DoubleClick</c>: casts the spell.</summary>
    public override void DoubleClick()
    {
        var slot = SlotUnderMouse();
        if (slot > 0)
        {
            Client.Spells.CastSpell(slot);
        }
    }

    /// <summary>VB6 <c>SpellCoolDown(slot)</c>: the seconds left of the cooldown.</summary>
    private int CooldownSeconds(int slot)
    {
        var spell = Client.Spells.SpellOf(slot);
        var elapsed = (Environment.TickCount64 - State.Combat.SpellCooldownStarted[slot]) / 1000;
        return (int)Math.Max(0, (spell?.CooldownTime ?? 0) - elapsed);
    }
}
