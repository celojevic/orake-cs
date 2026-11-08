using Orake.Common.Game;
using Orake.Common.Text;
using Orake.GameServer.Networking;

namespace Orake.GameServer.World;

/// <summary>
/// Player-vs-player combat, ranged attacks, rage projectiles and line of sight (VB6 CanPlayerAttackPlayer,
/// TryPlayerAttackPlayer, PlayerAttackPlayer, CanPlayerShootNpc/Player, TryPlayerShootNpc/Player, FireProjectile,
/// isPathCleared). VB6 repeated the PvP rules (safe zones, single-attacker maps, level range) in six places with
/// small differences; they are one method here.
/// </summary>
public sealed partial class Combat
{
    private const int MaxPvpLevelGap = 15;
    private const int MagneticGloves = 1607;

    /// <summary>Spell effects, set by the spell service (it depends on combat too).</summary>
    public SpellService Spells { get; set; } = null!;

    // ---------------------------------------------------------------------------------------------
    // Rules
    // ---------------------------------------------------------------------------------------------

    private bool OnArena(ClientSession victim)
    {
        var c = victim.Character!;
        return _content.Maps[c.Map].Tiles[c.X, c.Y].Type == (byte)TileType.Arena;
    }

    /// <summary>
    /// May <paramref name="attacker"/> hurt <paramref name="victim"/> here? Safe zones (unless the map is free PvP),
    /// one attacker at a time on "single" maps, and at most 15 levels apart. Tells the attacker why not.
    /// </summary>
    private bool PvpAllowed(ClientSession attacker, ClientSession victim)
    {
        var map = _content.Maps[attacker.Map];
        var moral = (MapMoral)map.Moral;
        if (_content.Maps[victim.Map].FreePvp != 1 && moral is MapMoral.Safe or MapMoral.NpcSingle)
        {
            _packets.BattleMsg(attacker, "This is a safe zone!", ChatColor.BrightRed);
            return false;
        }

        if (moral == MapMoral.Single && victim.SingleAttacker > 0 && victim.SingleAttacker != attacker.Slot)
        {
            _packets.BattleMsg(attacker, "You must wait a few seconds!", ChatColor.BrightRed);
            return false;
        }

        int attackerLevel = attacker.Character!.Level, victimLevel = victim.Character!.Level;
        if (attackerLevel - victimLevel > MaxPvpLevelGap)
        {
            _packets.PlayerMsg(attacker, $"You cannot attack players less than {MaxPvpLevelGap} levels below you!", ChatColor.Red);
            return false;
        }

        if (victimLevel - attackerLevel > MaxPvpLevelGap)
        {
            _packets.PlayerMsg(attacker, $"You cannot attack players more than {MaxPvpLevelGap} levels above you!", ChatColor.Red);
            return false;
        }

        if (moral == MapMoral.Single && victim.SingleAttacker == 0)
        {
            victim.SingleAttacker = attacker.Slot;
            victim.SingleAttackerTimer = GameLoop.Now;
        }

        return true;
    }

    private static bool SameParty(ClientSession a, ClientSession b) => a.InParty > 0 && a.InParty == b.InParty;

    private static bool IsHelpfulSpell(SpellType type) => type is SpellType.HealHp or SpellType.HealMp or SpellType.Warp or SpellType.Buff;

    private void SetTarget(ClientSession attacker, int target, TargetType type)
    {
        attacker.TargetType = type;
        attacker.Target = target;
        _packets.Target(attacker);
    }

    /// <summary>VB6 <c>CanPlayerAttackPlayer</c>: melee needs the victim in front; spells skip that.</summary>
    public bool CanPlayerAttackPlayer(ClientSession attacker, ClientSession victim, bool isSpell = false)
    {
        if (attacker.Character is not { } a || victim.Character is not { } v || !victim.IsPlaying || a.Map != v.Map
            || victim.GettingMap || victim.InDeath || SameParty(attacker, victim))
        {
            return false;
        }

        if (!isSpell)
        {
            (int X, int Y) front = (Direction)a.Dir switch
            {
                Direction.Up => (a.X, a.Y - 1),
                Direction.Down => (a.X, a.Y + 1),
                Direction.Left => (a.X - 1, a.Y),
                _ => (a.X + 1, a.Y),
            };

            if (front.X != v.X || front.Y != v.Y)
            {
                return false;
            }
        }

        if (OnArena(victim))
        {
            return true;
        }

        // Weapons that cast a helpful spell (heal, warp, buff) work on anyone.
        var weaponNum = a.Equipment[(int)EquipmentSlot.Weapon];
        if (!isSpell && weaponNum > 0 && _content.Items[weaponNum].CastSpell is > 0 and var castSpell && castSpell < _content.Spells.Length
            && IsHelpfulSpell((SpellType)_content.Spells[castSpell].Type))
        {
            return true;
        }

        if (!PvpAllowed(attacker, victim) || v.Vitals[(int)Vital.Hp] <= 0)
        {
            return false;
        }

        SetTarget(attacker, victim.Slot, TargetType.Player);
        return true;
    }

    // ---------------------------------------------------------------------------------------------
    // Melee
    // ---------------------------------------------------------------------------------------------

    /// <summary>VB6 <c>TryPlayerAttackPlayer</c>. Returns true if the victim was in reach (the attack is used up).</summary>
    public bool TryPlayerAttackPlayer(ClientSession attacker, ClientSession victim, bool spec)
    {
        var c = attacker.Character!;
        var weaponNum = c.Equipment[(int)EquipmentSlot.Weapon];
        var weapon = weaponNum > 0 ? _content.Items[weaponNum] : null;
        if ((WeaponType?)weapon?.WeaponType == WeaponType.NewType || !CanPlayerAttackPlayer(attacker, victim))
        {
            return false;
        }

        if (weapon is { Ammo: > 0 })
        {
            if (_inventory.HasItem(attacker, weapon.Ammo) == 0)
            {
                _packets.PlayerMsg(attacker, "Out of ammunition!", ChatColor.BrightRed);
                return true;
            }

            _inventory.Take(attacker, weapon.Ammo, 1);
        }

        // (Player dodge and parry never succeed in VB6, so they are not rolled.)
        spec = StartRage(attacker, weapon, spec);
        var damage = RageDamage(attacker, weapon, spec, Stat.Attack);
        damage -= PlayerBlockAmount(victim);
        damage -= VbRandom.Rand(1, _stats.Stat(victim, Stat.Endurance) * 2);
        damage = VbRandom.Rand(1, damage);

        var spellNum = 0;
        var spellDamage = 0;
        if (weapon is { CastSpell: > 0 } && weapon.CastSpell < _content.Spells.Length)
        {
            spellNum = weapon.CastSpell;
            var spell = _content.Spells[spellNum];
            damage = PlayerStats.CLng(((_stats.Stat(attacker, Stat.Sorcery) * 1.5) + spell.Vital) * 1.35);
            spellDamage = VbRandom.Rand(damage / 2, damage);
            if ((SpellType)spell.Type is SpellType.DamageHp or SpellType.DamageMp && attacker != victim && !OnArena(victim) && !PvpAllowed(attacker, victim))
            {
                return true;
            }
        }

        if (PlayerCrits(attacker))
        {
            damage = PlayerStats.CLng(damage * 1.5);
            _packets.ActionMsg(c.Map, "Critical!", ChatColor.BrightCyan, ActionMessageType.Scroll, c.X * 32, c.Y * 32);
            _packets.Animation(c.Map, CritAnimation, victim.Character!.X, victim.Character.Y, TargetType.Player, victim.Slot);
        }

        if (spec && weapon is { TruBonus2: > 0 } && (WeaponType)weapon.WeaponType == WeaponType.NewType)
        {
            damage = weapon.TruBonus2;
        }

        if (damage <= 0)
        {
            _packets.BattleMsg(attacker, "Your attack does nothing.", ChatColor.BrightRed);
            return true;
        }

        switch ((WeaponType?)weapon?.WeaponType)
        {
            case WeaponType.Magic: PlayerAttackPlayer(attacker, victim, spellDamage, spec, Stat.Sorcery, spellNum); break;
            case WeaponType.Archery: PlayerAttackPlayer(attacker, victim, damage, spec, Stat.Archery, spellNum); break;
            default: PlayerAttackPlayer(attacker, victim, damage, spec, Stat.Attack, spellNum); break;
        }

        return true;
    }

    /// <summary>Starts a rage attack if the bar is full enough; returns whether this hit is a rage hit.</summary>
    private bool StartRage(ClientSession attacker, ItemDefinition? weapon, bool spec)
    {
        var c = attacker.Character!;
        if (!spec || weapon is null || weapon.BarCost > c.Spec)
        {
            return false;
        }

        attacker.InSpec = 1;
        attacker.CurrentSpec++;
        attacker.SpecTimer = GameLoop.Now + weapon.SpecSpeed;
        c.Spec = (byte)(c.Spec - weapon.BarCost);
        _packets.SpecBar(attacker);
        return true;
    }

    /// <summary>Damage with the weapon's rage bonuses temporarily added to the base Attack/Archery stats.</summary>
    private int RageDamage(ClientSession attacker, ItemDefinition? weapon, bool spec, Stat stat)
    {
        var c = attacker.Character!;
        var bonus = spec && weapon is not null;
        if (bonus)
        {
            c.Stats[(int)Stat.Attack] += Math.Max(weapon!.StrBonus2, 0);
            c.Stats[(int)Stat.Archery] += Math.Max(weapon.ArchBonus2, 0);
        }

        var damage = _stats.Damage(attacker, stat);
        if (bonus)
        {
            c.Stats[(int)Stat.Attack] -= Math.Max(weapon!.StrBonus2, 0);
            c.Stats[(int)Stat.Archery] -= Math.Max(weapon.ArchBonus2, 0);
        }

        return damage;
    }

    /// <summary>VB6 <c>PlayerAttackPlayer</c>: applies damage (or a weapon spell's heal/buff), experience, PK status.</summary>
    public void PlayerAttackPlayer(ClientSession attacker, ClientSession victim, int damage, bool spec, Stat stat, int spellNum = 0, bool overTime = false, bool isCounter = false)
    {
        if (attacker.Character is not { } a || victim.Character is not { } v || !attacker.IsPlaying || !victim.IsPlaying || damage < 0)
        {
            return;
        }

        var weaponNum = a.Equipment[(int)EquipmentSlot.Weapon];
        var weapon = weaponNum > 0 ? _content.Items[weaponNum] : null;
        if (weapon is { IsPvpArmor: > 0 } && !_options.PvP)
        {
            _packets.PlayerMsg(attacker, "Your weapon is for PvP only!", ChatColor.Red);
            return;
        }

        var map = v.Map;
        var spell = spellNum > 0 && spellNum < _content.Spells.Length ? _content.Spells[spellNum] : null;

        if (attacker == victim)
        {
            // Hitting yourself only ever applies a weapon spell's helpful effect.
            PlayHitEffects(attacker, victim, weapon, spellNum, overTime);
            if (spell is not null && (SpellType)spell.Type != SpellType.DamageHp)
            {
                ApplyHelpfulSpell(attacker, victim, spell, spellNum, stat, overTime);
            }

            return;
        }

        if (spec)
        {
            if (weapon is null)
            {
                spec = false;
            }
            else if (weapon.BarCost > a.Spec)
            {
                if (attacker.InSpec != 1)
                {
                    _packets.PlayerMsg(attacker, "Your Rage is not filled enough to use yet!", ChatColor.Red);
                    return;
                }
            }
            else if (attacker.CurrentSpec == 0)
            {
                attacker.InSpec = 1;
                attacker.CurrentSpec = 1;
                attacker.SpecTimer = GameLoop.Now + weapon.SpecSpeed;
                a.Spec = (byte)(a.Spec - weapon.BarCost);
                _packets.SpecBar(attacker);
            }
        }

        attacker.StopRegen = true;
        attacker.StopRegenTimer = GameLoop.Now;

        var noExp = isCounter
            || (spell is not null && !overTime ? spell.GiveExp == 1 : (WeaponType?)weapon?.WeaponType == WeaponType.NewType);
        var exp = 0;
        switch (stat)
        {
            case Stat.Attack: damage -= _stats.PDef(victim); exp = damage; break;
            case Stat.Sorcery: damage -= _stats.MDef(victim); exp = damage; break;
            case Stat.Archery: damage -= _stats.RDef(victim); exp = damage; break;
        }

        damage = Math.Max(damage, 0);
        if (exp < 0)
        {
            exp = 1;
        }

        if (!noExp)
        {
            _progression.GiveExperience(attacker, stat, exp);
        }

        Blood(map, v.X, v.Y);
        v.TenSecondLogoutTimer = 10;
        ClientSessions.SendTo(victim, ClientSessions.Packet(Common.Protocol.ServerPacket.Delay, 4));
        PlayHitEffects(attacker, victim, weapon, spellNum, overTime);

        if (spell is not null && (spellNum > 0 || overTime))
        {
            if ((SpellType)spell.Type != SpellType.DamageHp)
            {
                ApplyHelpfulSpell(attacker, victim, spell, spellNum, stat, overTime);
                if ((SpellType)spell.Type != SpellType.Buff)
                {
                    return;
                }
            }
            else if (!OnArena(victim) && !PvpAllowed(attacker, victim))
            {
                return;
            }
        }

        if (spec && weapon is not null)
        {
            if (weapon.AnimationAtt > 0)
            {
                _packets.Animation(a.Map, weapon.AnimationAtt, a.X, a.Y);
            }

            if (weapon.AnimationVic > 0)
            {
                _packets.Animation(a.Map, weapon.AnimationVic, v.X, v.Y);
            }

            if (weapon.Projectiles > 0)
            {
                FireProjectile(attacker, (Direction)a.Dir, damage, 30, spec);
            }
        }

        Flash(map, victim.Slot, isNpc: false);
        _packets.ActionMsg(map, "-" + damage, isCounter ? ChatColor.Yellow : ChatColor.BrightRed, ActionMessageType.Scroll, v.X * 32, v.Y * 32);

        if (damage >= v.Vitals[(int)Vital.Hp])
        {
            KillPlayerByPlayer(attacker, victim);
            return;
        }

        _progression.SetVital(victim, Vital.Hp, v.Vitals[(int)Vital.Hp] - damage);
        _packets.Vital(victim, Vital.Hp);
        PartyVitals?.Invoke(victim);
        GainRage(attacker);
        victim.StopRegen = true;
        victim.StopRegenTimer = GameLoop.Now;
        if (spell is not null && !overTime)
        {
            Spells.Stun(victim, spellNum);
            if (spell.Duration > 0)
            {
                OverTimeEffect.Add(victim.Dots, spellNum, attacker.Slot, TargetType.Player, stat, GameLoop.Now);
            }
        }

        ClientSessions.SendTo(victim, ClientSessions.Packet(Common.Protocol.ServerPacket.Delay, 4));
        if (victim.InCounter > 0)
        {
            var counter = PlayerStats.CLng(damage * (victim.InCounter / 100.0));
            victim.InCounter = 0;
            if (counter > 0)
            {
                PlayerAttackPlayer(victim, attacker, counter, spec: false, Stat.Attack, isCounter: true);
            }
        }
    }

    /// <summary>Sends a party member's vitals to the party (set by the party service).</summary>
    public Action<ClientSession>? PartyVitals { get; set; }

    /// <summary>Quest "kill players" tasks and similar (set by the quest service).</summary>
    public Action<ClientSession, ClientSession>? PlayerKilledPlayer { get; set; }

    /// <summary>Quest "slay" tasks, NPC trigger events and party loot (set by later services).</summary>
    public Action<ClientSession, int>? NpcKilled { get; set; }

    private void PlayHitEffects(ClientSession attacker, ClientSession victim, ItemDefinition? weapon, int spellNum, bool overTime)
    {
        var v = victim.Character!;
        if (weapon is not null && !overTime && spellNum == 0 && weapon.CastSpell == 0)
        {
            _packets.Animation(v.Map, weapon.Animation, v.X, v.Y);
            MapSound(attacker.Map, v.X, v.Y, 2, attacker.Character!.Equipment[(int)EquipmentSlot.Weapon]);
        }

        if ((spellNum > 0 || overTime) && spellNum < _content.Spells.Length)
        {
            _packets.Animation(v.Map, _content.Spells[spellNum].SpellAnim, v.X, v.Y);
            MapSound(attacker.Map, v.X, v.Y, 5, spellNum);
        }
    }

    /// <summary>A weapon spell that heals, drains mana or buffs (the VB6 spell switch in PlayerAttackPlayer).</summary>
    private void ApplyHelpfulSpell(ClientSession attacker, ClientSession victim, SpellDefinition spell, int spellNum, Stat stat, bool overTime)
    {
        var v = victim.Character!;
        var amount = PlayerStats.CLng(((_stats.Stat(attacker, Stat.Sorcery) * 1.5) + spell.Vital) * 1.35);
        switch ((SpellType)spell.Type)
        {
            case SpellType.HealHp:
            case SpellType.HealMp:
                var vital = (SpellType)spell.Type == SpellType.HealHp ? Vital.Hp : Vital.Mp;
                _packets.ActionMsg(v.Map, "+" + amount, vital == Vital.Hp ? ChatColor.BrightGreen : ChatColor.Blue, ActionMessageType.Scroll, v.X * 32, v.Y * 32);
                _progression.SetVital(victim, vital, v.Vitals[(int)vital] + amount);
                _packets.Vital(victim, vital);
                if (spell.Duration > 0 && !overTime)
                {
                    OverTimeEffect.Add(victim.Hots, spellNum, attacker.Slot, TargetType.Player, stat, GameLoop.Now);
                }

                break;
            case SpellType.DamageMp:
                _packets.ActionMsg(v.Map, "-" + amount, ChatColor.DarkGrey, ActionMessageType.Scroll, v.X * 32, v.Y * 32);
                _progression.SetVital(victim, Vital.Mp, v.Vitals[(int)Vital.Mp] - amount);
                _packets.Vital(victim, Vital.Mp);
                if (spell.Duration > 0 && !overTime)
                {
                    OverTimeEffect.Add(victim.Dots, spellNum, attacker.Slot, TargetType.Player, stat, GameLoop.Now);
                }

                break;
            case SpellType.Buff:
                _progression.ApplyBuff(victim, (BuffType)spell.BuffType, spell.Duration, spell.Vital, spellNum: spellNum);
                break;
        }
    }

    private void KillPlayerByPlayer(ClientSession attacker, ClientSession victim)
    {
        var a = attacker.Character!;
        var v = victim.Character!;
        _packets.PlayerMsg(victim, $"You have been killed by {attacker.Name}.", ChatColor.BrightRed);
        a.KillCount++;
        _sessions.SendToMap(a.Map, _packets.PlayerData(attacker));
        _packets.PlayerMsg(attacker, $"You have killed {victim.Name}.", ChatColor.BrightRed);

        // VB6 compared the target *number* with the player target type here, so it never cleared anyone's target.
        foreach (var other in _sessions.PlayingOnMap(a.Map))
        {
            if (other.TargetType == TargetType.Player && other.Target == victim.Slot)
            {
                other.Target = 0;
                other.TargetType = TargetType.None;
                _packets.Target(other);
            }
        }

        var tile = _content.Maps[v.Map].Tiles[v.X, v.Y];
        if (tile.Type == (byte)TileType.Arena)
        {
            Warp(victim, tile.Data1, tile.Data2, tile.Data3);
            return;
        }

        if (v.PK == 0)
        {
            if (a.PK == 0)
            {
                a.PK = 1;
                _sessions.SendToMap(a.Map, _packets.PlayerData(attacker));
                _packets.PlayerMsg(attacker, "You have been deemed a Player Killer!", ChatColor.BrightRed);
            }
        }
        else
        {
            _packets.PlayerMsg(attacker, $"{victim.Name} has paid the price for being a Player Killer!", ChatColor.BrightRed);
        }

        PlayerKilledPlayer?.Invoke(attacker, victim);
        KillPlayer(victim, attacker, TargetType.Player);
    }

    // ---------------------------------------------------------------------------------------------
    // Ranged
    // ---------------------------------------------------------------------------------------------

    /// <summary>Uses one ammo (magnetic gloves save it half the time for bows). False if out of ammo.</summary>
    private bool UseAmmo(ClientSession shooter, ItemDefinition weapon, bool glovesNeedArchery)
    {
        if (weapon.Projectile <= 0 || weapon.Ammo <= 0)
        {
            return true;
        }

        if (_inventory.HasItem(shooter, weapon.Ammo) == 0)
        {
            _packets.PlayerMsg(shooter, "Out of ammunition!", ChatColor.BrightRed);
            return false;
        }

        var magnetic = shooter.Character!.Equipment[(int)EquipmentSlot.Gloves] == MagneticGloves
            && (!glovesNeedArchery || (WeaponType)weapon.WeaponType == WeaponType.Archery);
        if (!magnetic || VbRandom.Rand(1, 100) <= 50)
        {
            _inventory.Take(shooter, weapon.Ammo, 1);
        }

        return true;
    }

    /// <summary>VB6 <c>CanPlayerShootNpc</c>: in weapon range; talks to friendly NPCs right in front.</summary>
    private bool CanPlayerShootNpc(ClientSession attacker, int slot)
    {
        var c = attacker.Character!;
        var npc = _npcs.On(c.Map)[slot];
        if (!npc.IsAlive)
        {
            return false;
        }

        var definition = _content.Npcs[npc.Num];
        var behaviour = (NpcBehaviour)definition.Behaviour;
        var friendly = behaviour is NpcBehaviour.Friendly or NpcBehaviour.Shopkeeper or NpcBehaviour.DeathmatchTrainer;
        if (npc.Vitals[(int)Vital.Hp] <= 0 && !friendly)
        {
            return false;
        }

        if (!MeetsStatRequirements(attacker, definition))
        {
            return false;
        }

        var weaponNum = c.Equipment[(int)EquipmentSlot.Weapon];
        if (weaponNum > 0 && !InRange(_content.Items[weaponNum].Range, c.X, c.Y, npc.X, npc.Y))
        {
            return false;
        }

        if (friendly)
        {
            (int X, int Y) front = (Direction)c.Dir switch
            {
                Direction.Up => (npc.X, npc.Y + 1),
                Direction.Down => (npc.X, npc.Y - 1),
                Direction.Left => (npc.X + 1, npc.Y),
                _ => (npc.X - 1, npc.Y),
            };

            if (front.X == c.X && front.Y == c.Y)
            {
                TalkToNpc?.Invoke(attacker, c.Map, slot);
            }

            return false;
        }

        if ((MapMoral)_content.Maps[c.Map].Moral == MapMoral.NpcSingle)
        {
            return ClaimSingleAttackerNpc(attacker, c.Map, slot, definition, keepExistingTarget: false);
        }

        attacker.TargetType = TargetType.Npc;
        if (attacker.Target == 0)
        {
            attacker.Target = slot;
        }

        _packets.Target(attacker);
        return true;
    }

    /// <summary>Talking to a friendly NPC: quests and events (set by the quest/event services).</summary>
    public Action<ClientSession, int, int>? TalkToNpc { get; set; }

    private bool MeetsStatRequirements(ClientSession attacker, NpcDefinition definition, bool quiet = false)
    {
        for (var s = 1; s <= GameConstants.StatCount; s++)
        {
            if (PlayerStats.RawStat(attacker, (Stat)s) < definition.StatReq[s])
            {
                if (!quiet)
                {
                    _packets.BattleMsg(attacker, (Stat)s == Stat.Kills
                        ? $"{definition.StatReq[s]} player kills required."
                        : $"{(Stat)s} level{definition.StatReq[s]} required.", ChatColor.BrightRed);
                }

                return false;
            }
        }

        return true;
    }

    /// <summary>On "NPC single" maps only one player (or party) may fight an NPC at a time.</summary>
    private bool ClaimSingleAttackerNpc(ClientSession attacker, int map, int slot, NpcDefinition definition, bool keepExistingTarget)
    {
        var npc = _npcs.On(map)[slot];
        var owner = npc.SingleAttacker > 0 ? _sessions[npc.SingleAttacker] : null;
        if (npc.SingleAttacker > 0 && npc.SingleAttacker != attacker.Slot && !(owner is not null && SameParty(attacker, owner)))
        {
            _packets.BattleMsg(attacker, "You must wait a few seconds!", ChatColor.BrightRed);
            if (VbString.TrimToNull(definition.AttackSay).Length > 0)
            {
                _packets.ChatBubble(map, slot, TargetType.Npc, VbString.Trim(definition.AttackSay), ChatColor.White);
            }

            return false;
        }

        if (npc.SingleAttacker == 0)
        {
            npc.SingleAttacker = attacker.Slot;
            npc.SingleAttackTimer = GameLoop.Now;
        }

        if (!keepExistingTarget || attacker.Target <= 0)
        {
            SetTarget(attacker, slot, TargetType.Npc);
        }

        return true;
    }

    /// <summary>The spell branch of VB6 <c>CanPlayerAttackNpc</c>: no facing check, target kept if one is set.</summary>
    private bool CanSpellHitNpc(ClientSession attacker, int map, int slot, NpcDefinition definition, NpcBehaviour behaviour)
    {
        if (!MeetsStatRequirements(attacker, definition, quiet: true) || behaviour is NpcBehaviour.Friendly or NpcBehaviour.Shopkeeper)
        {
            return false;
        }

        if ((MapMoral)_content.Maps[map].Moral == MapMoral.NpcSingle)
        {
            return ClaimSingleAttackerNpc(attacker, map, slot, definition, keepExistingTarget: true);
        }

        if (attacker.Target <= 0)
        {
            SetTarget(attacker, slot, TargetType.Npc);
        }

        return true;
    }

    /// <summary>VB6 <c>TryPlayerShootNpc</c>.</summary>
    public void TryPlayerShootNpc(ClientSession shooter, int slot, bool spec)
    {
        var c = shooter.Character!;
        if (slot is < 1 or > GameConstants.MaxMapNpcs || !_npcs.On(c.Map)[slot].IsAlive || !CanPlayerShootNpc(shooter, slot))
        {
            return;
        }

        var map = c.Map;
        var npc = _npcs.On(map)[slot];
        var npcNum = npc.Num;
        if (!PathCleared(shooter, c.X, c.Y, npc.X, npc.Y))
        {
            _packets.PlayerMsg(shooter, "Cannot reach target.", ChatColor.BrightRed);
            return;
        }

        var weaponNum = c.Equipment[(int)EquipmentSlot.Weapon];
        var weapon = weaponNum > 0 ? _content.Items[weaponNum] : null;
        if (weapon is not null)
        {
            if (!UseAmmo(shooter, weapon, glovesNeedArchery: true))
            {
                return;
            }

            Projectile(map, shooter.Slot, TargetType.Player, slot, TargetType.Npc, weapon.Projectile, weapon.Rotation);
            if (weapon.IsPvpArmor > 0 && !_options.PvP)
            {
                _packets.PlayerMsg(shooter, "Your weapon is for PvP only!", ChatColor.Red);
                return;
            }
        }

        if (NpcDodges(npcNum))
        {
            _packets.ActionMsg(map, "Dodge!", ChatColor.Pink, ActionMessageType.Scroll, npc.X * 32, npc.Y * 32);
            _packets.Animation(map, DodgeAnimation, npc.X, npc.Y, TargetType.Npc, slot);
            if (spec && weapon is not null && weapon.BarCost <= c.Spec)
            {
                c.Spec = (byte)(c.Spec - weapon.BarCost);
                _packets.SpecBar(shooter);
            }

            return;
        }

        var damage = 0;
        if (weapon is not null)
        {
            spec = StartRage(shooter, weapon, spec);
            damage = (WeaponType)weapon.WeaponType switch
            {
                WeaponType.Archery => RageDamage(shooter, weapon, spec, Stat.Archery),
                WeaponType.Attack => RageDamage(shooter, weapon, spec, Stat.Attack),
                _ => 0,
            };
        }

        damage -= VbRandom.Rand(1, _content.Npcs[npcNum].Stats[(int)Stat.Endurance] * 2);
        damage = VbRandom.Rand(PlayerStats.CLng(damage / 5.0), damage);
        if (PlayerCrits(shooter))
        {
            damage = PlayerStats.CLng(damage * 1.5);
            _packets.ActionMsg(map, "Critical!", ChatColor.BrightCyan, ActionMessageType.Scroll, c.X * 32, c.Y * 32);
            _packets.Animation(map, CritAnimation, npc.X, npc.Y, TargetType.Npc, slot);
        }

        var spellNum = 0;
        if (weapon is { CastSpell: > 0 } && weapon.CastSpell < _content.Spells.Length)
        {
            spellNum = weapon.CastSpell;
            var spell = _content.Spells[spellNum];
            if (spell.AoE > 0)
            {
                Spells.ItemCastSpellAoE(shooter, spellNum, slot, TargetType.Npc);
                return;
            }

            if ((WeaponType)weapon.WeaponType == WeaponType.Magic)
            {
                damage = PlayerStats.CLng(damage + (((_stats.Stat(shooter, Stat.Sorcery) * 1.5) + spell.Vital) * 1.35));
                damage = VbRandom.Rand(damage / 2, damage);
            }
            else
            {
                damage += spell.Vital;
            }
        }

        if (spec && weapon is { TruBonus2: > 0 } && (WeaponType)weapon.WeaponType == WeaponType.NewType)
        {
            damage = weapon.TruBonus2;
        }

        if (damage <= 0)
        {
            _packets.BattleMsg(shooter, "Your attack does nothing.", ChatColor.BrightRed);
            return;
        }

        if (weapon is not null)
        {
            var stat = (WeaponType)weapon.WeaponType switch
            {
                WeaponType.Magic => Stat.Sorcery,
                WeaponType.Archery => Stat.Archery,
                _ => Stat.Attack,
            };
            PlayerAttackNpc(shooter, slot, damage, spec, stat, spellNum);
        }
    }

    /// <summary>
    /// VB6 <c>CanPlayerShootPlayer</c>. VB6's check for "is this a helpful weapon spell" could never be true, so weapons
    /// with any cast spell skipped the PvP rules entirely (even in safe zones); here only helpful spells skip them.
    /// </summary>
    private bool CanPlayerShootPlayer(ClientSession attacker, ClientSession victim)
    {
        if (attacker.Character is not { } a || victim.Character is not { } v || !victim.IsPlaying || a.Map != v.Map || victim.GettingMap)
        {
            return false;
        }

        var weaponNum = a.Equipment[(int)EquipmentSlot.Weapon];
        var spell = weaponNum > 0 && _content.Items[weaponNum].CastSpell is > 0 and var s && s < _content.Spells.Length ? _content.Spells[s] : null;
        var helpful = spell is not null && IsHelpfulSpell((SpellType)spell.Type);

        // Party members can only be healed.
        if (SameParty(attacker, victim) && !(spell is not null && (SpellType)spell.Type is SpellType.HealHp or SpellType.HealMp))
        {
            return false;
        }

        if (OnArena(victim))
        {
            return true;
        }

        if (attacker != victim && !helpful && !PvpAllowed(attacker, victim))
        {
            return false;
        }

        if (v.Vitals[(int)Vital.Hp] <= 0)
        {
            return false;
        }

        SetTarget(attacker, victim.Slot, TargetType.Player);
        return true;
    }

    /// <summary>VB6 <c>TryPlayerShootPlayer</c>.</summary>
    public void TryPlayerShootPlayer(ClientSession shooter, ClientSession victim, bool spec)
    {
        var c = shooter.Character!;
        var weaponNum = c.Equipment[(int)EquipmentSlot.Weapon];
        var weapon = weaponNum > 0 ? _content.Items[weaponNum] : null;
        if (weapon is { IsPvpArmor: > 0 } && !_options.PvP)
        {
            _packets.PlayerMsg(shooter, "Your weapon is for PvP only!", ChatColor.Red);
            return;
        }

        if (victim.Character is null || !CanPlayerShootPlayer(shooter, victim))
        {
            return;
        }

        var v = victim.Character;
        if (shooter != victim)
        {
            if (!PathCleared(shooter, c.X, c.Y, v.X, v.Y))
            {
                _packets.PlayerMsg(shooter, "Can not reach target.", ChatColor.BrightRed);
                return;
            }

            if (weapon is not null && !UseAmmo(shooter, weapon, glovesNeedArchery: false))
            {
                return;
            }
        }

        var map = c.Map;
        if (weapon is not null)
        {
            Projectile(map, shooter.Slot, TargetType.Player, victim.Slot, TargetType.Player, weapon.Projectile, weapon.Rotation);
        }

        var damage = 0;
        if (weapon is not null)
        {
            spec = StartRage(shooter, weapon, spec);
            damage = RageDamage(shooter, weapon, spec, Stat.Archery);
        }

        damage -= PlayerBlockAmount(victim);
        damage -= VbRandom.Rand(1, _stats.Stat(victim, Stat.Endurance) * 2);
        damage = VbRandom.Rand(1, damage);

        var spellNum = 0;
        var spellDamage = 0;
        if (weapon is { CastSpell: > 0 } && weapon.CastSpell < _content.Spells.Length)
        {
            spellNum = weapon.CastSpell;
            var spell = _content.Spells[spellNum];
            damage = PlayerStats.CLng(((_stats.Stat(shooter, Stat.Sorcery) * 1.5) + spell.Vital) * 1.35);
            spellDamage = VbRandom.Rand(damage / 2, damage);
        }

        if (shooter != victim && PlayerCrits(shooter))
        {
            damage = PlayerStats.CLng(damage * 1.5);
            _packets.ActionMsg(map, "Critical!", ChatColor.BrightCyan, ActionMessageType.Scroll, c.X * 32, c.Y * 32);
            _packets.Animation(map, CritAnimation, v.X, v.Y, TargetType.Player, victim.Slot);
        }

        if (spec && weapon is { TruBonus2: > 0 } && (WeaponType)weapon.WeaponType == WeaponType.NewType)
        {
            damage = weapon.TruBonus2;
        }

        if (damage <= 0)
        {
            if (shooter != victim)
            {
                _packets.BattleMsg(shooter, "Your attack does nothing.", ChatColor.BrightRed);
            }

            return;
        }

        switch ((WeaponType?)weapon?.WeaponType)
        {
            case null: break;
            case WeaponType.Magic: PlayerAttackPlayer(shooter, victim, spellDamage, spec, Stat.Sorcery, spellNum); break;
            case WeaponType.Archery: PlayerAttackPlayer(shooter, victim, damage, spec, Stat.Archery, spellNum); break;
            default: PlayerAttackPlayer(shooter, victim, damage, spec, Stat.Attack, spellNum); break;
        }
    }

    /// <summary>
    /// VB6 <c>FireProjectile</c>: a rage projectile (or linear spell) travelling up to <paramref name="range"/> tiles
    /// in a straight line; it stops at walls and hits the first NPC or player in its path. (Hits go through the melee
    /// attack, which as in VB6 only connects when the target is adjacent and in front.)
    /// </summary>
    public void FireProjectile(ClientSession shooter, Direction dir, int damage, int range, bool spec, int spellSlot = 0)
    {
        var c = shooter.Character!;
        var map = _content.Maps[c.Map];
        for (var r = 1; r <= range; r++)
        {
            (int X, int Y) step = dir switch
            {
                Direction.Up => (c.X, c.Y - r),
                Direction.Down => (c.X, c.Y + r),
                Direction.Left => (c.X - r, c.Y),
                _ => (c.X + r, c.Y),
            };

            var (x, y) = step;
            if (x < 0 || y < 0 || x > map.MaxX || y > map.MaxY)
            {
                return;
            }

            if ((TileType)map.Tiles[x, y].Type is TileType.Blocked or TileType.Resource or TileType.SkillDoor)
            {
                if (spellSlot > 0)
                {
                    Spells.SpendCast(shooter, spellSlot);
                }

                return;
            }

            var npcs = _npcs.On(c.Map);
            for (var slot = 1; slot <= GameConstants.MaxMapNpcs; slot++)
            {
                if (npcs[slot].IsAlive && npcs[slot].X == x && npcs[slot].Y == y)
                {
                    if (spellSlot > 0)
                    {
                        Spells.Cast(shooter, spellSlot, slot, TargetType.Npc);
                    }
                    else
                    {
                        TryPlayerAttackNpc(shooter, slot, spec: false);
                    }

                    return;
                }
            }

            foreach (var other in _sessions.PlayingOnMap(c.Map))
            {
                if (other != shooter && other.Character!.X == x && other.Character.Y == y)
                {
                    if (spellSlot > 0)
                    {
                        Spells.Cast(shooter, spellSlot, other.Slot, TargetType.Player);
                    }
                    else
                    {
                        TryPlayerAttackPlayer(shooter, other, spec);
                    }

                    return;
                }
            }
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Line of sight
    // ---------------------------------------------------------------------------------------------

    /// <summary>VB6 <c>isPathCleared</c>: walks the squares a straight line crosses, failing on any blocked one.</summary>
    public bool PathCleared(ClientSession session, int x1, int y1, int x2, int y2)
    {
        if (x1 == x2 && y1 == y2)
        {
            return true;
        }

        int curX = x1, curY = y1;
        if (x1 == x2)
        {
            var dirY = y2 > y1 ? 1 : -1;
            while (true)
            {
                curY += dirY;
                if (curY == y2)
                {
                    return true;
                }

                if (PathBlocked(session, curX, curY))
                {
                    return false;
                }
            }
        }

        if (y1 == y2)
        {
            var dirX = x2 > x1 ? 1 : -1;
            while (true)
            {
                curX += dirX;
                if (curX == x2)
                {
                    return true;
                }

                if (PathBlocked(session, curX, curY))
                {
                    return false;
                }
            }
        }

        var stepX = x2 > x1 ? 1 : -1;
        var stepY = y2 > y1 ? 1 : -1;
        var right = x2 > x1 ? 1 : 0;
        var down = y2 > y1 ? 1 : 0;
        var slope = (float)(y2 - y1) / (x2 - x1);
        float xIn = 0.5f, yIn = 0.5f;

        // VB6 relied on its error handler if this never reached the target; cap it instead.
        for (var guard = 0; guard < 10000; guard++)
        {
            if (curX == x2)
            {
                stepX = 0;
            }

            if (curY == y2)
            {
                stepY = 0;
            }

            var testY = right == 1 ? ((1 - xIn) * slope) + yIn : (-xIn * slope) + yIn;
            var testX = down == 1 ? ((1 - yIn) / slope) + xIn : (-yIn / slope) + xIn;
            if (testX > 0 && testX < 1)
            {
                curY += stepY;
                xIn = testX;
                yIn = 1 - down;
            }
            else if (testY > 0 && testY < 1)
            {
                curX += stepX;
                xIn = 1 - right;
                yIn = testY;
            }
            else
            {
                curX += stepX;
                curY += stepY;
                xIn = 1 - right;
                yIn = 1 - down;
            }

            if (curX == x2 && curY == y2)
            {
                return true;
            }

            if (PathBlocked(session, curX, curY))
            {
                return false;
            }
        }

        return false;
    }

    /// <summary>VB6 <c>isPathblocked</c>: map edges, walls, and skill doors the player can't pass yet.</summary>
    private bool PathBlocked(ClientSession session, int x, int y)
    {
        var c = session.Character!;
        var map = _content.Maps[c.Map];
        if (x >= map.MaxX || x <= 0 || y >= map.MaxY || y <= 0)
        {
            return true;
        }

        var tile = map.Tiles[x, y];
        if (tile.Type == (byte)TileType.Blocked)
        {
            return true;
        }

        return tile.Type == (byte)TileType.SkillDoor && tile.Data1 is >= 1 and <= GameConstants.StatCount && c.Stats[tile.Data1] < tile.Data2;
    }
}
