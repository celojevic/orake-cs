using Orake.Common.Game;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.Core.State;

/// <summary>
/// Our character's fighting state and the combat details the VB6 client kept per player: vitals (<c>Player().Vital</c>),
/// stat experience, the derived stats panel (<c>PlayerInfo</c>), spells (<c>PlayerSpells</c>, <c>SpellCD</c>,
/// <c>SpellBuffer</c>), the hotbar, the target, buffs and stuns. Times are <see cref="Environment.TickCount64"/>
/// milliseconds, as VB6 used <c>GetTickCount64</c>.
/// </summary>
public sealed class CombatState
{
    public CombatState()
    {
        for (var i = 0; i < Players.Length; i++)
        {
            Players[i] = new PlayerCombat();
        }

        for (var i = 0; i < PlayerSpells.Length; i++)
        {
            PlayerSpells[i] = new PlayerSpellSlot();
        }

        for (var i = 0; i < Hotbar.Length; i++)
        {
            Hotbar[i] = new HotbarSlot();
        }

        for (var i = 0; i < Buffs.Length; i++)
        {
            Buffs[i] = new BuffSlot();
        }
    }

    /// <summary>Per player slot: vitals and attack animation state (VB6 <c>Player().Vital</c>, <c>TempPlayer().Attacking</c>, ...).</summary>
    public PlayerCombat[] Players { get; } = new PlayerCombat[MaxPlayers + 1];

    /// <summary>Experience per stat (VB6 <c>Player(MyIndex).StatExp</c>).</summary>
    public int[] StatExp { get; } = new int[StatCount + 1];

    /// <summary>Experience needed for the next level per stat (VB6 <c>Player(MyIndex).StatTNL</c>).</summary>
    public int[] StatToNextLevel { get; } = new int[StatCount + 1];

    /// <summary>The character panel figures (VB6 <c>PlayerInfo</c>).</summary>
    public PlayerInfo Info { get; } = new();

    /// <summary>Our spell book (VB6 <c>PlayerSpells</c>), 1-based.</summary>
    public PlayerSpellSlot[] PlayerSpells { get; } = new PlayerSpellSlot[MaxPlayerSpells + 1];

    /// <summary>When each spell slot's cooldown started, 0 when not cooling down (VB6 <c>SpellCD</c>).</summary>
    public long[] SpellCooldownStarted { get; } = new long[MaxPlayerSpells + 1];

    /// <summary>The spell slot being cast, 0 when none (VB6 <c>SpellBuffer</c>).</summary>
    public int SpellBuffer { get; set; }

    /// <summary>When the cast started (VB6 <c>SpellBufferTimer</c>).</summary>
    public long SpellBufferTimer { get; set; }

    /// <summary>An alchemy spell is waiting for an inventory slot (VB6 <c>IsPickingAlch</c> and <c>CastSpellNum</c>).</summary>
    public int PickingAlchemySpellSlot { get; set; }

    /// <summary>VB6 <c>Hotbar</c>; <see cref="HotbarSlot.SlotType"/> 1 = item, 2 = spell.</summary>
    public HotbarSlot[] Hotbar { get; } = new HotbarSlot[MaxHotbar + 1];

    /// <summary>VB6 <c>myTarget</c>.</summary>
    public int Target { get; set; }

    /// <summary>VB6 <c>myTargetType</c>.</summary>
    public TargetType TargetType { get; set; }

    /// <summary>Attack the target automatically (VB6 one-press <c>AutoAttack</c>); cleared when the target NPC dies.</summary>
    public bool AutoAttack { get; set; }

    /// <summary>Seconds of stun left as last sent by the server (VB6 <c>StunDuration</c>); movement is blocked while above 0.</summary>
    public int StunDuration { get; set; }

    /// <summary>Our buff bar (VB6 <c>TempPlayer(MyIndex).Buffs</c> etc.), 1-based.</summary>
    public BuffSlot[] Buffs { get; } = new BuffSlot[MaxBuffs + 1];

    /// <summary>The special attack is active (VB6 <c>inSpec</c>); the bar itself is <see cref="ClientPlayer.Spec"/>.</summary>
    public byte InSpec { get; set; }

    /// <summary>The three classes the class-change window offers, 1-based (VB6 <c>ClassData</c>, filled by HandleNewClass).</summary>
    public int[] NewClassChoices { get; } = new int[4];

    /// <summary>Our pet's spell being cast (VB6 <c>PetSpellBuffer</c>).</summary>
    public int PetSpellBuffer { get; set; }

    public long PetSpellBufferTimer { get; set; }

    /// <summary>Is the spell slot cooling down (VB6 <c>SpellCD(slot) &gt; 0</c>); <c>SpellFeature.Update</c> ends finished cooldowns.</summary>
    public bool IsCoolingDown(int slot) => slot is >= 1 and <= MaxPlayerSpells && SpellCooldownStarted[slot] > 0;
}

/// <summary>Combat details for one player slot.</summary>
public sealed class PlayerCombat
{
    /// <summary>Current HP and MP (index = <see cref="Vital"/>).</summary>
    public readonly int[] Vitals = new int[VitalCount + 1];

    public readonly int[] MaxVitals = new int[VitalCount + 1];

    /// <summary>Showing the attack animation (VB6 <c>TempPlayer().Attacking</c>).</summary>
    public bool Attacking;

    public long AttackTimer;

    /// <summary>The pet is showing its attack animation (VB6 <c>Player().Pet.Attacking</c>).</summary>
    public bool PetAttacking;

    public long PetAttackTimer;

    /// <summary>Dead and waiting to respawn (VB6 <c>TempPlayer().InDeath</c>).</summary>
    public bool InDeath;

    public int Hp => Vitals[(int)Vital.Hp];

    public int Mp => Vitals[(int)Vital.Mp];

    public int MaxHp => MaxVitals[(int)Vital.Hp];

    public int MaxMp => MaxVitals[(int)Vital.Mp];
}

/// <summary>VB6 <c>PlayerSpellRec</c>.</summary>
public sealed class PlayerSpellSlot
{
    /// <summary>The spell number, 0 when the slot is empty.</summary>
    public int Spell;

    /// <summary>How often it was cast (towards the next rank).</summary>
    public int Uses;
}

/// <summary>A buff bar slot (VB6 <c>TempPlayer().Buffs</c>, <c>BuffTimer</c>, <c>BuffValue</c>, <c>BuffItemNum</c>, <c>BuffSpellNum</c>).</summary>
public sealed class BuffSlot
{
    public BuffType Type;

    /// <summary>Seconds left.</summary>
    public int Timer;

    public int Value;
    public int ItemNum;
    public int SpellNum;
}

/// <summary>VB6 <c>InfoRec</c>: the derived figures on the character panel.</summary>
public sealed class PlayerInfo
{
    public int AttackDamage;
    public int ArcheryDamage;
    public int PDef;
    public int MDef;
    public int RDef;
    public int Block;
    public int Crit;
    public int Dodge;
    public int Parry;
}

/// <summary>Helpers for the 1-based content arrays (VB6 <c>Npc()</c>, <c>Spell()</c>, ...).</summary>
public static class ContentArrays
{
    /// <summary>An array of <paramref name="max"/> + 1 blank records (index 0 unused).</summary>
    public static T[] New<T>(int max) where T : new()
    {
        var array = new T[max + 1];
        for (var i = 0; i < array.Length; i++)
        {
            array[i] = new T();
        }

        return array;
    }
}
