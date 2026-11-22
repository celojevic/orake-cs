using Orake.Common.Game;
using Orake.Common.Protocol;
using Orake.Common.Text;
using Orake.GameServer.Content;
using Orake.GameServer.Networking;

namespace Orake.GameServer.World;

/// <summary>
/// Casting spells (VB6 BufferSpell, CastSpell, ItemCastSpellAOE, SpellPlayer_Effect, SpellNpc_Effect,
/// SetPlayerSpellUsage), damage and healing over time, stuns, and NPC spells (NpcSpellPlayer, NpcHealSpell).
/// </summary>
public sealed class SpellService : IGameTicker
{
    private const int ArcaneGloves = 1606;
    private const int FocusGloves = 1604;
    private const int OverTimeInterval = 500;

    private readonly ClientSessions _sessions;
    private readonly GameContent _content;
    private readonly GamePackets _packets;
    private readonly PlayerStats _stats;
    private readonly Progression _progression;
    private readonly Inventory _inventory;
    private readonly NpcService _npcs;
    private readonly Combat _combat;
    private long _nextOverTime;

    public SpellService(ClientSessions sessions, GameContent content, GamePackets packets, PlayerStats stats, Progression progression, Inventory inventory, NpcService npcs, Combat combat)
    {
        _sessions = sessions;
        _content = content;
        _packets = packets;
        _stats = stats;
        _progression = progression;
        _inventory = inventory;
        _npcs = npcs;
        _combat = combat;
        combat.Spells = this;
    }

    /// <summary>Warps a player (set by the world feature).</summary>
    public Action<ClientSession, int, int, int> Warp { get; set; } = (_, _, _, _) => { };

    /// <summary>Party vitals (set by the party service).</summary>
    public Action<ClientSession>? PartyVitals { get; set; }

    private SpellDefinition? Spell(int num) => num > 0 && num < _content.Spells.Length ? _content.Spells[num] : null;

    // ---------------------------------------------------------------------------------------------
    // Packets
    // ---------------------------------------------------------------------------------------------

    public static void ClearSpellBuffer(ClientSession session) =>
        ClientSessions.SendTo(session, ClientSessions.Packet(ServerPacket.ClearSpellBuffer, 4));

    private static void Cooldown(ClientSession session, int slot)
    {
        var p = ClientSessions.Packet(ServerPacket.Cooldown, 8);
        p.WriteInt32(slot);
        ClientSessions.SendTo(session, p);
    }

    public static void Stunned(ClientSession session)
    {
        var p = ClientSessions.Packet(ServerPacket.Stunned, 8);
        p.WriteInt32(session.StunDuration);
        ClientSessions.SendTo(session, p);
    }

    private void MapSound(int map, int x, int y, int spellNum)
    {
        var p = ClientSessions.Packet(ServerPacket.Sound, 20);
        p.WriteInt32(x);
        p.WriteInt32(y);
        p.WriteInt32(5);
        p.WriteInt32(spellNum);
        _sessions.SendToMap(map, p);
    }

    // ---------------------------------------------------------------------------------------------
    // Starting a cast
    // ---------------------------------------------------------------------------------------------

    private bool HasSpell(Character c, int spellNum) => c.Spells.Skip(1).Contains(spellNum);

    /// <summary>Common requirement checks (mana, level, access, class).</summary>
    private bool MeetsRequirements(ClientSession session, SpellDefinition spell, int mpCost)
    {
        var c = session.Character!;
        if (c.Vitals[(int)Vital.Mp] < mpCost)
        {
            _packets.BattleMsg(session, "Not enough mana!", ChatColor.BrightRed);
            return false;
        }

        if (spell.LevelReq > PlayerStats.TotalLevel(session))
        {
            _packets.BattleMsg(session, $"You must be level {spell.LevelReq} to cast this spell.", ChatColor.BrightRed);
            return false;
        }

        if (spell.AccessReq > session.Access)
        {
            _packets.BattleMsg(session, "You must be an administrator to cast this spell.", ChatColor.BrightRed);
            return false;
        }

        if (c.Class is >= 0 and < GameConstants.MaxClasses + 1 && spell.ClassReq[c.Class] > 0)
        {
            _packets.BattleMsg(session, "You do not meet the class requirement to use this spell.", ChatColor.BrightRed);
            return false;
        }

        return true;
    }

    private (int X, int Y)? TargetPosition(int map, int target, TargetType type) => type switch
    {
        TargetType.Player when _sessions[target] is { Character: { } t } && t.Map == map => (t.X, t.Y),
        TargetType.Npc when target is >= 1 and <= GameConstants.MaxMapNpcs => (_npcs.On(map)[target].X, _npcs.On(map)[target].Y),
        // VB6 never lets a player target a pet; kept for completeness of BufferSpell's range/path checks.
        TargetType.Pet when _sessions[target] is { Character: { Pet.Alive: true } t } && t.Map == map => (t.Pet.X, t.Pet.Y),
        _ => null,
    };

    /// <summary>VB6 <c>BufferSpell</c>: checks the cast and starts the cast timer.</summary>
    public void Buffer(ClientSession session, int slot)
    {
        if (slot is < 1 or > GameConstants.MaxPlayerSpells || session.Character is not { } c)
        {
            return;
        }

        var spellNum = c.Spells[slot];
        var map = c.Map;
        if (session.InBank || session.InShop > 0 || session.InTrade > 0 || session.CurrentEvent > 0 || Spell(spellNum) is not { } spell || !HasSpell(c, spellNum))
        {
            return;
        }

        if (session.SpellCooldowns[slot] > GameLoop.Now)
        {
            _packets.BattleMsg(session, "Spell hasn't cooled down yet!", ChatColor.BrightRed);
            return;
        }

        if (!MeetsRequirements(session, spell, spell.MpCost))
        {
            return;
        }

        bool Fail(string message, bool battle = false)
        {
            if (battle)
            {
                _packets.BattleMsg(session, message, ChatColor.BrightRed);
            }
            else
            {
                _packets.PlayerMsg(session, message, ChatColor.BrightRed);
            }

            ClearSpellBuffer(session);
            return false;
        }

        bool CanReach()
        {
            return TargetPosition(map, session.Target, session.TargetType) is not { } p
                || _combat.PathCleared(session, c.X, c.Y, p.X, p.Y)
                || Fail("Can not reach target.");
        }

        if (spell.IsAoE)
        {
            if (session.Target <= 0)
            {
                session.Target = session.Slot;
                session.TargetType = TargetType.Player;
            }

            if (TargetPosition(map, session.Target, session.TargetType) is { } p)
            {
                if (!Combat.InRangeOf(spell.Range, c.X, c.Y, p.X, p.Y))
                {
                    Fail("Target not in range.", battle: true);
                    return;
                }

                // (VB6 also meant to check the target could be attacked here, but its condition was never true.)
                if (!CanReach())
                {
                    return;
                }
            }
        }
        else if (session.Target <= 0)
        {
            if (spell.Range == 0)
            {
                session.Target = session.Slot;
                session.TargetType = TargetType.Player;
            }
            else if (!spell.IsLinear)
            {
                Fail("You must target something first.", battle: true);
                return;
            }
        }
        else if (!spell.IsLinear && !CanReach())
        {
            return;
        }

        _packets.Animation(map, spell.CastAnim, c.X, c.Y, TargetType.Player, session.Slot);
        _packets.ActionMsg(map, $"Casting {VbString.Trim(spell.Name)}!", ChatColor.BrightRed, ActionMessageType.Scroll, c.X * 32, c.Y * 32);
        session.SpellBufferSpell = slot;
        session.SpellBufferTimer = GameLoop.Now;
        session.SpellBufferTarget = session.Target;
        session.SpellBufferTargetType = session.TargetType;
    }

    /// <summary>True while a cast is still in progress (attacks don't interrupt it).</summary>
    public bool IsCasting(ClientSession session)
    {
        var c = session.Character!;
        return session.SpellBufferSpell > 0 && Spell(c.Spells[session.SpellBufferSpell]) is { } spell
            && GameLoop.Now <= session.SpellBufferTimer + (spell.CastTime * 1000L);
    }

    // ---------------------------------------------------------------------------------------------
    // Casting
    // ---------------------------------------------------------------------------------------------

    /// <summary>The spell's power (VB6: (sorcery + level/2 + vital) * 1.35, plus the "bloodtinge" low-mana bonus).</summary>
    private int SpellPower(ClientSession session, SpellDefinition spell)
    {
        var c = session.Character!;
        var vital = PlayerStats.CLng((_stats.Stat(session, Stat.Sorcery) + (PlayerStats.TotalLevel(session) / 2) + spell.Vital) * 1.35);
        var weaponNum = c.Equipment[(int)EquipmentSlot.Weapon];
        if (weaponNum > 0 && _content.Items[weaponNum] is { Bloodtinge: 1 } weapon && (WeaponType)weapon.WeaponType == WeaponType.Magic)
        {
            double mp = c.Vitals[(int)Vital.Mp], max = _stats.MaxVital(session, Vital.Mp);
            vital += mp <= max * 0.05 ? 700 : mp <= max * 0.1 ? 550 : mp <= max * 0.25 ? 400 : mp <= max * 0.5 ? 250 : mp <= max * 0.75 ? 100 : 0;
        }

        return vital;
    }

    private static int Roll(int power) => VbRandom.Rand((int)Math.Floor(power / 2.0), power);

    /// <summary>VB6 <c>CastSpell</c>: self, self-AoE, targeted, targeted-AoE and linear spells.</summary>
    public void Cast(ClientSession session, int slot, int target, TargetType targetType, int invSlot = 0)
    {
        if (slot is < 1 or > GameConstants.MaxPlayerSpells || session.Character is not { } c || session.InBank || session.InShop > 0 || session.InTrade > 0)
        {
            return;
        }

        var spellNum = c.Spells[slot];
        if (Spell(spellNum) is not { } spell || session.InSpec == 1 || !HasSpell(c, spellNum))
        {
            return;
        }

        var map = c.Map;
        var mpCost = spell.MpCost;
        if (c.Equipment[(int)EquipmentSlot.Gloves] == ArcaneGloves && VbRandom.Rand(1, 100) <= 10)
        {
            mpCost = 0;
        }

        if (!MeetsRequirements(session, spell, mpCost))
        {
            return;
        }

        var power = SpellPower(session, spell);
        var type = (SpellType)spell.Type;
        var didCast = false;

        if (spell.Range > 0 && spell.IsLinear)
        {
            didCast = CastLinear(session, spell, spellNum, power);
        }
        else if (spell.IsAoE)
        {
            (int X, int Y) centre = (c.X, c.Y);
            if (spell.Range > 0)
            {
                if (target == 0 || targetType == TargetType.None || TargetPosition(map, target, targetType) is not { } p)
                {
                    return;
                }

                centre = p;
                if (!Combat.InRangeOf(spell.Range, c.X, c.Y, p.X, p.Y))
                {
                    // VB6 showed this but cast anyway.
                    _packets.BattleMsg(session, "Target not in range.", ChatColor.BrightRed);
                    ClearSpellBuffer(session);
                    return;
                }
            }

            didCast = CastArea(session, spell, spellNum, power, centre, target);
        }
        else if (spell.Range > 0)
        {
            didCast = CastTargeted(session, spell, spellNum, power, target, targetType);
        }
        else
        {
            didCast = CastSelf(session, spell, spellNum, power, invSlot);
            _packets.Animation(map, spell.SpellAnim, c.X, c.Y, TargetType.Player, session.Slot);
            MapSound(map, c.X, c.Y, spellNum);
        }

        if (didCast && session.Character is not null)
        {
            _progression.SetVital(session, Vital.Mp, c.Vitals[(int)Vital.Mp] - mpCost);
            _packets.Vital(session, Vital.Mp);
            PartyVitals?.Invoke(session);
            session.SpellCooldowns[slot] = GameLoop.Now + (spell.CooldownTime * 1000L);
            Cooldown(session, slot);
            AddUsage(session, slot);
        }

        _ = type;
    }

    /// <summary>A linear spell that hit a wall straight away still costs mana and goes on cooldown (VB6 FireProjectile).</summary>
    public void SpendCast(ClientSession session, int slot)
    {
        var c = session.Character!;
        if (Spell(c.Spells[slot]) is not { } spell)
        {
            return;
        }

        _progression.SetVital(session, Vital.Mp, c.Vitals[(int)Vital.Mp] - spell.MpCost);
        _packets.Vital(session, Vital.Mp);
        session.SpellCooldowns[slot] = GameLoop.Now + (spell.CooldownTime * 1000L);
        Cooldown(session, slot);
        _packets.ActionMsg(c.Map, VbString.Trim(spell.Name) + "!", ChatColor.BrightRed, ActionMessageType.Scroll, c.X * 32, c.Y * 32);
    }

    private bool CastSelf(ClientSession session, SpellDefinition spell, int spellNum, int power, int invSlot)
    {
        var c = session.Character!;
        switch ((SpellType)spell.Type)
        {
            case SpellType.HealHp:
                PlayerEffect(Vital.Hp, increment: true, session, power, spellNum);
                return true;
            case SpellType.HealMp:
                PlayerEffect(Vital.Mp, increment: true, session, power, spellNum);
                return true;
            case SpellType.Warp:
                if (DeathmatchBlocksWarp?.Invoke(session) == true)
                {
                    return false;
                }

                Warp(session, spell.Map, spell.X, spell.Y);
                return true;
            case SpellType.Buff:
                if (Progression.FindOpenBuffSlot(session) is < 1 or > 5)
                {
                    _packets.BattleMsg(session, "You already have too many buffs.", ChatColor.Red);
                    return false;
                }

                if (spell.Sprite > 0)
                {
                    var moral = (MapMoral)_content.Maps[c.Map].Moral;
                    if (moral is MapMoral.None or MapMoral.Single || _combat.IsPvpServer)
                    {
                        _packets.BattleMsg(session, "You cannot cast it here.", ChatColor.BrightRed);
                        return false;
                    }

                    Transform(session, spell, self: true);
                }

                _progression.ApplyBuff(session, (BuffType)spell.BuffType, spell.Duration, spell.Vital, spellNum: spellNum);
                return true;
            case SpellType.Counter:
                session.InCounter = spell.Vital;
                return true;
            case SpellType.Alchemy:
                if (invSlot is < 1 or > GameConstants.MaxPlayerInventory || !_inventory.IsValidItem(c.Inventory[invSlot].ItemNum))
                {
                    return false;
                }

                var item = _content.Items[c.Inventory[invSlot].ItemNum];
                if ((ItemType)item.Type == ItemType.Currency)
                {
                    _packets.BattleMsg(session, "You can't turn currency into currency!", ChatColor.BrightRed);
                    return false;
                }

                _packets.Vital(session, Vital.Mp);
                if (_inventory.FindOpenSlot(session, 1) == 0)
                {
                    _packets.BattleMsg(session, "You have no inventory space. Please bank, sell, or drop something to use this spell.", ChatColor.BrightRed);
                    return false;
                }

                var value = (int)Math.Floor(item.Price * spell.Vital / 100.0);
                _inventory.Take(session, c.Inventory[invSlot].ItemNum, 1);
                _inventory.Give(session, 1, value);
                session.TempInvSlot = 0;
                return true;
            default:
                return false;
        }
    }

    /// <summary>Set by the deathmatch service: warping out of a running match isn't allowed.</summary>
    public Func<ClientSession, bool>? DeathmatchBlocksWarp { get; set; }

    private void Transform(ClientSession target, SpellDefinition spell, bool self)
    {
        var c = target.Character!;
        if (!target.Transformed)
        {
            c.SpriteOld = c.Sprite;
            c.Sprite = spell.Sprite;
            target.Transformed = true;
            _sessions.SendToMap(c.Map, _packets.PlayerData(target));
        }
        else
        {
            _packets.BattleMsg(target, self ? "You are already transformed." : $"{target.Name} is already transformed!", ChatColor.BrightRed);
        }
    }

    private bool CastArea(ClientSession caster, SpellDefinition spell, int spellNum, int power, (int X, int Y) centre, int target)
    {
        var c = caster.Character!;
        var map = c.Map;
        var npcs = _npcs.On(map);
        var didCast = false;
        bool Reach(int x, int y) => _combat.PathCleared(caster, c.X, c.Y, x, y);

        switch ((SpellType)spell.Type)
        {
            case SpellType.DamageHp:
                didCast = true;
                foreach (var other in _sessions.PlayingOnMap(map).Where(o => o != caster).ToList())
                {
                    var o = other.Character!;
                    if (Combat.InRangeOf(spell.AoE, centre.X, centre.Y, o.X, o.Y) && Reach(o.X, o.Y) && _combat.CanPlayerAttackPlayer(caster, other, isSpell: true))
                    {
                        _combat.PlayerAttackPlayer(caster, other, Roll(power), spec: false, Stat.Sorcery, spellNum);
                    }
                }

                HitNpcsInArea(caster, spell, spellNum, power, centre, target, Stat.Sorcery);
                break;

            case SpellType.HealHp:
            case SpellType.HealMp:
            case SpellType.DamageMp:
                var vital = (SpellType)spell.Type == SpellType.HealHp ? Vital.Hp : Vital.Mp;
                var increment = (SpellType)spell.Type != SpellType.DamageMp;
                didCast = true;
                foreach (var other in _sessions.PlayingOnMap(map).ToList())
                {
                    var o = other.Character!;
                    if (!Combat.InRangeOf(spell.AoE, centre.X, centre.Y, o.X, o.Y) || !Reach(o.X, o.Y))
                    {
                        continue;
                    }

                    if (!increment && !_combat.CanPlayerAttackPlayer(caster, other, isSpell: true))
                    {
                        didCast = false;
                        continue;
                    }

                    PlayerEffect(vital, increment, other, increment ? power : Roll(power), spellNum);
                }

                // VB6 also heals (or drains) every NPC in the area.
                for (var slot = 1; slot <= GameConstants.MaxMapNpcs; slot++)
                {
                    var n = npcs[slot];
                    if (n.IsAlive && n.Vitals[(int)Vital.Hp] > 0 && Combat.InRangeOf(spell.AoE, centre.X, centre.Y, n.X, n.Y) && Reach(n.X, n.Y))
                    {
                        NpcEffect(vital, increment, map, slot, power, spellNum);
                    }
                }

                break;

            case SpellType.Buff:
                foreach (var other in _sessions.PlayingOnMap(map).Where(o => o != caster).ToList())
                {
                    var o = other.Character!;
                    if (Combat.InRangeOf(spell.AoE, centre.X, centre.Y, o.X, o.Y) && Reach(o.X, o.Y) && TryBuffOther(caster, other, spell, spellNum))
                    {
                        didCast = true;
                    }
                }

                break;
        }

        return didCast;
    }

    /// <summary>Damage to every NPC in an area (VB6: focus gloves redirect each hit to the main target at 80%).</summary>
    private void HitNpcsInArea(ClientSession caster, SpellDefinition spell, int spellNum, int power, (int X, int Y) centre, int target, Stat stat)
    {
        var c = caster.Character!;
        var npcs = _npcs.On(c.Map);
        for (var slot = 1; slot <= GameConstants.MaxMapNpcs; slot++)
        {
            var n = npcs[slot];
            if (!n.IsAlive || n.Vitals[(int)Vital.Hp] <= 0 || !Combat.InRangeOf(spell.AoE, centre.X, centre.Y, n.X, n.Y)
                || !_combat.PathCleared(caster, c.X, c.Y, n.X, n.Y) || !_combat.CanPlayerAttackNpc(caster, slot, isSpell: true))
            {
                continue;
            }

            var damage = Roll(power);
            if (c.Equipment[(int)EquipmentSlot.Gloves] == FocusGloves && target is >= 1 and <= GameConstants.MaxMapNpcs && npcs[target].Vitals[(int)Vital.Hp] > 0)
            {
                _combat.PlayerAttackNpc(caster, target, PlayerStats.CLng(damage * 0.8), spec: false, stat, spellNum);
            }
            else
            {
                _combat.PlayerAttackNpc(caster, slot, damage, spec: false, stat, spellNum);
            }
        }
    }

    /// <summary>Buffs a friend, or debuffs an enemy where the map allows it. Returns whether it landed.</summary>
    private bool TryBuffOther(ClientSession caster, ClientSession target, SpellDefinition spell, int spellNum)
    {
        var buff = (BuffType)spell.BuffType;
        var t = target.Character!;
        bool Apply()
        {
            if (spell.Sprite > 0)
            {
                Transform(target, spell, self: false);
            }

            _progression.ApplyBuff(target, buff, spell.Duration, spell.Vital, spellNum: spellNum);
            _packets.Animation(caster.Map, spell.SpellAnim, t.X, t.Y, TargetType.Player, target.Slot);
            MapSound(caster.Map, t.X, t.Y, spellNum);
            return true;
        }

        if (buff is > BuffType.None and < BuffType.SubHp)
        {
            return Apply();
        }

        if (buff < BuffType.SubHp)
        {
            return false;
        }

        switch ((MapMoral)_content.Maps[caster.Map].Moral)
        {
            case MapMoral.Single:
                if (target.SingleAttacker > 0 && target.SingleAttacker != caster.Slot)
                {
                    _packets.BattleMsg(caster, $"You must wait a few seconds before debuffing {target.Name}!", ChatColor.BrightRed);
                    return false;
                }

                var first = target.SingleAttacker == 0;
                Apply();
                if (first)
                {
                    target.SingleAttacker = caster.Slot;
                    target.SingleAttackerTimer = GameLoop.Now;
                }

                return true;
            case MapMoral.Safe:
            case MapMoral.NpcSingle:
                _packets.BattleMsg(caster, "You can not debuff another player in a safe zone!", ChatColor.BrightRed);
                return false;
            default:
                // VB6 had no branch for other maps, so debuffs did nothing there.
                return false;
        }
    }

    private bool CastTargeted(ClientSession caster, SpellDefinition spell, int spellNum, int power, int target, TargetType targetType)
    {
        var c = caster.Character!;
        var map = c.Map;
        var type = (SpellType)spell.Type;
        if (type is SpellType.HealHp or SpellType.HealMp or SpellType.Buff)
        {
            // VB6 always aimed these at the caster.
            target = caster.Slot;
            targetType = TargetType.Player;
        }

        if (target == 0 || TargetPosition(map, target, targetType) is not { } p)
        {
            return false;
        }

        if (!Combat.InRangeOf(spell.Range, c.X, c.Y, p.X, p.Y))
        {
            _packets.BattleMsg(caster, "Target is not in range.", ChatColor.BrightRed);
            ClearSpellBuffer(caster);
            return false;
        }

        var reach = _combat.PathCleared(caster, c.X, c.Y, p.X, p.Y);
        var victim = targetType == TargetType.Player ? _sessions[target] : null;
        switch (type)
        {
            case SpellType.DamageHp:
                if (!reach)
                {
                    return false;
                }

                if (victim is not null)
                {
                    if (victim == caster || !_combat.CanPlayerAttackPlayer(caster, victim, isSpell: true))
                    {
                        return false;
                    }

                    var damage = Roll(power);
                    if (damage <= 0)
                    {
                        return false;
                    }

                    _combat.PlayerAttackPlayer(caster, victim, damage, spec: false, Stat.Sorcery, spellNum);
                    return true;
                }

                if (!_combat.CanPlayerAttackNpc(caster, target, isSpell: true))
                {
                    return false;
                }

                var npcDamage = Roll(power);
                if (npcDamage <= 0)
                {
                    return false;
                }

                _combat.PlayerAttackNpc(caster, target, npcDamage, spec: false, Stat.Sorcery, spellNum);
                return true;

            case SpellType.DamageMp:
            case SpellType.HealMp:
            case SpellType.HealHp:
                var vital = type == SpellType.HealHp ? Vital.Hp : Vital.Mp;
                var increment = type != SpellType.DamageMp;
                if (!reach)
                {
                    return true;
                }

                if (victim is not null)
                {
                    if (!increment && !_combat.CanPlayerAttackPlayer(caster, victim, isSpell: true))
                    {
                        return false;
                    }

                    PlayerEffect(vital, increment, victim, increment ? power : Roll(power), spellNum);
                }
                else
                {
                    if (!increment && !_combat.CanPlayerAttackNpc(caster, target, isSpell: true))
                    {
                        return false;
                    }

                    NpcEffect(vital, increment, map, target, increment ? power : Roll(power), spellNum);
                }

                _packets.Animation(map, spell.SpellAnim, p.X, p.Y, TargetType.Player, target);
                MapSound(map, p.X, p.Y, spellNum);
                return true;

            case SpellType.Buff:
                return victim is not null && reach && TryBuffOther(caster, victim, spell, spellNum);

            default:
                return false;
        }
    }

    /// <summary>
    /// A spell along a straight line in front of the caster, hitting whoever stands on each tile. (VB6 re-sent the
    /// whole line's animations range² times per tile; here they are sent once.)
    /// </summary>
    private bool CastLinear(ClientSession caster, SpellDefinition spell, int spellNum, int power)
    {
        var c = caster.Character!;
        var map = c.Map;
        var type = (SpellType)spell.Type;
        if (type is not (SpellType.DamageHp or SpellType.HealHp or SpellType.HealMp or SpellType.DamageMp))
        {
            return false;
        }

        var dir = (Direction)c.Dir;
        (int X, int Y) Tile(int r) => dir switch
        {
            Direction.Down => (c.X, c.Y + r),
            Direction.Up => (c.X, c.Y - r),
            Direction.Left => (c.X - r, c.Y),
            _ => (c.X + r, c.Y),
        };

        for (var r = 1; r <= spell.Range; r++)
        {
            var (x, y) = Tile(r);
            if (_combat.PathCleared(caster, c.X, c.Y, x, y))
            {
                _packets.Animation(map, spell.SpellAnim, x, y);
            }
        }

        var vital = type == SpellType.HealHp ? Vital.Hp : Vital.Mp;
        var increment = type is SpellType.HealHp or SpellType.HealMp;
        for (var r = 1; r <= spell.Range; r++)
        {
            var (x, y) = Tile(r);
            foreach (var other in _sessions.PlayingOnMap(map).Where(o => o != caster && o.Character!.X == x && o.Character.Y == y).ToList())
            {
                if (!_combat.PathCleared(caster, c.X, c.Y, x, y))
                {
                    continue;
                }

                if (type == SpellType.DamageHp)
                {
                    if (_combat.CanPlayerAttackPlayer(caster, other, isSpell: true))
                    {
                        _combat.PlayerAttackPlayer(caster, other, Roll(power), spec: false, Stat.Sorcery, spellNum);
                    }
                }
                else
                {
                    PlayerEffect(vital, increment, other, power, spellNum);
                }
            }

            if (increment)
            {
                continue;
            }

            var npcs = _npcs.On(map);
            for (var slot = 1; slot <= GameConstants.MaxMapNpcs; slot++)
            {
                var n = npcs[slot];
                if (!n.IsAlive || n.Vitals[(int)Vital.Hp] <= 0 || n.X != x || n.Y != y || !_combat.PathCleared(caster, c.X, c.Y, x, y))
                {
                    continue;
                }

                if (type == SpellType.DamageMp)
                {
                    NpcEffect(vital, increment: false, map, slot, power, spellNum);
                }
                else if (_combat.CanPlayerAttackNpc(caster, slot, isSpell: true))
                {
                    _combat.PlayerAttackNpc(caster, slot, Roll(power), spec: false, Stat.Sorcery, spellNum);
                }
            }
        }

        return true;
    }

    /// <summary>
    /// VB6 <c>ItemCastSpellAOE</c>: a weapon's area spell, costing no mana. Its damage is the weapon stat plus the spell
    /// power. (VB6 used an unset area of 0 for players, so only a player standing on the centre tile is hit; kept.)
    /// </summary>
    public void ItemCastSpellAoE(ClientSession caster, int spellNum, int target, TargetType targetType)
    {
        if (Spell(spellNum) is not { } spell || caster.Character is not { } c || caster.InBank || caster.InShop > 0 || caster.InTrade > 0 || caster.InSpec == 1)
        {
            return;
        }

        var weapon = _content.Items[c.Equipment[(int)EquipmentSlot.Weapon]];
        var stat = (WeaponType)weapon.WeaponType switch
        {
            WeaponType.Magic => Stat.Sorcery,
            WeaponType.Archery => Stat.Archery,
            _ => Stat.Attack,
        };

        if (!MeetsRequirements(caster, spell, spell.MpCost) || !spell.IsAoE || spell.IsLinear || (SpellType)spell.Type != SpellType.DamageHp)
        {
            return;
        }

        (int X, int Y) centre = (c.X, c.Y);
        if (spell.Range > 0)
        {
            if (target == 0 || TargetPosition(c.Map, target, targetType) is not { } p)
            {
                return;
            }

            centre = p;
            if (!Combat.InRangeOf(spell.Range, c.X, c.Y, p.X, p.Y))
            {
                _packets.BattleMsg(caster, "Target not in range.", ChatColor.BrightRed);
                ClearSpellBuffer(caster);
            }
        }

        var power = _stats.Stat(caster, stat) + spell.Vital;
        foreach (var other in _sessions.PlayingOnMap(c.Map).Where(o => o != caster).ToList())
        {
            var o = other.Character!;
            if (o.X == centre.X && o.Y == centre.Y && _combat.PathCleared(caster, c.X, c.Y, o.X, o.Y) && _combat.CanPlayerAttackPlayer(caster, other, isSpell: true))
            {
                _combat.PlayerAttackPlayer(caster, other, Roll(power), spec: false, stat, spellNum);
            }
        }

        HitNpcsInArea(caster, spell, spellNum, power, centre, target, stat);
    }

    // ---------------------------------------------------------------------------------------------
    // Effects
    // ---------------------------------------------------------------------------------------------

    /// <summary>VB6 <c>SpellPlayer_Effect</c>.</summary>
    public void PlayerEffect(Vital vital, bool increment, ClientSession target, int amount, int spellNum)
    {
        if (amount <= 0 || target.Character is not { } t || Spell(spellNum) is not { } spell)
        {
            return;
        }

        var colour = increment ? (vital == Vital.Hp ? ChatColor.BrightGreen : ChatColor.BrightBlue) : ChatColor.Blue;
        _packets.Animation(t.Map, spell.SpellAnim, t.X, t.Y, TargetType.Player, target.Slot);
        _packets.ActionMsg(t.Map, (increment ? "+" : "-") + amount, colour, ActionMessageType.Scroll, t.X * 32, t.Y * 32);
        MapSound(t.Map, t.X, t.Y, spellNum);
        _progression.SetVital(target, vital, t.Vitals[(int)vital] + (increment ? amount : -amount));
        _packets.Vital(target, vital);
        if (increment && spell.Duration > 0)
        {
            OverTimeEffect.Add(target.Hots, spellNum, 0, TargetType.None, 0, GameLoop.Now);
        }
    }

    /// <summary>VB6 <c>SpellNpc_Effect</c>. Healing is capped at the NPC's maximum (VB6 let it overheal).</summary>
    public void NpcEffect(Vital vital, bool increment, int map, int slot, int amount, int spellNum)
    {
        var npc = _npcs.On(map)[slot];
        if (amount <= 0 || !npc.IsAlive || Spell(spellNum) is not { } spell)
        {
            return;
        }

        var colour = increment ? (vital == Vital.Hp ? ChatColor.BrightGreen : ChatColor.BrightBlue) : ChatColor.Blue;
        _packets.Animation(map, spell.SpellAnim, npc.X, npc.Y, TargetType.Npc, slot);
        _packets.ActionMsg(map, (increment ? "+" : "-") + amount, colour, ActionMessageType.Scroll, npc.X * 32, npc.Y * 32);
        MapSound(map, npc.X, npc.Y, spellNum);
        if (increment)
        {
            npc.Vitals[(int)vital] = Math.Min(npc.Vitals[(int)vital] + amount, _npcs.MaxVital(npc.Num, vital));
            if (spell.Duration > 0)
            {
                OverTimeEffect.Add(npc.Hots, spellNum, 0, TargetType.None, 0, GameLoop.Now);
            }
        }
        else
        {
            npc.Vitals[(int)vital] = Math.Max(npc.Vitals[(int)vital] - amount, 0);
        }

        _npcs.SendVitals(map, slot);
    }

    /// <summary>VB6 <c>StunPlayer</c>.</summary>
    public void Stun(ClientSession target, int spellNum)
    {
        if (Spell(spellNum) is { StunDuration: > 0 } spell)
        {
            target.StunDuration = spell.StunDuration;
            target.StunTimer = GameLoop.Now;
            Stunned(target);
            _packets.BattleMsg(target, "You have been stunned.", ChatColor.BrightRed);
        }
    }

    /// <summary>VB6 <c>SetPlayerSpellUsage</c>: spells rank up after enough casts once the player's level allows.</summary>
    private void AddUsage(ClientSession session, int slot)
    {
        var c = session.Character!;
        var spellNum = c.Spells[slot];
        if (Spell(spellNum) is not { NextRank: > 0 } spell)
        {
            return;
        }

        if (c.SpellUses[slot] < spell.NextUses - 1)
        {
            c.SpellUses[slot]++;
        }
        else if (Spell(spell.NextRank) is { } next && PlayerStats.TotalLevel(session) >= next.LevelReq)
        {
            if (HasSpell(c, spell.NextRank))
            {
                return;
            }

            c.Spells[slot] = spell.NextRank;
            c.SpellUses[slot] = 0;
            _packets.PlayerMsg(session, "Your spell has ranked up!", ChatColor.Blue);
            for (var i = 1; i <= GameConstants.MaxHotbar; i++)
            {
                var hotbar = c.Hotbar[i];
                if (hotbar.Slot > 0 && hotbar.SlotType == 2 && Spell(hotbar.Slot) is { } bound && bound.NextRank == spell.NextRank)
                {
                    hotbar.Slot = spell.NextRank;
                    _packets.Hotbar(session);
                }
            }
        }
        else
        {
            c.SpellUses[slot] = spell.NextUses;
        }

        _packets.PlayerSpells(session);
    }

    // ---------------------------------------------------------------------------------------------
    // Timers
    // ---------------------------------------------------------------------------------------------

    public void Tick(long now)
    {
        foreach (var session in _sessions.Playing.ToList())
        {
            FinishCast(session, now);
        }

        if (now < _nextOverTime)
        {
            return;
        }

        _nextOverTime = now + OverTimeInterval;
        foreach (var session in _sessions.Playing.ToList())
        {
            for (var i = 1; i <= GameConstants.MaxDots && _sessions.IsCurrent(session) && session.Character is not null; i++)
            {
                TickPlayerDot(session, session.Dots[i], now);
                TickPlayerHot(session, session.Hots[i], now);
            }
        }

        for (var map = 1; map < _content.Maps.Length; map++)
        {
            var npcs = _npcs.On(map);
            for (var slot = 1; slot <= GameConstants.MaxMapNpcs; slot++)
            {
                for (var i = 1; i <= GameConstants.MaxDots && npcs[slot].IsAlive && npcs[slot].HasOverTimeEffects; i++)
                {
                    TickNpcDot(map, slot, npcs[slot].Dots[i], now);
                    TickNpcHot(map, slot, npcs[slot].Hots[i], now);
                }
            }
        }
    }

    /// <summary>When the cast time has passed, the buffered spell goes off (VB6 tmr25 block).</summary>
    private void FinishCast(ClientSession session, long now)
    {
        if (session.SpellBufferSpell <= 0 || session.Character is not { } c)
        {
            return;
        }

        if (Spell(c.Spells[session.SpellBufferSpell]) is not { } spell)
        {
            return;
        }

        if (now > session.SpellBufferTimer + (spell.CastTime * 1000L))
        {
            var slot = session.SpellBufferSpell;
            session.SpellBufferSpell = 0;
            session.SpellBufferTimer = 0;
            Cast(session, slot, session.SpellBufferTarget, session.SpellBufferTargetType, session.TempInvSlot);
            session.SpellBufferTarget = 0;
            session.SpellBufferTargetType = TargetType.None;
        }
    }

    /// <summary>Runs an effect once per interval; false when it's not due (or it expired).</summary>
    private bool Due(OverTimeEffect effect, long now, out SpellDefinition spell)
    {
        spell = null!;
        if (!effect.Used || Spell(effect.Spell) is not { } s || now <= effect.Timer + (s.Interval * 1000L))
        {
            return false;
        }

        spell = s;
        return true;
    }

    private static void ExpireIfDone(OverTimeEffect effect, SpellDefinition spell, long now)
    {
        effect.Timer = now;
        if (effect.Used && now - effect.StartTime >= spell.Duration * 1000L)
        {
            effect.Clear();
        }
    }

    private void TickPlayerDot(ClientSession victim, OverTimeEffect dot, long now)
    {
        if (!Due(dot, now, out var spell))
        {
            return;
        }

        // VB6 treated the caster as an NPC slot whenever the player check failed; the caster type is kept here.
        if (dot.CasterType == TargetType.Player)
        {
            if (_sessions[dot.Caster] is { IsPlaying: true } caster && _combat.CanPlayerAttackPlayer(caster, victim, isSpell: true))
            {
                _combat.PlayerAttackPlayer(caster, victim, spell.Vital, spec: false, dot.Stat, dot.Spell, overTime: true);
            }
        }
        else if (dot.CasterType == TargetType.Npc && _npcs.On(victim.Map)[dot.Caster].IsAlive)
        {
            _combat.NpcHitsPlayer(victim.Map, dot.Caster, victim, spell.Vital);
        }

        ExpireIfDone(dot, spell, now);
    }

    private void TickPlayerHot(ClientSession target, OverTimeEffect hot, long now)
    {
        if (!Due(hot, now, out var spell) || target.Character is not { } t)
        {
            return;
        }

        var vital = (SpellType)spell.Type == SpellType.HealHp ? Vital.Hp : Vital.Mp;
        _packets.ActionMsg(t.Map, "+" + spell.Vital, vital == Vital.Hp ? ChatColor.BrightGreen : ChatColor.BrightBlue, ActionMessageType.Scroll, t.X * 32, t.Y * 32);
        _progression.SetVital(target, vital, t.Vitals[(int)vital] + spell.Vital);
        _packets.Vital(target, vital);
        ExpireIfDone(hot, spell, now);
    }

    private void TickNpcDot(int map, int slot, OverTimeEffect dot, long now)
    {
        if (!Due(dot, now, out var spell))
        {
            return;
        }

        if (_sessions[dot.Caster] is { IsPlaying: true } caster && caster.Map == map && _combat.CanPlayerAttackNpc(caster, slot, isSpell: true))
        {
            _combat.PlayerAttackNpc(caster, slot, spell.Vital, spec: false, dot.Stat, dot.Spell, overTime: true);
        }

        ExpireIfDone(dot, spell, now);
    }

    private void TickNpcHot(int map, int slot, OverTimeEffect hot, long now)
    {
        if (!Due(hot, now, out var spell))
        {
            return;
        }

        var npc = _npcs.On(map)[slot];
        var vital = (SpellType)spell.Type == SpellType.HealHp ? Vital.Hp : Vital.Mp;
        _packets.ActionMsg(map, "+" + spell.Vital, vital == Vital.Hp ? ChatColor.BrightGreen : ChatColor.BrightBlue, ActionMessageType.Scroll, npc.X * 32, npc.Y * 32);
        npc.Vitals[(int)vital] = Math.Min(npc.Vitals[(int)vital] + spell.Vital, _npcs.MaxVital(npc.Num, vital));
        ExpireIfDone(hot, spell, now);
    }

    // ---------------------------------------------------------------------------------------------
    // NPC spells
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// The spell half of the NPC's attack coin flip (VB6 UpdateMapLogic): for each spell slot that's ready, cast a
    /// random spell slot (which may be empty, as in VB6).
    /// </summary>
    public void NpcCastAt(int map, int slot, ClientSession victim)
    {
        var npc = _npcs.On(map)[slot];
        var definition = _content.Npcs[npc.Num];
        var known = definition.Spells.Skip(1).Count(s => s > 0);
        for (var i = 1; i <= GameConstants.MaxNpcSpells && npc.IsAlive; i++)
        {
            var spellNum = definition.Spells[i];
            if (spellNum <= 0 || Spell(spellNum) is not { } spell || GameLoop.Now < npc.AttackTimer + 2000
                || npc.SpellTimers[i] + (spell.CastTime * 1000L) >= GameLoop.Now)
            {
                continue;
            }

            var randomSlot = VbRandom.Rand(1, known);
            if ((SpellType)spell.Type == SpellType.HealHp)
            {
                NpcHeal(map, slot, randomSlot);
            }
            else
            {
                NpcSpellPlayer(map, slot, victim, randomSlot);
            }
        }
    }

    /// <summary>The heal check after an NPC's normal attack (VB6 UpdateMapLogic).</summary>
    public void NpcHealAfterAttack(int map, int slot)
    {
        var npc = _npcs.On(map)[slot];
        var definition = _content.Npcs[npc.Num];
        for (var i = 1; i <= GameConstants.MaxNpcSpells && npc.IsAlive; i++)
        {
            if (Spell(definition.Spells[i]) is { } spell && GameLoop.Now >= npc.AttackTimer + 2000
                && npc.SpellTimers[i] + (spell.CastTime * 1000L) < GameLoop.Now && (SpellType)spell.Type == SpellType.HealHp)
            {
                NpcHeal(map, slot, i);
            }
        }
    }

    private void NpcAttackPacket(int map, int slot)
    {
        var p = ClientSessions.Packet(ServerPacket.NpcAttack, 8);
        p.WriteInt32(slot);
        _sessions.SendToMap(map, p);
    }

    private int NpcSpellPower(MapNpc caster, SpellDefinition spell) =>
        spell.Vital + PlayerStats.CLng(_content.Npcs[caster.Num].Stats[(int)Stat.Sorcery] / 2.0);

    private bool NpcCanHeal(MapNpc npc)
    {
        var definition = _content.Npcs[npc.Num];
        var maxHeals = 1 + (definition.Stats[(int)Stat.Sorcery] / 25);
        return npc.Heals < maxHeals && npc.Vitals[(int)Vital.Hp] <= definition.Hp * 0.7;
    }

    /// <summary>
    /// VB6 <c>NpcHealSpell</c>: heals itself (or the first NPC in range for area heals) while under 70% HP, a limited
    /// number of times.
    /// </summary>
    private void NpcHeal(int map, int slot, int spellSlot)
    {
        var npc = _npcs.On(map)[slot];
        if (spellSlot is < 1 or > GameConstants.MaxNpcSpells || Spell(_content.Npcs[npc.Num].Spells[spellSlot]) is not { } spell)
        {
            return;
        }

        var spellNum = _content.Npcs[npc.Num].Spells[spellSlot];
        NpcAttackPacket(map, slot);
        npc.AttackTimer = GameLoop.Now;
        if (!NpcCanHeal(npc) || npc.SpellTimers[spellSlot] > GameLoop.Now)
        {
            return;
        }

        _packets.Animation(map, spell.CastAnim, npc.X, npc.Y, TargetType.Npc, slot);
        HealNpcTarget(map, slot, spellSlot, spell, spellNum);
    }

    private void HealNpcTarget(int map, int slot, int spellSlot, SpellDefinition spell, int spellNum)
    {
        var npcs = _npcs.On(map);
        var caster = npcs[slot];
        var targetSlot = slot;
        if (spell.IsAoE)
        {
            targetSlot = Enumerable.Range(1, GameConstants.MaxMapNpcs).FirstOrDefault(i =>
                npcs[i].IsAlive && npcs[i].Vitals[(int)Vital.Hp] > 0 && Combat.InRangeOf(spell.AoE, caster.X, caster.Y, npcs[i].X, npcs[i].Y));
            if (targetSlot == 0)
            {
                return;
            }
        }

        var target = npcs[targetSlot];
        var amount = NpcSpellPower(caster, spell);
        _packets.ActionMsg(map, "+" + amount, ChatColor.BrightGreen, ActionMessageType.Scroll, target.X * 32, target.Y * 32);
        _packets.Animation(map, spell.SpellAnim, target.X, target.Y, TargetType.Npc, targetSlot);
        caster.Heals++;
        NpcEffect(Vital.Hp, increment: true, map, targetSlot, amount, spellNum);
        caster.SpellTimers[spellSlot] = GameLoop.Now + (spell.CooldownTime * 1000L);
    }

    /// <summary>VB6 <c>NpcSpellPlayer</c>: heals, or damages the target (or players in an area/line), minus magic defence.</summary>
    private void NpcSpellPlayer(int map, int slot, ClientSession victim, int spellSlot)
    {
        var npc = _npcs.On(map)[slot];
        if (spellSlot is < 1 or > GameConstants.MaxNpcSpells || !npc.IsAlive || victim.Character is not { } v
            || Spell(_content.Npcs[npc.Num].Spells[spellSlot]) is not { } spell)
        {
            return;
        }

        var spellNum = _content.Npcs[npc.Num].Spells[spellSlot];
        NpcAttackPacket(map, slot);
        if (npc.SpellTimers[spellSlot] > GameLoop.Now)
        {
            return;
        }

        _packets.Animation(map, spell.CastAnim, npc.X, npc.Y, TargetType.Npc, slot);
        npc.AttackTimer = GameLoop.Now;
        switch ((SpellType)spell.Type)
        {
            case SpellType.HealHp:
                // (VB6's line heal changed the NPC whose slot matched a player's; it heals the caster here.)
                if (NpcCanHeal(npc))
                {
                    HealNpcTarget(map, slot, spellSlot, spell, spellNum);
                }

                break;

            case SpellType.DamageHp:
                // VB6 subtracted the original target's magic defence for every player hit.
                var damage = NpcSpellPower(npc, spell) - _stats.MDef(victim);
                IEnumerable<ClientSession> targets;
                if (spell.IsAoE)
                {
                    // Only the first player in range is hit, as in VB6.
                    targets = _sessions.PlayingOnMap(map).Where(p => Combat.InRangeOf(spell.AoE, npc.X, npc.Y, p.Character!.X, p.Character.Y)).Take(1);
                }
                else if (spell.IsLinear)
                {
                    (int, int, int, int) line = (Direction)npc.Dir switch
                    {
                        Direction.Up => (npc.X, npc.X, npc.Y - spell.Range, npc.Y - 1),
                        Direction.Down => (npc.X, npc.X, npc.Y + 1, npc.Y + spell.Range),
                        Direction.Left => (npc.X - spell.Range, npc.X - 1, npc.Y, npc.Y),
                        _ => (npc.X + 1, npc.X + spell.Range, npc.Y, npc.Y),
                    };
                    var (x1, x2, y1, y2) = line;
                    targets = _sessions.PlayingOnMap(map).Where(p => p.Character!.X >= x1 && p.Character.X <= x2 && p.Character.Y >= y1 && p.Character.Y <= y2).ToList();
                    if (damage > 0 && targets.Any())
                    {
                        for (var ax = x1; ax <= x2; ax++)
                        {
                            for (var ay = y1; ay <= y2; ay++)
                            {
                                _packets.Animation(map, spell.SpellAnim, ax, ay);
                            }
                        }
                    }
                }
                else
                {
                    targets = Combat.InRangeOf(spell.Range, npc.X, npc.Y, v.X, v.Y) ? [victim] : [];
                }

                foreach (var target in targets.ToList())
                {
                    var t = target.Character!;
                    if (damage <= 0)
                    {
                        _packets.ActionMsg(map, "RESIST!", ChatColor.Pink, ActionMessageType.Scroll, t.X * 32, t.Y * 32);
                        continue;
                    }

                    _combat.NpcHitsPlayer(map, slot, target, damage);
                    if (!spell.IsLinear)
                    {
                        _packets.Animation(map, spell.SpellAnim, t.X, t.Y, TargetType.Player, target.Slot);
                    }

                    npc.SpellTimers[spellSlot] = GameLoop.Now + (spell.CooldownTime * 1000L);
                    if (spell.Duration > 0 && target.Character is not null)
                    {
                        OverTimeEffect.Add(target.Dots, spellNum, slot, TargetType.Npc, 0, GameLoop.Now);
                    }

                    if (target.Character is not null)
                    {
                        Stun(target, spellNum);
                    }
                }

                break;
        }
    }
}
