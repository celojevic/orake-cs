using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Orake.Common.Game;
using Orake.Common.Protocol;
using Orake.Common.Storage;
using Orake.Common.Text;
using Orake.GameServer.Content;
using Orake.GameServer.Networking;

namespace Orake.GameServer.World;

/// <summary>
/// Melee and ranged combat between players and NPCs, NPC deaths and drops, player death and respawn, and resource
/// gathering (VB6 modCombat: Try/Can/…AttackNpc/Player, NpcAttack…, KillPlayer, OnDeath, DropAll…, CheckResource).
/// Comments mark the VB6 bugs that were fixed and the quirks that were kept on purpose.
/// </summary>
public sealed partial class Combat
{
    /// <summary>Animation numbers used by combat.</summary>
    private const int CritAnimation = 6, DodgeAnimation = 7, ParryAnimation = 8, DeathAnimation = 10;
    private const int BloodyGloves = 1605;
    private const int GreenLuckyRing = 217, RedLuckyRing = 218;

    private readonly GameServerOptions _options;
    private readonly ClientSessions _sessions;
    private readonly GameContent _content;
    private readonly GameWorld _world;
    private readonly GamePackets _packets;
    private readonly PlayerStats _stats;
    private readonly Progression _progression;
    private readonly Inventory _inventory;
    private readonly MapItemService _mapItems;
    private readonly NpcService _npcs;
    private readonly PlayerPersistence _persistence;
    private readonly IBossKillCounter _bossKills;
    private readonly ILogger<Combat> _logger;

    public Combat(
        IOptions<GameServerOptions> options,
        ClientSessions sessions,
        GameContent content,
        GameWorld world,
        GamePackets packets,
        PlayerStats stats,
        Progression progression,
        Inventory inventory,
        MapItemService mapItems,
        NpcService npcs,
        PlayerPersistence persistence,
        IBossKillCounter bossKills,
        ILogger<Combat> logger)
    {
        _options = options.Value;
        _sessions = sessions;
        _content = content;
        _world = world;
        _packets = packets;
        _stats = stats;
        _progression = progression;
        _inventory = inventory;
        _mapItems = mapItems;
        _npcs = npcs;
        _persistence = persistence;
        _bossKills = bossKills;
        _logger = logger;
    }

    /// <summary>Warps a player (set by the world feature, which owns warping).</summary>
    public Action<ClientSession, int, int, int> Warp { get; set; } = (_, _, _, _) => { };

    // ---------------------------------------------------------------------------------------------
    // Chance rolls. VB6 used the Boolean result of the block roll as an amount (True = -1), so a block adds 1
    // damage; that is kept. Player dodge/parry and NPC parry always fail in VB6.
    // ---------------------------------------------------------------------------------------------

    private static bool Roll(int rate) => VbRandom.Rand(1, 100) <= rate;

    private int PlayerBlockAmount(ClientSession s) => Roll(_stats.Block(s)) ? -1 : 0;

    private bool PlayerCrits(ClientSession s) => Roll(_stats.Crit(s));

    private int NpcBlockAmount(int npcNum) => Roll(PlayerStats.CLng(_content.Npcs[npcNum].Stats[(int)Stat.Endurance] * 0.25)) ? -1 : 0;

    private bool NpcCrits(int npcNum) => Roll(PlayerStats.CLng(_content.Npcs[npcNum].Stats[(int)Stat.Attack] / 25.0));

    private bool NpcDodges(int npcNum) => Roll(PlayerStats.CLng(_content.Npcs[npcNum].Stats[(int)Stat.Endurance] / 8.0));

    public static bool InRangeOf(int range, int x1, int y1, int x2, int y2) => InRange(range, x1, y1, x2, y2);

    public bool IsPvpServer => _options.PvP;

    /// <summary>Spell damage from an NPC (VB6 calls <c>NpcAttackPlayer</c> directly).</summary>
    public void NpcHitsPlayer(int map, int slot, ClientSession victim, int damage) => NpcAttackPlayer(map, slot, victim, damage);

    /// <summary>Runs when a player dies, before items drop (trade and party cleanup; set by those services).</summary>
    public Action<ClientSession>? PlayerDying { get; set; }

    private static bool InRange(int range, int x1, int y1, int x2, int y2) =>
        PlayerStats.CLng(Math.Sqrt(Math.Pow(x1 - x2, 2) + Math.Pow(y1 - y2, 2))) <= range;

    // ---------------------------------------------------------------------------------------------
    // Packets
    // ---------------------------------------------------------------------------------------------

    private void Blood(int map, int x, int y)
    {
        var p = ClientSessions.Packet(ServerPacket.Blood, 12);
        p.WriteInt32(x);
        p.WriteInt32(y);
        _sessions.SendToMap(map, p);
    }

    private void Flash(int map, int target, bool isNpc)
    {
        var p = ClientSessions.Packet(ServerPacket.Flash, 9);
        p.WriteInt32(target);
        p.WriteByte(isNpc ? (byte)1 : (byte)0);
        _sessions.SendToMap(map, p);
    }

    private void NpcAttackAnimation(int map, int slot)
    {
        var p = ClientSessions.Packet(ServerPacket.NpcAttack, 8);
        p.WriteInt32(slot);
        _sessions.SendToMap(map, p);
    }

    public void PlayerAttackAnimation(ClientSession s)
    {
        var p = ClientSessions.Packet(ServerPacket.Attack, 12);
        p.WriteInt32(s.Slot);
        p.WriteInt32(0);
        _sessions.SendToMap(s.Map, p);
    }

    private void MapSound(int map, int x, int y, int entityType, int entityNum)
    {
        var p = ClientSessions.Packet(ServerPacket.Sound, 20);
        p.WriteInt32(x);
        p.WriteInt32(y);
        p.WriteInt32(entityType);
        p.WriteInt32(entityNum);
        _sessions.SendToMap(map, p);
    }

    /// <summary>VB6 <c>CreateProjectile</c>: a player shooter turns to face the target.</summary>
    public void Projectile(int map, int attacker, TargetType attackerType, int victim, TargetType victimType, int graphic, int rotateSpeed)
    {
        (int X, int Y) Position(int index, TargetType type) => type == TargetType.Player
            ? (_sessions[index]!.Character!.X, _sessions[index]!.Character!.Y)
            : (_npcs.On(map)[index].X, _npcs.On(map)[index].Y);

        var from = Position(attacker, attackerType);
        var to = Position(victim, victimType);
        var rotate = PlayerStats.CLng(Angle(from.X, from.Y, to.X, to.Y));
        if (attackerType == TargetType.Player && _sessions[attacker] is { } shooter)
        {
            if (attacker != victim || victimType != TargetType.Player)
            {
                shooter.Character!.Dir = rotate switch
                {
                    >= 315 and <= 360 or >= 0 and <= 45 => (byte)Direction.Up,
                    >= 225 and <= 315 => (byte)Direction.Left,
                    >= 135 and <= 225 => (byte)Direction.Down,
                    _ => (byte)Direction.Right,
                };
            }

            var dir = ClientSessions.Packet(ServerPacket.PlayerDir, 9);
            dir.WriteInt32(attacker);
            dir.WriteByte(shooter.Character!.Dir);
            _sessions.SendToMap(map, dir);
        }

        var p = ClientSessions.Packet(ServerPacket.CreateProjectile, 40);
        p.WriteInt32(attacker);
        p.WriteInt32((int)attackerType);
        p.WriteInt32(victim);
        p.WriteInt32((int)victimType);
        p.WriteInt32(graphic);
        p.WriteInt32(rotate);
        p.WriteInt32(rotateSpeed);
        p.WriteInt32(0);
        p.WriteInt32(0);
        _sessions.SendToMap(map, p);
    }

    /// <summary>VB6 <c>Engine_GetAngle</c> (degrees, 0/360 = up, clockwise); errors give 0 as in VB6.</summary>
    public static double Angle(int cx, int cy, int tx, int ty)
    {
        if (cy == ty)
        {
            return cx < tx ? 90 : 270;
        }

        if (cx == tx)
        {
            return cy > ty ? 360 : 180;
        }

        if (cy == 0)
        {
            return 0;
        }

        var sideC = Math.Sqrt(Math.Pow(Math.Abs(tx - cx), 2) + Math.Pow(Math.Abs(ty - cy), 2));
        var sideA = Math.Sqrt(Math.Pow(Math.Abs(tx - cx), 2) + Math.Pow(ty, 2));
        var v = (Math.Pow(sideA, 2) - Math.Pow(cy, 2) - Math.Pow(sideC, 2)) / (cy * sideC * -2);
        var root = Math.Sqrt((-v * v) + 1);
        if (double.IsNaN(root) || root == 0)
        {
            return 0;
        }

        var angle = (Math.Atan(-v / root) + 1.5708) * 57.29583;
        return tx < cx ? 360 - angle : angle;
    }

    // ---------------------------------------------------------------------------------------------
    // NPC attacks player
    // ---------------------------------------------------------------------------------------------

    /// <summary>VB6 <c>CanNpcAttackPlayer</c>: adjacent (or within a big NPC's reach), 1 second between attacks.</summary>
    private bool CanNpcAttackPlayer(int map, int slot, ClientSession target)
    {
        var npc = _npcs.On(map)[slot];
        if (!npc.IsAlive || npc.Vitals[(int)Vital.Hp] <= 0 || GameLoop.Now < npc.AttackTimer + 1000 || target.GettingMap || target.InDeath)
        {
            return false;
        }

        npc.AttackTimer = GameLoop.Now;
        var c = target.Character!;
        var (sprX, sprY) = _npcs.SpriteSize(npc);
        if (sprX >= 1 || sprY >= 1)
        {
            return (Direction)npc.Dir switch
            {
                Direction.Down => Math.Abs(npc.Y - c.Y) <= sprX && Math.Abs(c.X - npc.X) <= sprX,
                Direction.Up => Math.Abs(npc.Y - c.Y) <= sprY && Math.Abs(c.X - npc.X) <= sprX,
                _ => Math.Abs(c.Y - npc.Y) <= sprY / 2 && Math.Abs(c.X - npc.X) <= sprX,
            };
        }

        return NpcService.IsOneBlockAway(c.X, c.Y, npc.X, npc.Y);
    }

    private bool CanNpcShootPlayer(int map, int slot, ClientSession target)
    {
        var npc = _npcs.On(map)[slot];
        if (!npc.IsAlive || npc.Vitals[(int)Vital.Hp] <= 0 || GameLoop.Now < npc.AttackTimer + 1000 || target.GettingMap)
        {
            return false;
        }

        npc.AttackTimer = GameLoop.Now;
        return InRange(_content.Npcs[npc.Num].ProjectileRange, npc.X, npc.Y, target.Character!.X, target.Character.Y);
    }

    /// <summary>VB6 <c>TryNpcAttackPlayer</c> / <c>TryNpcShootPlayer</c>.</summary>
    public void TryNpcAttackPlayer(int map, int slot, ClientSession target, bool ranged)
    {
        if (target.Character is null || !(ranged ? CanNpcShootPlayer(map, slot, target) : CanNpcAttackPlayer(map, slot, target)))
        {
            return;
        }

        var npc = _npcs.On(map)[slot];
        var npcNum = npc.Num;
        if (ranged)
        {
            Projectile(map, slot, TargetType.Npc, target.Slot, TargetType.Player, _content.Npcs[npcNum].Projectile, _content.Npcs[npcNum].Rotation);
        }

        var damage = _npcs.Damage(npcNum);
        damage -= PlayerBlockAmount(target);
        damage -= VbRandom.Rand(1, _stats.Stat(target, Stat.Endurance) * 2);
        damage = VbRandom.Rand(1, damage);

        // VB6 rolled the crit with the player's slot number as the NPC number.
        if (NpcCrits(npcNum))
        {
            damage = PlayerStats.CLng(damage * 1.5);
            _packets.ActionMsg(map, "Critical!", ChatColor.BrightCyan, ActionMessageType.Scroll, npc.X * 32, npc.Y * 32);
            _packets.Animation(map, CritAnimation, target.Character.X, target.Character.Y, TargetType.Player, target.Slot);
        }

        if (damage > 0)
        {
            NpcAttackPlayer(map, slot, target, damage);
        }
    }

    /// <summary>VB6 <c>NpcAttackPlayer</c>.</summary>
    private void NpcAttackPlayer(int map, int slot, ClientSession victim, int damage)
    {
        var npc = _npcs.On(map)[slot];
        var definition = _content.Npcs[npc.Num];
        var c = victim.Character!;
        NpcAttackAnimation(map, slot);

        damage -= _stats.PDef(victim);
        if (damage <= 0)
        {
            return;
        }

        npc.StopRegen = true;
        npc.StopRegenTimer = GameLoop.Now;
        c.TenSecondLogoutTimer = 10;
        ClientSessions.SendTo(victim, ClientSessions.Packet(ServerPacket.Delay, 4));

        // Endurance experience for taking hits. VB6 divided an unset variable when the player out-levels the NPC,
        // so that case gives nothing; kept because it decides the endurance training balance.
        int exp;
        var level = PlayerStats.TotalLevel(victim);
        if (level > definition.Level)
        {
            exp = 0;
        }
        else
        {
            var difference = definition.Level - level;
            exp = difference <= 20
                ? (int)Math.Round(damage / 9.0 * difference, MidpointRounding.ToEven)
                : (int)Math.Round(damage * (difference / 9.0), MidpointRounding.ToEven);
        }

        if (exp < 0)
        {
            exp = 1;
        }

        if (c.Map is not (177 or 178))
        {
            _progression.GiveExperience(victim, Stat.Endurance, exp);
        }

        _packets.ActionMsg(map, "-" + damage, ChatColor.BrightRed, ActionMessageType.Scroll, c.X * 32, c.Y * 32);
        Blood(map, c.X, c.Y);
        _packets.Animation(map, definition.Animation, c.X, c.Y, TargetType.Player, victim.Slot);
        MapSound(map, c.X, c.Y, 3, npc.Num);
        Flash(map, victim.Slot, isNpc: false);

        if (damage >= c.Vitals[(int)Vital.Hp])
        {
            KillPlayer(victim, null, TargetType.Npc);
            _packets.PlayerMsg(victim, $"You have been killed by {VbString.Trim(definition.Name)}.", ChatColor.BrightRed);
            npc.Target = 0;
            npc.TargetType = TargetType.None;
            return;
        }

        _progression.SetVital(victim, Vital.Hp, c.Vitals[(int)Vital.Hp] - damage);
        _packets.Vital(victim, Vital.Hp);
        PartyVitals?.Invoke(victim);
        victim.StopRegen = true;
        victim.StopRegenTimer = GameLoop.Now;

        if (victim.InCounter > 0)
        {
            var counter = PlayerStats.CLng(damage * (victim.InCounter / 100.0));
            victim.InCounter = 0;
            if (counter > 0)
            {
                PlayerAttackNpc(victim, slot, counter, spec: false, Stat.Attack, isCounter: true);
            }
        }
    }

    // ---------------------------------------------------------------------------------------------
    // NPC attacks NPC
    // ---------------------------------------------------------------------------------------------

    public void TryNpcAttackNpc(int map, int attacker, int victim, bool ranged)
    {
        var npcs = _npcs.On(map);
        var a = npcs[attacker];
        var v = npcs[victim];
        if (!a.IsAlive || !v.IsAlive || a.Vitals[(int)Vital.Hp] <= 0 || v.Vitals[(int)Vital.Hp] <= 0 || GameLoop.Now < a.AttackTimer + 1000)
        {
            return;
        }

        a.AttackTimer = GameLoop.Now;
        var canHit = ranged
            ? InRange(_content.Npcs[a.Num].ProjectileRange, a.X, a.Y, v.X, v.Y)
            : NpcService.IsOneBlockAway(v.X, v.Y, a.X, a.Y);
        if (!canHit)
        {
            return;
        }

        if (ranged)
        {
            Projectile(map, attacker, TargetType.Npc, victim, TargetType.Npc, _content.Npcs[a.Num].Projectile, _content.Npcs[a.Num].Rotation);
        }

        if (NpcDodges(v.Num))
        {
            _packets.ActionMsg(map, "Dodge!", ChatColor.Pink, ActionMessageType.Scroll, v.X * 32, v.Y * 32);
            return;
        }

        var damage = _npcs.Damage(a.Num);
        damage -= NpcBlockAmount(v.Num);
        damage -= VbRandom.Rand(1, _content.Npcs[v.Num].Stats[(int)Stat.Endurance] * 2);
        damage = VbRandom.Rand(1, damage);
        if (NpcCrits(a.Num))
        {
            damage = PlayerStats.CLng(damage * 1.5);
            _packets.ActionMsg(map, "Critical!", ChatColor.BrightCyan, ActionMessageType.Scroll, a.X * 32, a.Y * 32);
            _packets.Animation(map, CritAnimation, v.X, v.Y, TargetType.Npc, victim);
        }

        if (damage > 0)
        {
            NpcAttackNpc(map, attacker, victim, damage);
        }
    }

    /// <summary>VB6 <c>NpcAttackNPC</c>. (VB6 subtracted the defence of the player whose slot number matched the NPC.)</summary>
    private void NpcAttackNpc(int map, int attacker, int victim, int damage)
    {
        var npcs = _npcs.On(map);
        var a = npcs[attacker];
        var v = npcs[victim];
        NpcAttackAnimation(map, attacker);
        damage -= _npcs.PDef(v.Num);
        if (damage <= 0)
        {
            return;
        }

        a.StopRegen = true;
        a.StopRegenTimer = GameLoop.Now;
        _packets.ActionMsg(map, "-" + damage, ChatColor.BrightRed, ActionMessageType.Scroll, v.X * 32, v.Y * 32);
        Blood(map, v.X, v.Y);
        _packets.Animation(map, _content.Npcs[a.Num].Animation, v.X, v.Y, TargetType.Npc, victim);
        MapSound(map, v.X, v.Y, 3, a.Num);
        Flash(map, victim, isNpc: true);

        if (damage >= v.Vitals[(int)Vital.Hp])
        {
            var definition = _content.Npcs[v.Num];
            for (var n = 1; n <= GameConstants.MaxNpcDrops; n++)
            {
                if (definition.DropItem[n] > 0 && Random.Shared.NextDouble() <= definition.DropChance[n])
                {
                    _mapItems.Spawn(definition.DropItem[n], definition.DropItemValue[n], map, v.X, v.Y);
                }
            }

            _packets.Animation(map, DeathAnimation, v.X, v.Y);
            _npcs.Remove(map, victim, startRespawnTimer: true);
        }
        else
        {
            v.Vitals[(int)Vital.Hp] -= damage;
            v.TargetType = TargetType.Npc;
            v.Target = attacker;
            if (_content.Npcs[v.Num].Behaviour == (byte)NpcBehaviour.Guard)
            {
                foreach (var guard in npcs.Skip(1).Where(n => n.Num == v.Num))
                {
                    guard.Target = attacker;
                    guard.TargetType = TargetType.Npc;
                }
            }

            v.StopRegen = true;
            v.StopRegenTimer = GameLoop.Now;
            _npcs.SendVitals(map, victim);
        }

        a.AttackTimer = GameLoop.Now;
    }

    // ---------------------------------------------------------------------------------------------
    // Player attacks NPC
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// VB6 <c>CanPlayerAttackNpc</c> (melee): the NPC must be in front of the player. Talking to friendly NPCs goes
    /// through here too (<see cref="TalkToNpc"/>).
    /// </summary>
    public bool CanPlayerAttackNpc(ClientSession attacker, int slot, bool isSpell = false)
    {
        var c = attacker.Character!;
        if (c.Map is <= 0 or > GameConstants.MaxMaps)
        {
            return false;
        }

        var map = c.Map;
        var npc = _npcs.On(map)[slot];
        if (!npc.IsAlive)
        {
            return false;
        }

        var definition = _content.Npcs[npc.Num];
        var behaviour = (NpcBehaviour)definition.Behaviour;
        if (npc.Vitals[(int)Vital.Hp] <= 0 && behaviour is not (NpcBehaviour.Friendly or NpcBehaviour.Shopkeeper or NpcBehaviour.DeathmatchTrainer))
        {
            return false;
        }

        if (isSpell)
        {
            return CanSpellHitNpc(attacker, map, slot, definition, behaviour);
        }

        var (sprX, sprY) = _npcs.SpriteSize(npc);
        var inReach = false;
        if (sprX > 1 || sprY > 1)
        {
            inReach = (Direction)c.Dir switch
            {
                Direction.Up => npc.Y <= c.Y - (sprY * 0.5) && c.Y - npc.Y <= sprY && c.X >= npc.X - (sprX * 0.5) && c.X <= npc.X + (sprX * 0.5),
                Direction.Down => npc.Y >= c.Y + (sprY * 0.5) && npc.Y - c.Y <= sprY && c.X >= npc.X - (sprX * 0.5) && c.X <= npc.X + (sprX * 0.5),
                Direction.Left => npc.X <= c.X - (sprX * 0.5) && c.X - npc.X <= sprX && c.Y >= npc.Y - (sprY * 0.5) && c.Y <= npc.Y + (sprY * 0.5),
                _ => npc.X >= c.X + (sprX * 0.5) && npc.X - c.X <= sprX && c.Y >= npc.Y - (sprY * 0.5) && c.Y <= npc.Y + (sprY * 0.5),
            };
        }

        if (!inReach)
        {
            (int X, int Y) front = (Direction)c.Dir switch
            {
                Direction.Up => (npc.X, npc.Y + 1),
                Direction.Down => (npc.X, npc.Y - 1),
                Direction.Left => (npc.X + 1, npc.Y),
                _ => (npc.X - 1, npc.Y),
            };

            if (front.X != c.X || front.Y != c.Y)
            {
                return false;
            }
        }

        for (var s = 1; s <= GameConstants.StatCount; s++)
        {
            if (PlayerStats.RawStat(attacker, (Stat)s) < definition.StatReq[s])
            {
                // VB6 messages, including the missing space ("Attack level5 required.").
                _packets.BattleMsg(attacker, (Stat)s == Stat.Kills
                    ? $"{definition.StatReq[s]} player kills required."
                    : $"{(Stat)s} level{definition.StatReq[s]} required.", ChatColor.BrightRed);
                return false;
            }
        }

        switch (behaviour)
        {
            case NpcBehaviour.DeathmatchTrainer:
                if (!attacker.DidTalkToDmTrainer)
                {
                    _packets.PlayerMsg(attacker, "Welcome to the Deathmatch Trainer!", ChatColor.BrightCyan);
                }

                attacker.DidTalkToDmTrainer = true;
                var trainer = ClientSessions.Packet(ServerPacket.DMTrainer, 8);
                trainer.WriteInt32(1);
                ClientSessions.SendTo(attacker, trainer);
                return false;

            case NpcBehaviour.Friendly:
            case NpcBehaviour.Shopkeeper:
                TalkToNpc?.Invoke(attacker, map, slot);
                return false;
        }

        var allowed = true;
        if ((MapMoral)_content.Maps[map].Moral == MapMoral.NpcSingle)
        {
            if (npc.SingleAttacker > 0 && npc.SingleAttacker != attacker.Slot
                && (attacker.InParty == 0 || _sessions[npc.SingleAttacker] is not { } owner || owner.InParty != attacker.InParty))
            {
                _packets.BattleMsg(attacker, "You must wait a few seconds!", ChatColor.BrightRed);
                allowed = false;
            }
            else if (npc.SingleAttacker == 0)
            {
                npc.SingleAttacker = attacker.Slot;
                npc.SingleAttackTimer = GameLoop.Now;
            }
        }

        if (allowed)
        {
            attacker.TargetType = TargetType.Npc;
            attacker.Target = slot;
            _packets.Target(attacker);
        }

        if (VbString.TrimToNull(definition.AttackSay).Length > 0)
        {
            _packets.ChatBubble(map, slot, TargetType.Npc, VbString.Trim(definition.AttackSay), ChatColor.White);
        }

        return allowed;
    }

    /// <summary>VB6 <c>TryPlayerAttackNpc</c>: rolls damage for a melee (or rage) hit.</summary>
    public bool TryPlayerAttackNpc(ClientSession attacker, int slot, bool spec)
    {
        if (attacker.Character is not { } c || !CanPlayerAttackNpc(attacker, slot))
        {
            return false;
        }

        var map = c.Map;
        var npc = _npcs.On(map)[slot];
        var npcNum = npc.Num;
        var weaponNum = c.Equipment[(int)EquipmentSlot.Weapon];
        var weapon = weaponNum > 0 ? _content.Items[weaponNum] : null;

        if (weapon is { Ammo: > 0 })
        {
            if (_inventory.HasItem(attacker, weapon.Ammo) == 0)
            {
                _packets.PlayerMsg(attacker, "Out of ammunition!", ChatColor.BrightRed);
                return true;
            }

            _inventory.Take(attacker, weapon.Ammo, 1);
        }

        if (NpcDodges(npcNum))
        {
            _packets.ActionMsg(map, "Dodge!", ChatColor.Pink, ActionMessageType.Scroll, npc.X * 32, npc.Y * 32);
            _packets.Animation(map, DodgeAnimation, npc.X, npc.Y, TargetType.Npc, slot);
            if (spec && weapon is not null && weapon.BarCost <= c.Spec)
            {
                c.Spec = (byte)(c.Spec - weapon.BarCost);
                _packets.SpecBar(attacker);
            }

            return true;
        }

        if (spec && weapon is not null)
        {
            if (weapon.BarCost > c.Spec)
            {
                spec = false;
            }
            else
            {
                attacker.InSpec = 1;
                attacker.CurrentSpec++;
                attacker.SpecTimer = GameLoop.Now + weapon.SpecSpeed;
                c.Spec = (byte)(c.Spec - weapon.BarCost);
                _packets.SpecBar(attacker);
            }
        }

        // Rage attacks temporarily raise the base Attack/Archery stats while the damage is computed.
        var bonus = spec && weapon is not null;
        if (bonus)
        {
            c.Stats[(int)Stat.Attack] += Math.Max(weapon!.StrBonus2, 0);
            c.Stats[(int)Stat.Archery] += Math.Max(weapon.ArchBonus2, 0);
        }

        var damage = _stats.Damage(attacker, Stat.Attack);
        if (bonus)
        {
            c.Stats[(int)Stat.Attack] -= Math.Max(weapon!.StrBonus2, 0);
            c.Stats[(int)Stat.Archery] -= Math.Max(weapon.ArchBonus2, 0);
        }

        damage -= VbRandom.Rand(1, _content.Npcs[npcNum].Stats[(int)Stat.Endurance] * 2);
        damage = VbRandom.Rand(PlayerStats.CLng(damage / 5.0), damage) + 1;

        if (PlayerCrits(attacker))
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
                Spells.ItemCastSpellAoE(attacker, spellNum, slot, TargetType.Npc);
                return true;
            }

            if ((WeaponType)weapon.WeaponType == WeaponType.Magic)
            {
                damage = PlayerStats.CLng(damage + (((_stats.Stat(attacker, Stat.Sorcery) * 1.5) + spell.Vital) * 1.35));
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
            _packets.BattleMsg(attacker, "Your attack does nothing.", ChatColor.BrightRed);
            return true;
        }

        var stat = weapon is null ? Stat.Attack : (WeaponType)weapon.WeaponType switch
        {
            WeaponType.Magic => Stat.Sorcery,
            WeaponType.Archery => Stat.Archery,
            _ => Stat.Attack,
        };

        PlayerAttackNpc(attacker, slot, damage, spec, stat, spellNum: spellNum);
        return true;
    }

    /// <summary>VB6 <c>PlayerAttackNpc</c>: applies damage, experience, drops and the NPC's death.</summary>
    public void PlayerAttackNpc(ClientSession attacker, int slot, int damage, bool spec, Stat stat, int spellNum = 0, bool overTime = false, bool isCounter = false)
    {
        var c = attacker.Character;
        if (c is null || damage < 0 || c.Map is < 1 or > GameConstants.MaxMaps)
        {
            return;
        }

        var map = c.Map;
        var npc = _npcs.On(map)[slot];
        var npcNum = npc.Num;
        if (npcNum < 1 || npcNum >= _content.Npcs.Length)
        {
            return;
        }

        var definition = _content.Npcs[npcNum];
        var weaponNum = c.Equipment[(int)EquipmentSlot.Weapon];
        var weapon = weaponNum > 0 ? _content.Items[weaponNum] : null;
        var noExp = false;
        if (weapon is not null)
        {
            if (weapon.IsPvpArmor > 0 && !_options.PvP)
            {
                _packets.PlayerMsg(attacker, "Your weapon is for PvP only!", ChatColor.Red);
                return;
            }

            noExp = weapon.Data3 > 0;
        }

        if (spec)
        {
            if (weapon is null)
            {
                spec = false;
            }
            else if (weapon.BarCost > c.Spec)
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
                c.Spec = (byte)(c.Spec - weapon.BarCost);
                _packets.SpecBar(attacker);
            }
        }

        attacker.StopRegen = true;
        attacker.StopRegenTimer = GameLoop.Now;

        if (spellNum > 0 || overTime)
        {
            noExp |= _content.Spells[spellNum].GiveExp == 1;
        }
        else if (weapon is not null && (WeaponType)weapon.WeaponType == WeaponType.NewType)
        {
            noExp = true;
        }

        var exp = 0;
        if (isCounter)
        {
            stat = Stat.Endurance;
            exp = damage;
        }

        switch (stat)
        {
            case Stat.Attack: damage -= _npcs.PDef(npcNum); exp = damage; break;
            case Stat.Sorcery: damage -= _npcs.MDef(npcNum); exp = damage; break;
            case Stat.Archery: damage -= _npcs.RDef(npcNum); exp = damage; break;
        }

        if (damage < 0)
        {
            damage = 1;
        }

        if (VbString.TrimToNull(definition.AttackSay).Length > 0)
        {
            _packets.ChatBubble(map, slot, TargetType.Npc, VbString.Trim(definition.AttackSay), ChatColor.White);
        }

        var levelGap = PlayerStats.TotalLevel(attacker) - definition.Level;
        if (levelGap < -4)
        {
            exp = (int)Math.Round(exp * definition.Level / 5.0, MidpointRounding.ToEven);
        }
        else if (levelGap > 4)
        {
            exp = (int)Math.Round(exp / (double)PlayerStats.TotalLevel(attacker) * 5, MidpointRounding.ToEven);
        }

        if (exp < 0)
        {
            exp = 1;
        }

        if (!noExp)
        {
            _progression.GiveExperience(attacker, stat, exp);
        }

        _packets.ActionMsg(map, "-" + damage, isCounter ? ChatColor.Yellow : ChatColor.BrightRed, ActionMessageType.Scroll, npc.X * 32, npc.Y * 32);
        Blood(map, npc.X, npc.Y);

        if (spellNum > 0 || overTime)
        {
            _packets.Animation(map, _content.Spells[spellNum].SpellAnim, npc.X, npc.Y, TargetType.Npc, slot);
            MapSound(map, npc.X, npc.Y, 5, spellNum);
        }
        else
        {
            if (spec && weapon is not null)
            {
                if (weapon.AnimationAtt > 0)
                {
                    _packets.Animation(map, weapon.AnimationAtt, c.X, c.Y);
                }

                if (weapon.AnimationVic > 0)
                {
                    _packets.Animation(map, weapon.AnimationVic, npc.X, npc.Y);
                }
            }

            if (weapon is { CastSpell: > 0 } && weapon.CastSpell < _content.Spells.Length)
            {
                _packets.Animation(map, _content.Spells[weapon.CastSpell].SpellAnim, npc.X, npc.Y, TargetType.Npc, slot);
            }

            if (spec && weapon is { Projectiles: > 0 })
            {
                FireProjectile(attacker, (Direction)c.Dir, damage, 30, spec);
            }
        }

        Flash(map, slot, isNpc: true);

        if (damage >= npc.Vitals[(int)Vital.Hp])
        {
            KillNpc(attacker, map, slot, definition);
        }
        else
        {
            npc.Vitals[(int)Vital.Hp] -= damage;
            npc.TargetType = TargetType.Player;
            npc.Target = attacker.Slot;
            if (definition.Behaviour == (byte)NpcBehaviour.Guard)
            {
                foreach (var guard in _npcs.On(map).Skip(1).Where(n => n.Num == npc.Num))
                {
                    guard.Target = attacker.Slot;
                    guard.TargetType = TargetType.Player;
                }
            }

            GainRage(attacker);
            npc.StopRegen = true;
            npc.StopRegenTimer = GameLoop.Now;
            if (spellNum > 0 && !overTime)
            {
                var spell = _content.Spells[spellNum];
                if (spell.StunDuration > 0)
                {
                    npc.StunDuration = spell.StunDuration;
                    npc.StunTimer = GameLoop.Now;
                }

                if (spell.Duration > 0)
                {
                    if ((SpellType)spell.Type is SpellType.HealHp or SpellType.HealMp)
                    {
                        OverTimeEffect.Add(npc.Hots, spellNum, attacker.Slot, TargetType.Player, stat, GameLoop.Now);
                    }
                    else
                    {
                        OverTimeEffect.Add(npc.Dots, spellNum, attacker.Slot, TargetType.Player, stat, GameLoop.Now);
                    }
                }
            }

            _npcs.SendVitals(map, slot);
        }
    }

    private void GainRage(ClientSession attacker)
    {
        var c = attacker.Character!;
        c.Spec = (byte)Math.Min(c.Spec + 2, 100);
        _packets.SpecBar(attacker);
    }

    private void KillNpc(ClientSession killer, int map, int slot, NpcDefinition definition)
    {
        var npc = _npcs.On(map)[slot];
        var npcNum = npc.Num;

        // In a party each drop is rolled for a random member (with their luck) and announced to the party.
        var party = PartyOf?.Invoke(killer);
        for (var n = 1; n <= GameConstants.MaxNpcDrops; n++)
        {
            if (definition.DropItem[n] <= 0)
            {
                continue;
            }

            var winner = party is { Count: > 0 } ? party[VbRandom.Rand(1, party.Count) - 1] : killer;
            if (Random.Shared.NextDouble() <= definition.DropChance[n] * DropChanceMultiplier(winner))
            {
                _mapItems.Spawn(definition.DropItem[n], definition.DropItemValue[n], map, npc.X, npc.Y, winner.Name);
                if (party is { Count: > 0 })
                {
                    PartyMessage?.Invoke(killer, $"{winner.Name} Won {_inventory.ItemName(definition.DropItem[n])}!", ChatColor.Red);
                }
            }
        }

        if (definition.IsBoss == 1)
        {
            _ = AnnounceBossKillAsync(killer, npcNum, VbString.Trim(definition.Name));
        }

        _packets.Animation(map, DeathAnimation, npc.X, npc.Y);
        NpcTriggerEvent?.Invoke(killer, definition.TriggerEvent);

        if (definition.Stage2Npc2 is > 0 and <= GameConstants.MaxMapNpcs && !_npcs.On(map)[definition.Stage2Npc2].IsAlive)
        {
            _npcs.Spawn(definition.Stage2Npc2, map, autoSpawn: true);
        }

        if (definition.Stage2Npc > 0 && definition.Stage2Npc < _content.Npcs.Length)
        {
            npc.Num = definition.Stage2Npc;
            npc.Vitals[(int)Vital.Hp] = _content.Npcs[definition.Stage2Npc].Hp;
            _npcs.SendSpawn(map, slot);
            _npcs.SendVitals(map, slot);
        }
        else
        {
            _npcs.Remove(map, slot, startRespawnTimer: true);
        }

        NpcKilled?.Invoke(killer, npcNum);
        GainRage(killer);
    }

    private async Task AnnounceBossKillAsync(ClientSession killer, int npcNum, string bossName)
    {
        try
        {
            var count = await _bossKills.AddKillAsync(npcNum, killer.Name);
            if (_sessions.IsCurrent(killer))
            {
                _packets.PlayerMsg(killer, $"{bossName} has been slain by you. Kill count: {count}", ChatColor.Magenta);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to record a boss kill");
        }
    }

    /// <summary>The killer's party members (set by the party service).</summary>
    public Func<ClientSession, IReadOnlyList<ClientSession>>? PartyOf { get; set; }

    /// <summary>A message to the player's party (set by the party service).</summary>
    public Action<ClientSession, string, ChatColor>? PartyMessage { get; set; }

    /// <summary>Starts an NPC's "on death" event (set by the event service).</summary>
    public Action<ClientSession, int>? NpcTriggerEvent { get; set; }

    /// <summary>
    /// VB6 <c>GetPlayerDropChanceMulti</c>: a lucky ring raises drop chances, plus 0.5% for each party member on the
    /// same map wearing one. (VB6 checked player slots 1-4 instead of the party's members.)
    /// </summary>
    private double DropChanceMultiplier(ClientSession s)
    {
        static bool Lucky(int ring) => ring is GreenLuckyRing or RedLuckyRing;
        var ring = s.Character!.Equipment[(int)EquipmentSlot.Ring];
        if (!Lucky(ring))
        {
            return 1;
        }

        var partyBonus = (PartyOf?.Invoke(s) ?? [])
            .Count(m => m != s && m.Map == s.Map && Lucky(m.Character!.Equipment[(int)EquipmentSlot.Ring])) * 0.005;
        return (ring == GreenLuckyRing ? 1.02 : 1.04) + partyBonus;
    }

    // ---------------------------------------------------------------------------------------------
    // Death
    // ---------------------------------------------------------------------------------------------

    /// <summary>VB6 <c>KillPlayer</c>: drops items by map/PvP rules and lies the player down for 5 seconds.</summary>
    public void KillPlayer(ClientSession victim, ClientSession? killer, TargetType killerType)
    {
        var c = victim.Character!;
        PlayerDying?.Invoke(victim);

        if (c.Map != 131)
        {
            if (_content.Maps[c.Map].LoseItems == 1)
            {
                // "Keep items" maps: only items flagged to drop on death.
                for (var i = 1; i <= GameConstants.MaxPlayerInventory; i++)
                {
                    var itemNum = c.Inventory[i].ItemNum;
                    if (_inventory.IsValidItem(itemNum) && _content.Items[itemNum].CanDropOnDeath > 0)
                    {
                        _inventory.Drop(victim, i, c.Inventory[i].Value, killer);
                    }
                }

                if (_options.PvP)
                {
                    DropAll(victim, killer, keepSwordAndShield: false);
                }
            }
            else
            {
                DropAll(victim, killer, keepSwordAndShield: !_options.PvP && c.PK != 1);
                for (var i = 1; i <= GameConstants.MaxPlayerInventory; i++)
                {
                    if (c.Inventory[i].ItemNum is Inventory.BlueFlag or Inventory.RedFlag)
                    {
                        _inventory.Drop(victim, i, c.Inventory[i].Value, killer);
                    }
                }
            }
        }

        victim.InDeath = true;
        victim.DeathTimer = GameLoop.Now + 5000;
        SendPlayerDead(victim);
        victim.Target = killer?.Slot ?? 0;
        victim.TargetType = killerType;
        _progression.SetVital(victim, Vital.Hp, 0);
        _packets.Vital(victim, Vital.Hp);
        _persistence.SaveAccount(victim);
    }

    private void SendPlayerDead(ClientSession player)
    {
        _sessions.SendToMapBut(player, player.Map, _packets.PlayerDead(player));
        ClientSessions.SendTo(player, _packets.PlayerDead(player));
    }

    /// <summary>
    /// VB6 <c>DropAllItems</c> / <c>DropAllButSword</c>. Both drop the whole inventory. Their equipment step looked up
    /// <c>Item(slot)</c> (the item whose number equals the equipment slot) instead of the equipped item, so it rarely
    /// did anything; that is reproduced as is because it decides what players lose on death.
    /// </summary>
    private void DropAll(ClientSession victim, ClientSession? killer, bool keepSwordAndShield)
    {
        var c = victim.Character!;
        DropInventory();

        var protectedItem = false;
        for (var slot = 1; slot <= GameConstants.EquipmentCount; slot++)
        {
            var itemNum = c.Equipment[slot];
            if (_inventory.IsValidItem(itemNum) && _content.Items[itemNum].ProtectEq >= 1)
            {
                _inventory.Unequip(victim, slot);
                protectedItem = true;
                break;
            }
        }

        if (!protectedItem)
        {
            for (var slot = 1; slot <= GameConstants.EquipmentCount; slot++)
            {
                if (!_inventory.IsValidItem(slot) || _content.Items[slot].BindType == 0)
                {
                    continue;
                }

                if (!keepSwordAndShield)
                {
                    _inventory.Unequip(victim, slot);
                }
                else if (slot is 1 or 7)
                {
                    _inventory.Unequip(victim, slot + 1); // VB6 skipped ahead to the next slot and unequipped that
                    slot++;
                }
                else
                {
                    _inventory.Unequip(victim, slot);
                    _inventory.Unequip(victim, slot); // VB6 called this twice
                }
            }
        }

        DropInventory();

        void DropInventory()
        {
            for (var i = 1; i <= GameConstants.MaxPlayerInventory; i++)
            {
                if (c.Inventory[i].ItemNum > 0)
                {
                    _inventory.Drop(victim, i, c.Inventory[i].Value, killer);
                }
            }
        }
    }

    /// <summary>VB6 <c>OnDeath</c>: respawn at the map's boot point, the character's, or the start, at full health.</summary>
    public void Respawn(ClientSession session)
    {
        var c = session.Character!;
        Respawning?.Invoke(session);
        _progression.SetVital(session, Vital.Hp, 0);
        _packets.Animation(c.Map, DeathAnimation, c.X, c.Y);
        c.Dir = (byte)Direction.Down;

        var map = _content.Maps[c.Map];
        if (map.BootMap > 0)
        {
            Warp(session, map.BootMap, map.BootX, map.BootY);
        }
        else if (c.BootMap > 0)
        {
            Warp(session, c.BootMap, c.BootX, c.BootY);
        }
        else
        {
            Warp(session, Features.WorldFeature.StartMap, Features.WorldFeature.StartX, Features.WorldFeature.StartY);
        }

        OverTimeEffect.ClearAll(session.Dots);
        OverTimeEffect.ClearAll(session.Hots);
        session.SpellBufferSpell = 0;
        session.Target = 0;
        session.TargetType = TargetType.None;
        session.InDeath = false;
        session.DeathTimer = 0;
        SendPlayerDead(session);
        ClientSessions.SendTo(session, ClientSessions.Packet(ServerPacket.ClearSpellBuffer, 4));
        _progression.SetVital(session, Vital.Hp, _stats.MaxVital(session, Vital.Hp));
        _progression.SetVital(session, Vital.Mp, _stats.MaxVital(session, Vital.Mp));
        _packets.Vital(session, Vital.Hp);
        _packets.Vital(session, Vital.Mp);
        if (c.PK == 1)
        {
            c.PK = 0;
        }

        _sessions.SendToMap(c.Map, _packets.PlayerData(session));
        _persistence.SaveAccount(session);
    }

    // ---------------------------------------------------------------------------------------------
    // Resources
    // ---------------------------------------------------------------------------------------------

    private static readonly Stat[] ResourceSkills = [0, Stat.Woodcutting, Stat.Mining, Stat.Fishing, Stat.Alchemy, Stat.Gathering, Stat.Dungeon, Stat.Slayer];

    private static readonly string[] ResourceVerbs =
    [
        "", "to swing your axe here!", "to swing your pickaxe here!", "to fish here!", "to alchemize this!",
        "to gather here!", "to use this!", "to use this!",
    ];

    /// <summary>
    /// VB6 <c>CheckResource</c>: hitting a resource tile with the right tool. Returns true if the tile was a resource.
    /// (As in VB6, tiles on the outermost row/column can't be harvested.)
    /// </summary>
    public bool HitResource(ClientSession session, int x, int y)
    {
        var c = session.Character!;
        var map = _content.Maps[c.Map];
        if (x >= map.MaxX || y >= map.MaxY || x <= 0 || y <= 0 || map.Tiles[x, y].Type != (byte)TileType.Resource)
        {
            return false;
        }

        var nodes = _world.Resources[c.Map];
        var nodeIndex = Array.FindLastIndex(nodes, n => n.X == x && n.Y == y);
        var resourceNum = map.Tiles[x, y].Data1;
        if (nodeIndex <= 0 || resourceNum <= 0 || resourceNum >= _content.Resources.Length)
        {
            return false;
        }

        var node = nodes[nodeIndex];
        var resource = _content.Resources[resourceNum];
        var weaponNum = c.Equipment[(int)EquipmentSlot.Weapon];
        if (weaponNum <= 0)
        {
            _packets.BattleMsg(session, "You need a tool to interact with this resource.", ChatColor.BrightRed);
            return true;
        }

        if (_content.Items[weaponNum].Data3 != resource.ToolRequired)
        {
            _packets.BattleMsg(session, "You have the wrong type of tool equipped.", ChatColor.BrightRed);
            return true;
        }

        if (resource.ResourceType is >= 1 and <= 7 && PlayerStats.RawStat(session, ResourceSkills[resource.ResourceType]) < resource.LevelReq)
        {
            _packets.BattleMsg(session, $"You need at least {ResourceSkills[resource.ResourceType]} level  {resource.LevelReq} {ResourceVerbs[resource.ResourceType]}", ChatColor.BrightRed);
            return true;
        }

        for (var i = 1; i <= ResourceDefinition.MaxRewards; i++)
        {
            if (resource.ItemReward[i] > 0 && _inventory.FindOpenSlot(session, resource.ItemReward[i]) == 0)
            {
                _packets.BattleMsg(session, "You have no inventory space.", ChatColor.BrightRed);
                return true;
            }
        }

        if (node.State != 0)
        {
            if (VbString.TrimToNull(resource.EmptyMessage).Length > 0)
            {
                _packets.ActionMsg(c.Map, VbString.Trim(resource.EmptyMessage), ChatColor.BrightRed, ActionMessageType.Scroll, c.X * 32, c.Y * 32);
            }

            return true;
        }

        var damage = _content.Items[weaponNum].Data2;
        if (c.Equipment[(int)EquipmentSlot.Gloves] == BloodyGloves)
        {
            // These gloves finish any resource in one hit, at a cost of 400 HP.
            damage = node.Health;
            _progression.SetVital(session, Vital.Hp, c.Vitals[(int)Vital.Hp] - 400);
            _packets.Vital(session, Vital.Hp);
            _packets.ActionMsg(c.Map, "-400", ChatColor.Magenta, ActionMessageType.Scroll, c.X * 32, (c.Y * 32) - 16);
            session.StopRegen = true;
            session.StopRegenTimer = GameLoop.Now;
            if (c.Vitals[(int)Vital.Hp] <= 0)
            {
                KillPlayer(session, null, TargetType.None);
                _inventory.Unequip(session, (int)EquipmentSlot.Gloves, andDrop: true);
            }
        }

        if (damage <= 0)
        {
            return true;
        }

        if (node.Health - damage <= 0)
        {
            node.State = 1;
            node.EmptiedAt = GameLoop.Now;
            _packets.ResourceCacheToMap(c.Map);
            if (VbString.TrimToNull(resource.SuccessMessage).Length > 0)
            {
                _packets.ActionMsg(c.Map, VbString.Trim(resource.SuccessMessage), ChatColor.BrightGreen, ActionMessageType.Scroll, c.X * 32, c.Y * 32);
            }

            var gotSomething = false;
            for (var i = 1; i <= ResourceDefinition.MaxRewards; i++)
            {
                var reward = resource.ItemReward[i];
                if (reward > 0 && resource.ItemChance[i] >= VbRandom.RandomRounded(1, 1000) && _inventory.FindOpenSlot(session, reward) != 0)
                {
                    _inventory.Give(session, reward, 1);
                    _packets.ActionMsg(c.Map, _inventory.ItemName(reward), ChatColor.BrightGreen, ActionMessageType.Scroll, c.X * 32, c.Y * 32);
                    gotSomething = true;
                }
            }

            if (!gotSomething)
            {
                _packets.ActionMsg(c.Map, "You didn't get anything", ChatColor.BrightRed, ActionMessageType.Scroll, c.X * 32, c.Y * 32);
            }

            ResourceDepleted?.Invoke(session, resourceNum);
            _packets.Animation(c.Map, resource.Animation, node.X, node.Y);
        }
        else
        {
            node.Health -= damage;
            _packets.Animation(c.Map, resource.Animation, node.X, node.Y);
        }

        if (resource.ResourceType == 0)
        {
            _packets.BattleMsg(session, "This resource has no experience values set. Please report this to our development team!", ChatColor.Red);
        }
        else if (resource.ResourceType <= 7)
        {
            _progression.GiveExperience(session, ResourceSkills[resource.ResourceType], resource.Exp);
        }

        MapSound(c.Map, node.X, node.Y, 4, resourceNum);
        ResourceHit?.Invoke(session, resourceNum);
        return true;
    }

    /// <summary>A resource node was emptied: its chance-based "warp" events (set by the event service).</summary>
    public Action<ClientSession, int>? ResourceDepleted { get; set; }

    /// <summary>A resource was hit: quest "train" tasks (set by the quest service).</summary>
    public Action<ClientSession, int>? ResourceHit { get; set; }

    /// <summary>When a dead player respawns, before the warp (VB6 OnDeath releases the pet; set by the pet service).</summary>
    public Action<ClientSession>? Respawning { get; set; }
}
