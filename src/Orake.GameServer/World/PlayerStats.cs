using Microsoft.Extensions.Options;
using Orake.Common.Game;
using Orake.GameServer.Content;
using Orake.GameServer.Networking;

namespace Orake.GameServer.World;

/// <summary>
/// Player stat formulas from the VB6 modPlayer/modCombat (GetPlayerStat, GetPlayerMaxVital, GetPlayerDamage ...).
/// VB6 assigns Double results to Long with banker's rounding; <see cref="CLng"/> reproduces that.
/// </summary>
public sealed class PlayerStats
{
    private const int BloodyGlovesItem = 1608;

    private readonly GameContent _content;
    private readonly bool _pvp;

    public PlayerStats(GameContent content, IOptions<GameServerOptions> options)
    {
        _content = content;
        _pvp = options.Value.PvP;
    }

    /// <summary>VB6 assignment of a Double to a Long.</summary>
    public static int CLng(double value) => (int)Math.Clamp(Math.Round(value, MidpointRounding.ToEven), int.MinValue, int.MaxValue);

    public static int TotalLevel(ClientSession session) => session.Character?.Level ?? 0;

    public int Equipment(ClientSession session, EquipmentSlot slot) => session.Character?.Equipment[(int)slot] ?? 0;

    /// <summary>
    /// A stat including equipment and buffs. With <paramref name="bonusOnly"/> the base value is left out
    /// (VB6's <c>ignore</c> flag, used when showing bonuses).
    /// </summary>
    public int Stat(ClientSession session, Stat stat, bool bonusOnly = false)
    {
        var c = session.Character;
        if (c is null)
        {
            return 0;
        }

        long x = bonusOnly ? 0 : c.Stats[(int)stat];
        for (var slot = 1; slot <= GameConstants.EquipmentCount; slot++)
        {
            var itemNum = c.Equipment[slot];
            if (itemNum <= 0 || itemNum >= _content.Items.Length)
            {
                continue;
            }

            var item = _content.Items[itemNum];
            if (item.Random != 0)
            {
                if (c.RandomEquipment[slot].Stats[(int)stat] > 0)
                {
                    x += c.RandomEquipment[slot].Stats[(int)stat];
                }
            }
            else if (item.AddStat[(int)stat] > 0)
            {
                // VB6 quirk kept: on a PvE server, PvP armour resets the running total to 0.
                x = !_pvp && item.IsPvpArmor != 0 ? 0 : x + item.AddStat[(int)stat];
            }
        }

        switch (stat)
        {
            case Common.Game.Stat.Attack:
                x = ApplyBuffs(session, x, BuffType.AddAttack, BuffType.SubAttack);
                break;
            case Common.Game.Stat.Archery:
                x = ApplyBuffs(session, x, BuffType.AddArchery, BuffType.SubArchery);
                break;
            case Common.Game.Stat.Sorcery:
                x = ApplyBuffs(session, x, BuffType.AddSorcery, BuffType.SubSorcery);
                var weapon = c.Equipment[(int)EquipmentSlot.Weapon];
                if (weapon > 0 && weapon < _content.Items.Length && session.InSpec > 0 && _content.Items[weapon].SorcBonus2 > 0)
                {
                    x += _content.Items[weapon].SorcBonus2;
                }

                break;
            case Common.Game.Stat.Endurance:
                x = ApplyBuffs(session, x, BuffType.AddEndurance, BuffType.SubEndurance);
                break;
        }

        return (int)Math.Min(x, int.MaxValue);
    }

    /// <summary>The base stat. Like VB6, also syncs the Kills stat with the kill count.</summary>
    public static int RawStat(ClientSession session, Stat stat)
    {
        var c = session.Character;
        if (c is null)
        {
            return 0;
        }

        c.Stats[(int)Common.Game.Stat.Kills] = c.KillCount;
        return c.Stats[(int)stat];
    }

    public int MaxVital(ClientSession session, Vital vital)
    {
        if (session.Character is null)
        {
            return 0;
        }

        return vital switch
        {
            Vital.Hp => CLng(((TotalLevel(session) / 2.0) + (Stat(session, Common.Game.Stat.Endurance) / 2.0)) * 25 + 275)
                        + BuffSum(session, BuffType.AddHp) - BuffSum(session, BuffType.SubHp),
            Vital.Mp => CLng(((TotalLevel(session) / 2.0) + (Stat(session, Common.Game.Stat.Sorcery) / 2.0)) * 20 + 80)
                        + BuffSum(session, BuffType.AddMp) - BuffSum(session, BuffType.SubMp),
            _ => 0,
        };
    }

    /// <summary>VB6 <c>GetClassMaxVital</c>: shown on the character creation screen.</summary>
    public static int ClassMaxVital(PlayerClass playerClass, Vital vital) => vital switch
    {
        Vital.Hp => 100 + (playerClass.Stats[(int)Common.Game.Stat.Endurance] * 5) + 2,
        Vital.Mp => 30 + (playerClass.Stats[(int)Common.Game.Stat.Sorcery] * 10) + 2,
        _ => 0,
    };

    public int Damage(ClientSession session, Stat stat)
    {
        var c = session.Character;
        if (c is null || !session.IsPlaying)
        {
            return 0;
        }

        int damage;
        var weapon = c.Equipment[(int)EquipmentSlot.Weapon];
        var levelPart = TotalLevel(session) / 2;
        if (weapon > 0 && weapon < _content.Items.Length)
        {
            var bonus = _content.Items[weapon].Random != 0 ? c.RandomEquipment[(int)EquipmentSlot.Weapon].Damage : _content.Items[weapon].Data2;
            damage = CLng((Stat(session, stat) + levelPart + bonus) * 1.35);
        }
        else
        {
            damage = Stat(session, stat) + levelPart;
            if (c.Equipment[(int)EquipmentSlot.Gloves] == BloodyGlovesItem)
            {
                damage = CLng(Stat(session, Common.Game.Stat.Attack) + (TotalLevel(session) * 1.5));
            }
        }

        damage += BuffSum(session, BuffType.AddDamage) - BuffSum(session, BuffType.SubDamage);

        // VB6 assigns after each bonus, so each addition is rounded separately.
        foreach (var bonus in BloodtingeBonuses(session))
        {
            damage = CLng(damage + bonus);
        }

        return damage;
    }

    public int PDef(ClientSession session) => Defence(session, i => i.PDef, Common.Game.Stat.Attack, BuffType.AddPDef, BuffType.SubPDef);

    public int MDef(ClientSession session) => Defence(session, i => i.MDef, Common.Game.Stat.Sorcery, BuffType.AddMDef, BuffType.SubMDef);

    public int RDef(ClientSession session) => Defence(session, i => i.RDef, Common.Game.Stat.Archery, BuffType.AddRDef, BuffType.SubRDef);

    public int Block(ClientSession session) => CLng(Stat(session, Common.Game.Stat.Endurance) * 0.25);

    public int Dodge(ClientSession session) => CLng(Stat(session, Common.Game.Stat.Endurance) / 8.0);

    public int Parry(ClientSession session) => CLng(Stat(session, Common.Game.Stat.Endurance) * 0.35);

    public int Crit(ClientSession session)
    {
        var weapon = Equipment(session, EquipmentSlot.Weapon);
        if (weapon > 0 && weapon < _content.Items.Length && _content.Items[weapon].Projectile > 0)
        {
            return (WeaponType)_content.Items[weapon].WeaponType switch
            {
                WeaponType.Archery => CLng(Stat(session, Common.Game.Stat.Archery) / 4.0),
                WeaponType.Attack => CLng(Stat(session, Common.Game.Stat.Attack) / 5.0),
                _ => 0,
            };
        }

        return CLng(Stat(session, Common.Game.Stat.Attack) / 5.0);
    }

    /// <summary>VB6 <c>SetPlayerNextLevel</c>: experience needed for the next level of a stat.</summary>
    public static void SetNextLevel(Character character, Stat stat)
    {
        var level = character.Stats[(int)stat];
        var multiplier = stat switch
        {
            Common.Game.Stat.Endurance when level > 100 => 2,
            Common.Game.Stat.Attack or Common.Game.Stat.Archery or Common.Game.Stat.Sorcery when level > 120 => 2,
            _ => 1,
        };

        double n = level + 1;
        character.StatToNextLevel[(int)stat] = CLng((50.0 / 3.0) * (Math.Pow(n, 3) - (6 * Math.Pow(n, 2)) + (17 * n) - 12) * multiplier);
    }

    private int Defence(ClientSession session, Func<ItemDefinition, int> itemDefence, Stat secondStat, BuffType add, BuffType sub)
    {
        var c = session.Character;
        if (c is null || !session.IsPlaying)
        {
            return 0;
        }

        var total = 0;
        for (var slot = 1; slot <= GameConstants.EquipmentCount; slot++)
        {
            var itemNum = c.Equipment[slot];
            if (itemNum <= 0 || itemNum >= _content.Items.Length)
            {
                continue;
            }

            // VB6 quirk kept: on a PvE server, PvP armour resets the running total to 0.
            total = !_pvp && _content.Items[itemNum].IsPvpArmor != 0 ? 0 : total + itemDefence(_content.Items[itemNum]);
        }

        var value = 0.04 * (Stat(session, Common.Game.Stat.Endurance) + Stat(session, secondStat));
        var result = CLng(total <= 0 ? value : value + total);
        return result + BuffSum(session, add) - BuffSum(session, sub);
    }

    private List<double> BloodtingeBonuses(ClientSession session)
    {
        var c = session.Character!;
        var maxHp = (double)MaxVital(session, Vital.Hp);
        var hp = c.Vitals[(int)Vital.Hp];
        var bonuses = new List<double>();
        void Add(double amount) => bonuses.Add(amount);

        for (var slot = 1; slot <= GameConstants.EquipmentCount; slot++)
        {
            var itemNum = c.Equipment[slot];
            if (itemNum <= 0 || itemNum >= _content.Items.Length || _content.Items[itemNum].Bloodtinge != 1)
            {
                continue;
            }

            if (slot == (int)EquipmentSlot.Weapon)
            {
                if (hp <= maxHp * 0.75 && hp > maxHp * 0.5) Add(30);
                if (hp <= maxHp * 0.5 && hp > maxHp * 0.25) Add(100);
                if (hp <= maxHp * 0.25 && hp > maxHp * 0.1) Add(440);
                if (hp <= maxHp * 0.1 && hp > maxHp * 0.05) Add(600);
                if (hp <= maxHp * 0.05) Add(750);
            }
            else if (slot is (int)EquipmentSlot.Armor or (int)EquipmentSlot.Helmet or (int)EquipmentSlot.Legs
                     or (int)EquipmentSlot.Boots or (int)EquipmentSlot.Shield)
            {
                if (hp <= maxHp * 0.75 && hp > maxHp * 0.5) Add(3 * 1.35);
                if (hp <= maxHp * 0.5 && hp > maxHp * 0.25) Add(6 * 1.35);
                if (hp <= maxHp * 0.25) Add(10 * 1.35);
            }
        }

        return bonuses;
    }

    private static long ApplyBuffs(ClientSession session, long x, BuffType add, BuffType sub)
    {
        for (var i = 1; i <= GameConstants.MaxBuffs; i++)
        {
            if (session.Buffs[i] == add)
            {
                x += session.BuffValues[i];
            }

            if (session.Buffs[i] == sub)
            {
                x = x - session.BuffValues[i] >= 0 ? x - session.BuffValues[i] : 0;
            }
        }

        return x;
    }

    private static int BuffSum(ClientSession session, BuffType type)
    {
        var sum = 0;
        for (var i = 1; i <= GameConstants.MaxBuffs; i++)
        {
            if (session.Buffs[i] == type)
            {
                sum += session.BuffValues[i];
            }
        }

        return sum;
    }
}
