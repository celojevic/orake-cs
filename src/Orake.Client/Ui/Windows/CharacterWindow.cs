using System.Globalization;
using Microsoft.Xna.Framework;
using Orake.Client.Graphics;
using Orake.Client.Input;
using Orake.Common.Game;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.Ui.Windows;

/// <summary>
/// The character panel (VB6 <c>DrawCharacter</c>, <c>DrawEquipment</c>, <c>DrawSkillTooltip</c>,
/// <c>DrawCharacterItemDesc</c>, <c>Character_MouseDown</c>/<c>MouseUp</c>/<c>DoubleClick</c>, its case in
/// <c>HandleMouseScroll</c>) with three pages (VB6 <c>PlayerInfo.CurrentWindow</c>): 0 skills, 1 stats, 2 equipment.
/// The arrows (buttons 23/24), the wheel and the cycle-page key turn the pages; a double click on worn equipment takes
/// it off.
/// </summary>
/// <remarks>
/// VB6's add-stat buttons (9-13) were never drawn or handled by this window (skills level by use), so there are none.
/// </remarks>
public sealed class CharacterWindow(Hud hud) : HudWindow(hud, GuiWindowId.Character), ICyclePages
{
    /// <summary>The pages (VB6 <c>PlayerInfo.CurrentWindow</c>).</summary>
    public const int SkillsPage = 0, StatsPage = 1, EquipmentPage = 2;

    /// <summary>The skills page's stats by column and row (VB6 <c>DrawCharacter</c> and <c>IsSkill</c>).</summary>
    public static readonly Stat[][] SkillColumns =
    [
        [Stat.Attack, Stat.Archery, Stat.Sorcery, Stat.Endurance],
        [Stat.Fishing, Stat.Cooking, Stat.Gathering, Stat.Alchemy],
        [Stat.Woodcutting, Stat.Crafting, Stat.Mining, Stat.Smithing],
        [Stat.Dungeon, Stat.Slayer],
    ];

    /// <summary>VB6 <c>PlayerInfo.CurrentWindow</c>.</summary>
    public int Page { get; set; }

    /// <summary>
    /// Where an equipment slot sits (VB6 <c>DrawEquipment</c>/<c>IsEqItem</c>: a grid of 40 pixels from (62, 45) with the
    /// cosmetics moved closer) and the GUI picture shown while it is empty.
    /// </summary>
    public static (Point Position, int EmptyPicture) EquipmentSlotLayout(GuiWindow area, EquipmentSlot slot)
    {
        var (top, left, empty) = slot switch
        {
            EquipmentSlot.Weapon => (1, -1, 9),
            EquipmentSlot.Armor => (1, 0, 10),
            EquipmentSlot.Helmet => (0, 0, 40),
            EquipmentSlot.Aura => (0, 1, 11),
            EquipmentSlot.Legs => (2, 0, 42),
            EquipmentSlot.Boots => (3, 0, 39),
            EquipmentSlot.Shield => (1, 1, 12),
            EquipmentSlot.Ring => (2, 1, 41),
            EquipmentSlot.Cosmetic => (0, 3, 40),
            EquipmentSlot.CostumeRing => (1, 3, 41),
            EquipmentSlot.CostumeArmor => (2, 3, 10),
            EquipmentSlot.CostumeLegs => (3, 3, 42),
            EquipmentSlot.CostumeRing2 => (1, 4, 41),
            EquipmentSlot.Necklace => (0, -1, 55),
            _ => (2, -1, 56), // gloves
        };

        var x = area.X + 62 + (40 * left);
        if (left > 2)
        {
            // less dead space between the equipment and the cosmetics; the cosmetic rings are centred
            x = top == 1 ? area.X + 41 + (40 * left) : area.X + 61 + (40 * left);
        }

        return (new Point(x, area.Y + 45 + (40 * top)), empty);
    }

    /// <summary>VB6 <c>IsEqItem</c>: the worn slot (holding an item) whose 32x32 picture is under the point, or 0.</summary>
    public static int EquipmentSlotAt(GuiWindow area, int x, int y, Func<EquipmentSlot, bool> worn)
    {
        for (var i = 1; i <= EquipmentCount; i++)
        {
            var slot = (EquipmentSlot)i;
            if (!worn(slot))
            {
                continue;
            }

            var p = EquipmentSlotLayout(area, slot).Position;
            if (x >= p.X && x <= p.X + InventoryWindow.PicSize && y >= p.Y && y <= p.Y + InventoryWindow.PicSize)
            {
                return i;
            }
        }

        return 0;
    }

    /// <summary>VB6 <c>IsSkill</c>: the skill whose 60x38 cell on the skills page is under the point, or 0.</summary>
    public static int SkillAt(GuiWindow area, int x, int y)
    {
        for (var i = 0; i < SkillColumns.Length; i++)
        {
            for (var j = 0; j < SkillColumns[i].Length; j++)
            {
                if (x >= area.X + 5 + (60 * i) && x <= area.X + 5 + (60 * (i + 1)) && y >= area.Y + 45 + (38 * j) && y <= area.Y + 45 + (38 * (j + 1)))
                {
                    return (int)SkillColumns[i][j];
                }
            }
        }

        return 0;
    }

    /// <summary>VB6 <c>GetStatName</c>.</summary>
    public static string StatName(int stat) => stat is >= 1 and <= StatCount ? ((Stat)stat).ToString() : string.Empty;

    /// <summary>VB6 <c>GetPlayerMaxStat</c>: 135 for the combat skills, 105 for endurance, 200 for the rest.</summary>
    public static int MaxStat(int stat) => stat switch
    {
        < 1 or > 15 => 0,
        (int)Stat.Attack or (int)Stat.Archery or (int)Stat.Sorcery => 135,
        (int)Stat.Endurance => 105,
        _ => 200,
    };

    /// <summary>
    /// The experience still needed for the next level. Experience rolls over on a level-up, so the server sends the
    /// experience within the level and the level's total; VB6 showed the total here, which never went down.
    /// </summary>
    public static string XpToNextLevelLine(int exp, int levelExp)
    {
        var left = Math.Max(0, levelExp - exp);
        return "XP TNL: " + (left == 0 ? "0" : FormatThousands(left));
    }

    /// <summary>VB6 <c>Round((100 / StatTNL) * StatExp)</c> (0 while the experience to the next level isn't known).</summary>
    public static int ProgressPercent(int exp, int toNextLevel) =>
        toNextLevel == 0 ? 0 : (int)Math.Round(100.0 / toNextLevel * exp, MidpointRounding.ToEven);

    /// <summary>VB6 <c>Format(n, "###,###")</c> (empty for 0).</summary>
    public static string FormatThousands(int n) => n.ToString("###,###", CultureInfo.InvariantCulture);

    /// <summary>Next page, wrapping (the cycle-page key, the right arrow and the wheel down).</summary>
    public void CyclePage() => Page = Page >= EquipmentPage ? SkillsPage : Page + 1;

    /// <summary>Previous page, wrapping (the left arrow and the wheel up).</summary>
    public void PreviousPage() => Page = Page <= SkillsPage ? EquipmentPage : Page - 1;

    /// <summary>VB6 <c>DrawCharacter</c> (and <c>DrawEquipment</c> on the equipment page).</summary>
    public override void Draw()
    {
        var (x, y, width, height) = (Area.X, Area.Y, Area.Width, Area.Height);
        R.RenderTexture(TextureSet.Gui, Page == SkillsPage ? 60 : 6, x, y, 0, 0, width, height, width, height);
        Centred("Character", y + 5, VbColors.White);
        switch (Page)
        {
            case SkillsPage:
                Centred("Skills", y + 28, VbColors.Yellow);
                DrawSkills();
                break;
            case StatsPage:
                Centred("Stats", y + 28, VbColors.Yellow);
                DrawStats();
                break;
            default:
                DrawEquipment();
                break;
        }

        foreach (var number in new[] { 23, 24 })
        {
            var button = Layout.Buttons[number];
            Hud.DrawButton(number, x + button.X, y + button.Y);
        }
    }

    /// <summary>VB6 <c>DrawSkillTooltip</c> (skills page) or <c>DrawCharacterItemDesc</c> (equipment page).</summary>
    public override void DrawOverlay()
    {
        if (Page == SkillsPage)
        {
            DrawSkillTooltip();
        }
        else if (Page == EquipmentPage)
        {
            var slot = EquipmentSlotAt(Area, Mouse.X, Mouse.Y, Worn);
            var itemNum = slot > 0 ? WornItem((EquipmentSlot)slot) : 0;
            if (State.Items.Item(itemNum) is { } item)
            {
                Tooltips.DrawItemDesc(Hud, itemNum, Area.X - Layout[GuiWindowId.Description].Width - 10, Area.Y, item.BindType > 0, State.Items.RandomEquipment[slot]);
            }
        }
    }

    /// <summary>VB6 <c>Character_MouseDown</c>: the wiki click on a skill, and pressing the page arrows.</summary>
    public override void MouseDown(MouseButton button)
    {
        var keys = Hud.Keys;
        if (Page == SkillsPage && KeyBindings.IsDown(Input, keys.WikiKey[1]) && KeyBindings.IsDown(Input, keys.WikiKey[2]))
        {
            var skill = SkillAt(Area, Mouse.X, Mouse.Y);
            if (skill > 0)
            {
                Hud.OpenUrl("https://orake.fandom.com/wiki/" + StatName(skill));
            }
        }

        foreach (var number in new[] { 23, 24 })
        {
            var b = Layout.Buttons[number];
            if (b.Contains(Area.X + b.X, Area.Y + b.Y, Mouse.X, Mouse.Y))
            {
                b.State = GuiButton.Clicked;
            }
        }
    }

    /// <summary>VB6 <c>Character_MouseUp</c>: a pressed arrow turns the page.</summary>
    public override void MouseUp(MouseButton button)
    {
        foreach (var number in new[] { 23, 24 })
        {
            var b = Layout.Buttons[number];
            if (!b.Contains(Area.X + b.X, Area.Y + b.Y, Mouse.X, Mouse.Y) || b.State != GuiButton.Clicked)
            {
                continue;
            }

            if (number == 23)
            {
                PreviousPage();
            }
            else
            {
                CyclePage();
            }

            Hud.PlaySound(Hud.SoundButtonClick);
        }
    }

    /// <summary>VB6 <c>Character_DoubleClick</c>: takes off the worn item (equipment page only).</summary>
    public override void DoubleClick()
    {
        if (Page != EquipmentPage)
        {
            return;
        }

        var slot = EquipmentSlotAt(Area, Mouse.X, Mouse.Y, Worn);
        if (slot > 0)
        {
            Client.Items.SendUnequip((EquipmentSlot)slot);
        }
    }

    /// <summary>VB6 <c>HandleMouseScroll</c>: the wheel turns the pages; the wheel goes on to the next window.</summary>
    public override bool MouseScroll(bool down)
    {
        if (down)
        {
            CyclePage();
        }
        else
        {
            PreviousPage();
        }

        return true;
    }

    private void Centred(string text, int y, int colour) =>
        R.RenderText(text, Area.X + (Area.Width / 2f) - (R.TextWidth(text) / 2f), y, colour);

    private int WornItem(EquipmentSlot slot) => State.MyIndex is >= 1 and <= MaxPlayers ? State.Items.EquipmentOf(State.MyIndex, slot) : 0;

    private bool Worn(EquipmentSlot slot) => WornItem(slot) is >= 1 and <= MaxItems;

    private int StatLevel(int stat) => State.Me is { } me && stat is >= 1 and <= StatCount ? me.Stats[stat] : 0;

    /// <summary>VB6 <c>DrawCharacter</c> page 0: level and progress of each skill, kills and the total level.</summary>
    private void DrawSkills()
    {
        var georgia = R.Fonts.Georgia;
        var combat = State.Combat;
        int dX = 0, dY = 0;
        for (var column = 0; column < SkillColumns.Length; column++)
        {
            dX = Area.X + 34 + (60 * column);
            dY = Area.Y + 45;
            foreach (var stat in SkillColumns[column])
            {
                var s = (int)stat;
                var text = StatLevel(s).ToString(CultureInfo.InvariantCulture) + "\r\n"
                    + ProgressPercent(combat.StatExp[s], combat.StatToNextLevel[s]).ToString(CultureInfo.InvariantCulture) + "%";
                R.RenderText(georgia, text, dX, dY, VbColors.White);
                dY += 38;
            }
        }

        dX -= 14;
        R.RenderText(georgia, "Kills: \r\n" + (State.Me?.KillCount ?? 0).ToString(CultureInfo.InvariantCulture), dX, dY, VbColors.White);
        dY += 38;
        R.RenderText(georgia, "Total: \r\n" + TotalLevel().ToString(CultureInfo.InvariantCulture), dX, dY, VbColors.White);
    }

    /// <summary>VB6 <c>GetPlayerTotalLevel</c>: every stat but kills.</summary>
    private int TotalLevel()
    {
        var total = 0;
        for (var s = 1; s <= StatCount; s++)
        {
            total += StatLevel(s);
        }

        return total - StatLevel((int)Stat.Kills);
    }

    /// <summary>VB6 <c>DrawCharacter</c> page 1: the <c>PlayerInfo</c> figures. VB6 capped the chances at 100 in the record; only the display is capped here.</summary>
    private void DrawStats()
    {
        var info = State.Combat.Info;
        (string Label, string Value, int Gap)[] rows =
        [
            ("Dmg (Physical):", Num(info.AttackDamage), 0),
            ("Dmg (Ranged):", Num(info.ArcheryDamage), 14),
            ("Def (Physical):", Num(info.PDef), 24),
            ("Def (Ranged):", Num(info.RDef), 14),
            ("Def (Magical):", Num(info.MDef), 14),
            ("Block Chance:", Percent(info.Block), 24),
            ("Crit Chance:", Percent(info.Crit), 14),
            ("Dodge Chance:", Percent(info.Dodge), 14),
            ("Parry Chance:", Percent(info.Parry), 14),
        ];

        var georgia = R.Fonts.Georgia;
        var middle = Area.X + (Area.Width / 2f);
        var dY = Area.Y + 45;
        foreach (var (label, value, gap) in rows)
        {
            dY += gap;
            R.RenderText(georgia, label, middle - R.TextWidth(label), dY, VbColors.White);
            R.RenderText(georgia, value, middle + 12, dY, VbColors.White);
        }

        static string Num(int n) => n.ToString(CultureInfo.InvariantCulture);
        static string Percent(int n) => Math.Min(n, 100).ToString(CultureInfo.InvariantCulture) + "%";
    }

    /// <summary>VB6 <c>DrawEquipment</c>.</summary>
    private void DrawEquipment()
    {
        var (x, y, width) = (Area.X, Area.Y, Area.Width);
        R.RenderText("Equipment", x + (width / 2f) - (R.TextWidth("Equipment") / 2f) - 46, y + 28, VbColors.Yellow);
        R.RenderText("Cosmetics", x + (width / 2f) - (R.TextWidth("Cosmetics") / 2f) + 70, y + 28, VbColors.Yellow);
        for (var i = 1; i <= EquipmentCount; i++)
        {
            var slot = (EquipmentSlot)i;
            var (p, empty) = EquipmentSlotLayout(Area, slot);
            R.RenderTexture(TextureSet.Gui, 2, p.X - 2, p.Y - 2, 0, 0, 36, 36, 36, 36);
            if (State.Items.Item(WornItem(slot)) is { } item)
            {
                if (item.Pic > 0)
                {
                    R.RenderTexture(TextureSet.Item, item.Pic, p.X, p.Y, 0, 0, 32, 32, 32, 32, Tooltips.ItemTint(item));
                }
            }
            else
            {
                R.RenderTexture(TextureSet.Gui, empty, p.X, p.Y, 0, 0, 32, 32, 32, 32);
            }
        }
    }

    /// <summary>VB6 <c>DrawSkillTooltip</c>: the hovered skill's name, equipment bonus, experience and maximum level beside the mouse.</summary>
    private void DrawSkillTooltip()
    {
        var skill = SkillAt(Area, Mouse.X, Mouse.Y);
        if (skill == 0)
        {
            return;
        }

        var combat = State.Combat;
        string[] lines =
        [
            StatName(skill),
            "Bonus: +" + (State.Me?.EquipmentStats[skill] ?? 0).ToString(CultureInfo.InvariantCulture),
            "Current XP: " + FormatThousands(combat.StatExp[skill]),
            XpToNextLevelLine(combat.StatExp[skill], combat.StatToNextLevel[skill]),
            "Max Level: " + MaxStat(skill).ToString(CultureInfo.InvariantCulture),
        ];
        var maxLength = lines.Max(R.TextWidth);

        var (x, y) = (20, 20);
        if (x + Mouse.X + maxLength + 32 > Layout.ScreenWidth)
        {
            x = x - maxLength - 36;
        }

        if (y + Mouse.Y + 76 + 32 > Layout.ScreenHeight)
        {
            y = y - 76 - 16;
        }

        R.Fill(new Rectangle(Mouse.X + x - 2, Mouse.Y + y - 2, maxLength + 8 + 4, (12 * 5) + 4 + 4), Color.White);
        R.Fill(new Rectangle(Mouse.X + x, Mouse.Y + y, maxLength + 8, (12 * 5) + 4), Color.Black);
        x += 4;
        y += 1;
        for (var i = 0; i < lines.Length; i++)
        {
            R.RenderText(lines[i], Mouse.X + x, Mouse.Y + y + (i * 12), i == 0 ? VbColors.Yellow : VbColors.White);
        }
    }
}
