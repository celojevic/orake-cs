using System.Globalization;
using Microsoft.Xna.Framework;
using Orake.Client.Graphics;
using Orake.Common.Game;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.Ui;

/// <summary>
/// The item and spell description boxes every window shows on hover (VB6 <c>DrawItemDesc</c>, <c>DrawSpellDesc</c>,
/// with <c>ConvertCurrency</c> and the item colour tint). Call them from <see cref="HudWindow.DrawOverlay"/>.
/// </summary>
public static class Tooltips
{
    /// <summary>VB6 <c>NotedTransparency</c>: extra transparency of a noted item's icon.</summary>
    public const int NotedTransparency = 45;

    /// <summary>The colour an item icon is drawn with: VB6 <c>D3DColorARGB(255 - a, 255 - r, 255 - g, 255 - b)</c> (premultiplied).</summary>
    public static Color ItemTint(ItemDefinition item, int extraTransparency = 0) =>
        Argb(255 - item.A - extraTransparency, 255 - item.R, 255 - item.G, 255 - item.B);

    /// <summary>VB6 <c>D3DColorARGB</c> for the alpha-blended (premultiplied) batch; components are clamped to 0-255.</summary>
    public static Color Argb(int a, int r, int g, int b) =>
        new Color(Math.Clamp(r, 0, 255), Math.Clamp(g, 0, 255), Math.Clamp(b, 0, 255)) * (Math.Clamp(a, 0, 255) / 255f);

    /// <summary>
    /// Draws an item icon the VB6 way (<c>DrawHotbar</c>, <c>DrawInventory</c>...): a noted stackable item is drawn
    /// smaller on the note picture. <paramref name="size"/> is the destination size (32 in slots, 64 in descriptions).
    /// </summary>
    public static void DrawItemIcon(Renderer r, ItemDefinition item, int x, int y, int size = 32)
    {
        if (item.Pic <= 0)
        {
            return;
        }

        if (item.Noted != 0 && item.Stackable != 0)
        {
            var inset = size / 8;
            r.RenderTexture(MiscTexture.Note, x, y, 0, 0, size, size, 32, 32);
            r.RenderTexture(TextureSet.Item, item.Pic, x + inset, y + inset, 0, 0, size - (inset * 2), size - (inset * 2), 32, 32, ItemTint(item, NotedTransparency));
        }
        else
        {
            r.RenderTexture(TextureSet.Item, item.Pic, x, y, 0, 0, size, size, 32, 32, ItemTint(item));
        }
    }

    /// <summary>VB6 <c>ConvertCurrency</c>: 10000 and up as k, m, b.</summary>
    public static string ConvertCurrency(int amount) => amount switch
    {
        < 10000 => amount.ToString(CultureInfo.InvariantCulture),
        <= 999_999 => (amount / 1000).ToString(CultureInfo.InvariantCulture) + "k",
        <= 999_999_999 => (amount / 1_000_000).ToString(CultureInfo.InvariantCulture) + "m",
        _ => (amount / 1_000_000_000).ToString(CultureInfo.InvariantCulture) + "b",
    };

    /// <summary>
    /// VB6 <c>DrawItemDesc</c>: GUI 8 with the icon, name (coloured by rarity), level requirement, type, value and
    /// stats. <paramref name="random"/> is the random-roll record of the item being described (VB6 picked it from
    /// <c>invSlot</c> and <c>WindowType</c>: <c>RandInv</c>, <c>RandEq</c>, <c>Bank.ItemRand</c>, <c>Auction().ItemRand</c>);
    /// pass null for a plain item.
    /// </summary>
    public static void DrawItemDesc(Hud hud, int itemNum, int x, int y, bool soulBound = false, RandomItemStats? random = null)
    {
        var state = hud.Context.State;
        if (state.Items.Item(itemNum) is not { } item)
        {
            return;
        }

        var r = hud.Context.Renderer;
        var description = item.Description.Trim().TrimEnd('\0');
        var height = description.Length > 0 ? 245 : 126;
        r.RenderTexture(TextureSet.Gui, 8, x, y, 0, 0, 190, height, 190, height);
        DrawItemIcon(r, item, x + 16, y + 27, 64);
        if (description.Length > 0)
        {
            r.RenderText(ChatBuffer.WordWrap(description, 190 - 20, r.TextWidth), x + 10, y + 141, VbColors.White);
        }

        var useRandom = item.Random != 0 && random is not null;
        var rarity = useRandom ? random!.Rarity : item.Rarity;
        var colour = rarity switch
        {
            1 => VbColors.Grey,
            3 => VbColors.Green,
            4 => VbColors.Yellow,
            5 => VbColors.Magenta,
            _ => VbColors.White,
        };

        var name = soulBound ? "(U) " + item.Name.Trim()
            : useRandom ? random!.Prefix.Trim() + " " + item.Name.Trim() + " " + random.Suffix.Trim()
            : item.Name.Trim();
        r.RenderText(name, x + 95 - (r.TextWidth(name) / 2), y + 6, colour);

        if (item.LevelReq > 0)
        {
            var met = (state.Me?.Level ?? 0) >= item.LevelReq ? VbColors.Green : VbColors.BrightRed;
            var level = item.LevelReq.ToString(CultureInfo.InvariantCulture);
            r.RenderText("Combat Level", x + 50 - (r.TextWidth("Combat Level") / 2), y + 100, met);
            r.RenderText(level, x + 50 - (r.TextWidth(level) / 2), y + 114, met);
        }

        y += 24;
        void Line(string text, int colour = VbColors.White, bool advance = true)
        {
            if (advance)
            {
                y += 12;
            }

            r.RenderText(text, x + 141 - (r.TextWidth(text) / 2), y, colour);
        }

        Line(ItemTypeName((ItemType)item.Type), advance: false);
        if (item.BindType is 1 or 2)
        {
            Line("Untradeable");
        }

        Line("Value: " + ConvertCurrency(item.Price));
        switch ((ItemType)item.Type)
        {
            case ItemType.Weapon or ItemType.Armor or ItemType.Helmet or ItemType.Aura or ItemType.Legs or ItemType.Boots
                or ItemType.Shield or ItemType.Ring or ItemType.Necklace or ItemType.Gloves:
                if (item.Type == (byte)ItemType.Weapon)
                {
                    y += 12;
                    if (item.WeaponType == (byte)WeaponType.Magic)
                    {
                        if (item.CastSpell is >= 1 and <= MaxSpells)
                        {
                            Line("Spell Dmg: " + state.Spells[item.CastSpell].Vital, advance: false);
                        }
                    }
                    else
                    {
                        Line("Damage: " + (useRandom ? random!.Damage : item.Data2), advance: false);
                    }

                    var speed = (useRandom ? random!.Speed : item.Speed) / 1000.0;
                    Line("Speed: " + speed.ToString(CultureInfo.InvariantCulture) + "s");
                }
                else
                {
                    if (item.PDef > 0)
                    {
                        Line("PDef: " + item.PDef);
                    }

                    if (item.MDef > 0)
                    {
                        Line("MDef: " + item.MDef);
                    }

                    if (item.RDef > 0)
                    {
                        Line("RDef: " + item.RDef);
                    }
                }

                // Stat bonuses. VB6 named stats 1-12 for random items and 1-9 otherwise, keeping the last name for
                // the rest; kept.
                var prefix = string.Empty;
                var names = useRandom ? RandomStatPrefixes : PlainStatPrefixes;
                for (var n = 1; n <= StatCount; n++)
                {
                    var value = useRandom ? random!.Stats[n] : item.AddStat[n];
                    if (value <= 0)
                    {
                        continue;
                    }

                    if (n < names.Length)
                    {
                        prefix = names[n];
                    }

                    Line(prefix + value);
                }

                if (!useRandom && item.Bloodtinge > 0)
                {
                    y += 12;
                    if (item.Type == (byte)ItemType.Weapon)
                    {
                        if (item.WeaponType == (byte)WeaponType.Magic)
                        {
                            Line("Manatinged", VbColors.Blue, advance: false);
                        }
                    }
                    else
                    {
                        Line("Bloodtinged", VbColors.Red, advance: false);
                    }
                }

                break;
            case ItemType.Consume:
                if (item.CastSpell > 0)
                {
                    Line("Casts Spell");
                }

                if (item.AddHp > 0)
                {
                    Line("+" + item.AddHp + " HP");
                }

                if (item.AddMp > 0)
                {
                    Line("+" + item.AddMp + " MP");
                }

                if (item.AddExp > 0)
                {
                    Line("+" + item.AddExp + " EXP");
                }

                break;
        }
    }

    /// <summary>
    /// VB6 <c>DrawSpellDesc</c>: GUI 28 with the icon, name, rank progress (for one of our spells), type and figures.
    /// <paramref name="spellSlot"/> is our spell book slot (0 when not ours); <paramref name="fromHotbar"/> finds it.
    /// Nothing is drawn while a spell is being dragged.
    /// </summary>
    public static void DrawSpellDesc(Hud hud, int spellNum, int x, int y, int spellSlot = 0, bool fromHotbar = false)
    {
        if (hud.DragSpell > 0 || spellNum is < 1 or > MaxSpells)
        {
            return;
        }

        var state = hud.Context.State;
        var r = hud.Context.Renderer;
        var spell = state.Spells[spellNum];
        var description = spell.Description.Trim().TrimEnd('\0');
        var height = description.Length > 0 ? 210 : 126;
        r.RenderTexture(TextureSet.Gui, 28, x, y, 0, 0, 190, height, 190, height);
        if (spell.Icon > 0)
        {
            r.RenderTexture(TextureSet.SpellIcon, spell.Icon, x + 16, y + 27, 0, 0, 64, 64, 32, 32);
        }

        if (description.Length > 0)
        {
            r.RenderText(ChatBuffer.WordWrap(description, 190 - 20, r.TextWidth), x + 10, y + 128, VbColors.White);
        }

        var name = spell.Name.Trim();
        r.RenderText(name, x + 95 - (r.TextWidth(name) / 2), y + 6, VbColors.White);
        if (fromHotbar)
        {
            for (var i = 1; i <= MaxPlayerSpells; i++)
            {
                if (state.Combat.PlayerSpells[i].Spell == spellNum)
                {
                    spellSlot = i;
                }
            }
        }

        if (spellSlot is >= 1 and <= MaxPlayerSpells)
        {
            var uses = state.Combat.PlayerSpells[spellSlot].Uses;
            var hasNext = spell.NextRank is >= 1 and <= MaxSpells;
            var barWidth = hasNext && spell.NextUses > 0 ? (int)Math.Round(uses / (double)spell.NextUses * 78, MidpointRounding.ToEven) : 78;
            r.RenderTexture(TextureSet.Gui, 29, x + 9, y + 99, 0, 0, barWidth, 16, barWidth, 16);
            if (hasNext)
            {
                if (uses == spell.NextUses)
                {
                    var levelReq = state.Spells[spell.NextRank].LevelReq;
                    if ((state.Me?.Level ?? 0) < levelReq)
                    {
                        var text = $"Lvl {levelReq} req.";
                        r.RenderText(text, x + 48 - (r.TextWidth(text) / 2), y + 99, VbColors.BrightRed);
                    }
                }
                else
                {
                    var text = $"Uses: {uses}/{spell.NextUses}";
                    r.RenderText(text, x + 48 - (r.TextWidth(text) / 2), y + 99, VbColors.White);
                }
            }
            else
            {
                r.RenderText("Max Rank", x + 48 - (r.TextWidth("Max Rank") / 2), y + 99, VbColors.Grey);
            }
        }

        y += 22;
        void Line(string text, bool advance = true)
        {
            if (advance)
            {
                y += 12;
            }

            r.RenderText(text, x + 141 - (r.TextWidth(text) / 2), y, VbColors.White);
        }

        var typeName = spell.Type switch
        {
            (byte)SpellType.DamageHp => "Damage HP",
            (byte)SpellType.DamageMp => "Damage MP",
            (byte)SpellType.HealHp => "Heal HP",
            (byte)SpellType.HealMp => "Heal MP",
            (byte)SpellType.Warp => "Warp",
            (byte)SpellType.Buff => spell.Sprite > 0 ? "ShapeShift" : "Buff/DeBuff",
            (byte)SpellType.Pet => "Pet",
            (byte)SpellType.Alchemy => "Alchemy",
            (byte)SpellType.Counter => "Counter",
            9 => "Ambush", // VB6 SPELL_TYPE_WARPTOTARGET
            _ => string.Empty,
        };
        Line(typeName, advance: false);

        void Costs(bool castTimeAlways)
        {
            if (castTimeAlways || spell.CastTime > 0)
            {
                Line($"Cast Time: {spell.CastTime}s");
            }

            Line("Cooldown: ");
            Line($"{spell.CooldownTime}s");
        }

        switch ((SpellType)spell.Type)
        {
            case SpellType.Buff:
                Line($"Duration: {spell.Duration}s");
                if (spell.Sprite == 0)
                {
                    Line($"{BuffName(spell.BuffType)}: {spell.Vital}");
                }

                if (spell.MpCost > 0)
                {
                    Line($"Cost: {spell.MpCost} MP");
                }

                Costs(false);
                if (spell.AoE > 0)
                {
                    Line($"AoE: {spell.AoE}");
                }

                break;
            case SpellType.DamageHp or SpellType.DamageMp or SpellType.HealHp or SpellType.HealMp or SpellType.Counter:
                if (spell.Type == (byte)SpellType.Counter)
                {
                    Line($"{spell.Vital}% Damage");
                    Line("Reflected");
                }
                else
                {
                    Line($"Vital: {spell.Vital}");
                }

                Line($"Cost: {spell.MpCost} MP");
                Costs(false);
                if (spell.AoE > 0)
                {
                    Line($"AoE: {spell.AoE}");
                }

                if (spell.StunDuration > 0)
                {
                    Line($"Stun: {spell.StunDuration}s");
                }

                if (spell.Duration > 0 && spell.Interval > 0)
                {
                    Line($"DoT: {(spell.Duration / (double)spell.Interval).ToString(CultureInfo.InvariantCulture)} ticks");
                }

                break;
            case SpellType.Alchemy:
                Line($"Cost: {spell.MpCost} MP");
                Line($"Returns {spell.Vital}%");
                Line("of Item Value");
                break;
            case SpellType.Warp:
                Line($"Cost: {spell.MpCost} MP");
                Costs(true);
                break;
        }
    }

    /// <summary>VB6 <c>DrawItemDesc</c>'s type names.</summary>
    public static string ItemTypeName(ItemType type) => type switch
    {
        ItemType.None => "No type",
        ItemType.Aura => "Cape",
        ItemType.Consume => "Consumable",
        ItemType.PetStats => "Pet Equip",
        ItemType.Ctf => "CTF",
        ItemType.Cosmetic => "Cosm. Helm",
        ItemType.ChangeName => "Name Change",
        ItemType.CostumeRing => "Cosm. Ring",
        ItemType.CostumeArmor => "Cosm. Armor",
        ItemType.CostumeLegs => "Cosm. Legs",
        ItemType.CostumeRing2 => "Cosm. Ring 2",
        _ => type.ToString(),
    };

    /// <summary>VB6 <c>DrawSpellDesc</c>'s buff names (0 None, 1 "+ HP" ... 20 "- MDef").</summary>
    public static string BuffName(byte buffType)
    {
        string[] names = ["None", "HP", "MP", "Att", "Arch", "Sorc", "End", "Dmg", "PDef", "RDef", "MDef"];
        return buffType switch
        {
            0 => "None",
            <= 10 => "+ " + names[buffType],
            <= 20 => "- " + names[buffType - 10],
            _ => string.Empty,
        };
    }

    private static readonly string[] RandomStatPrefixes =
        ["", "+ Att: ", "+ Arch: ", "+ End: ", "+ Sorc: ", "+ WC: ", "+ Mine: ", "+ Fish: ", "+ Craft: ", "+ Alch: ", "+ Cook: ", "+ Smith: ", "+ Gath: "];

    private static readonly string[] PlainStatPrefixes =
        ["", "+ Att: ", "+ Arch: ", "+ End: ", "+ Sorc: ", "+ Wc: ", "+ Mine: ", "+ Fish: ", "+ Craft: ", "+ Alch: "];
}
