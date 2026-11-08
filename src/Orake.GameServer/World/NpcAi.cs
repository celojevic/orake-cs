using Orake.Common.Game;
using Orake.Common.Text;
using Orake.GameServer.Content;
using Orake.GameServer.Networking;

namespace Orake.GameServer.World;

/// <summary>
/// The per-map NPC logic that runs every half second (VB6 <c>UpdateMapLogic</c>): resource respawns, targeting,
/// movement, attacks, regeneration, respawning and day/night despawning. NPCs only act on maps with players.
/// </summary>
public sealed class NpcAi : IGameTicker
{
    private const int TickInterval = 500;
    private const int RegenInterval = 10000;
    private const int RegenDelayAfterHit = 5000;
    private const int SingleAttackerTimeout = 7000;

    private readonly ClientSessions _sessions;
    private readonly GameContent _content;
    private readonly GameWorld _world;
    private readonly GamePackets _packets;
    private readonly NpcService _npcs;
    private readonly Combat _combat;
    private readonly SpellService _spells;
    private long _nextTick;
    private long _nextRegen;

    public NpcAi(ClientSessions sessions, GameContent content, GameWorld world, GamePackets packets, NpcService npcs, Combat combat, SpellService spells)
    {
        _spells = spells;
        _sessions = sessions;
        _content = content;
        _world = world;
        _packets = packets;
        _npcs = npcs;
        _combat = combat;
    }

    public void Tick(long now)
    {
        if (now < _nextTick)
        {
            return;
        }

        _nextTick = now + TickInterval;

        // VB6 kept one regen timer for all maps and reset it after the first map, so only map 1 ever regenerated.
        var regen = now >= _nextRegen;
        if (regen)
        {
            _nextRegen = now + RegenInterval;
        }

        var occupied = _sessions.Playing.Select(s => s.Map).ToHashSet();
        for (var map = 1; map < _content.Maps.Length; map++)
        {
            RespawnResources(map, now);
            ExpireSingleAttackers(map, now);
            if (occupied.Contains(map))
            {
                UpdateNpcs(map, now, regen);
            }
        }
    }

    private void RespawnResources(int map, long now)
    {
        var nodes = _world.Resources[map];
        var definition = _content.Maps[map];
        for (var i = 1; i < nodes.Length; i++)
        {
            var node = nodes[i];
            var resourceNum = definition.Tiles[node.X, node.Y].Data1;
            if (resourceNum <= 0 || resourceNum >= _content.Resources.Length || (node.State != 1 && node.Health >= 1))
            {
                continue;
            }

            var resource = _content.Resources[resourceNum];
            if (node.EmptiedAt + (resource.RespawnTime * 1000L) < now)
            {
                node.EmptiedAt = now;
                node.State = 0;
                node.Health = resource.Health;
                _packets.ResourceCacheToMap(map);
            }
        }
    }

    private void ExpireSingleAttackers(int map, long now)
    {
        foreach (var npc in _npcs.On(map).Skip(1))
        {
            if (npc.IsAlive && npc.SingleAttacker > 0 && npc.SingleAttackTimer + SingleAttackerTimeout < now)
            {
                npc.SingleAttacker = 0;
                npc.SingleAttackTimer = 0;
            }

        }
    }

    private void UpdateNpcs(int map, long now, bool regen)
    {
        var npcs = _npcs.On(map);
        var mapDefinition = _content.Maps[map];
        for (var slot = 1; slot <= GameConstants.MaxMapNpcs; slot++)
        {
            var npc = npcs[slot];
            var configured = mapDefinition.Npcs[slot] > 0 && mapDefinition.Npcs[slot] < _content.Npcs.Length;
            if (configured && npc.IsAlive)
            {
                FindTarget(map, slot);
                Walk(map, slot, now);
                Attack(map, slot);
                Regenerate(npc, now, regen);
            }

            if (!configured)
            {
                continue;
            }

            var configuredNpc = _content.Npcs[mapDefinition.Npcs[slot]];
            if (!npc.IsAlive)
            {
                if (now > npc.SpawnWait + (configuredNpc.SpawnSecs * 1000L) && _npcs.AllowedNow(configuredNpc))
                {
                    _npcs.Spawn(slot, map);
                }
            }
            else if (npc.Target == 0 && !_npcs.AllowedNow(configuredNpc))
            {
                // VB6 also "despawned" empty slots every half second, sending NpcDead to the map each time.
                _npcs.Remove(map, slot, startRespawnTimer: false);
            }
        }
    }

    /// <summary>Aggressive NPCs and guards pick a player in range (guards only go for player killers), else an enemy NPC.</summary>
    private void FindTarget(int map, int slot)
    {
        var npc = _npcs.On(map)[slot];
        var definition = _content.Npcs[npc.Num];
        var behaviour = (NpcBehaviour)definition.Behaviour;
        if (behaviour is not (NpcBehaviour.AttackOnSight or NpcBehaviour.Guard))
        {
            return;
        }

        foreach (var player in _sessions.PlayingOnMap(map))
        {
            if (npc.Target != 0)
            {
                break;
            }

            var c = player.Character!;
            if (player.Access > (byte)AccessLevel.Monitor || player.InDeath
                || Math.Abs(npc.X - c.X) > definition.Range || Math.Abs(npc.Y - c.Y) > definition.Range)
            {
                continue;
            }

            if (behaviour == NpcBehaviour.AttackOnSight || c.PK == 1)
            {
                if (VbString.TrimToNull(definition.AttackSay).Length > 0)
                {
                    _packets.ChatBubble(map, slot, TargetType.Npc, VbString.Trim(definition.AttackSay), ChatColor.White);
                }

                npc.TargetType = TargetType.Player;
                npc.Target = player.Slot;
            }
        }

        if (npc.Target != 0 || definition.Moral == 0)
        {
            return;
        }

        // The last NPC in range with a different (non-zero) moral wins, as in VB6.
        var npcs = _npcs.On(map);
        for (var other = 1; other <= GameConstants.MaxMapNpcs; other++)
        {
            var o = npcs[other];
            if (!o.IsAlive || Math.Abs(npc.X - o.X) > definition.Range || Math.Abs(npc.Y - o.Y) > definition.Range)
            {
                continue;
            }

            var otherMoral = _content.Npcs[o.Num].Moral;
            if (otherMoral > 0 && otherMoral != definition.Moral)
            {
                npc.TargetType = TargetType.Npc;
                npc.Target = other;
            }
        }
    }

    private void Walk(int map, int slot, long now)
    {
        var npc = _npcs.On(map)[slot];
        if (npc.StunDuration > 0)
        {
            if (now > npc.StunTimer + (npc.StunDuration * 1000L))
            {
                npc.StunDuration = 0;
                npc.StunTimer = 0;
            }

            return;
        }

        if (npc.InChatWith > 0)
        {
            if (_sessions[npc.InChatWith] is not { } talker || talker.InChatWith != npc.Num)
            {
                npc.InChatWith = 0;
                _npcs.Turn(map, slot, (Direction)npc.LastDir);
            }

            return;
        }

        if ((NpcBehaviour)_content.Npcs[npc.Num].Behaviour == NpcBehaviour.Shopkeeper)
        {
            return;
        }

        (int X, int Y)? target = null;
        if (npc.Target > 0 && npc.TargetType == TargetType.Player)
        {
            if (_sessions[npc.Target] is { IsPlaying: true, InDeath: false } player && player.Map == map)
            {
                target = (player.Character!.X, player.Character.Y);
            }
            else
            {
                ClearTarget(npc);
            }
        }
        else if (npc.Target > 0 && npc.TargetType == TargetType.Npc)
        {
            var other = _npcs.On(map)[npc.Target];
            if (other.IsAlive)
            {
                target = (other.X, other.Y);
            }
            else
            {
                ClearTarget(npc);
            }
        }

        var (sprX, sprY) = _npcs.SpriteSize(npc);
        var big = sprX != 0 || sprY != 0;
        bool CanMove(Direction dir) => big ? _npcs.CanBigMove(map, slot, dir, sprX, sprY) : _npcs.CanMove(map, slot, dir);

        bool TryMove(Direction dir)
        {
            if (!CanMove(dir))
            {
                return false;
            }

            _npcs.Move(map, slot, dir, MovementType.Walking);
            return true;
        }

        void MaybeWanderRandomly()
        {
            if (VbRandom.Int(4) == 1)
            {
                TryMove((Direction)VbRandom.Int(4));
            }
        }

        if (target is not { } t)
        {
            MaybeWanderRandomly();
            return;
        }

        var adjacent = big
            ? _npcs.IsBigOneBlockAway(npc, t.X, t.Y, npc.X, npc.Y, sprX, sprY)
            : NpcService.IsOneBlockAway(t.X, t.Y, npc.X, npc.Y);
        if (adjacent)
        {
            _npcs.Turn(map, slot, NpcService.DirectionTowards(t.X, t.Y, npc.X, npc.Y));
            return;
        }

        if (!big)
        {
            if (_npcs.FindPath(map, slot, t.X, t.Y) is { } step)
            {
                if (!TryMove(step))
                {
                    TryMove((Direction)VbRandom.Int(4));
                }
            }
            else
            {
                MaybeWanderRandomly();
            }

            return;
        }

        // Big NPCs walk straight at the target, trying the four directions in one of four orders.
        Direction[]? order = VbRandom.Int(5) switch
        {
            0 => [Direction.Up, Direction.Down, Direction.Left, Direction.Right],
            1 => [Direction.Right, Direction.Left, Direction.Down, Direction.Up],
            2 => [Direction.Down, Direction.Up, Direction.Right, Direction.Left],
            3 => [Direction.Left, Direction.Right, Direction.Up, Direction.Down],
            _ => null,
        };

        var walked = false;
        foreach (var dir in order ?? [])
        {
            var towards = dir switch
            {
                Direction.Up => npc.Y > t.Y,
                Direction.Down => npc.Y < t.Y,
                Direction.Left => npc.X > t.X,
                _ => npc.X < t.X,
            };

            if (towards && TryMove(dir))
            {
                walked = true;
                break;
            }
        }

        if (walked)
        {
            return;
        }

        // Blocked: if the target is right next to us just face it, else maybe step somewhere random.
        Direction? face = (t.X - npc.X, t.Y - npc.Y) switch
        {
            (-1, 0) => Direction.Left,
            (1, 0) => Direction.Right,
            (0, -1) => Direction.Up,
            (0, 1) => Direction.Down,
            _ => null,
        };

        if (face is { } f)
        {
            if ((Direction)npc.Dir != f)
            {
                _npcs.Turn(map, slot, f);
            }
        }
        else if (VbRandom.Int(2) == 1)
        {
            TryMove((Direction)VbRandom.Int(4));
        }
    }

    private void Attack(int map, int slot)
    {
        var npc = _npcs.On(map)[slot];
        if (!npc.IsAlive || npc.Target <= 0)
        {
            return;
        }

        var ranged = _content.Npcs[npc.Num].Projectile > 0;
        switch (npc.TargetType)
        {
            case TargetType.Player:
                // VB6 flips a coin each tick between casting and attacking, so NPCs without spells attack half as often.
                if (VbRandom.Int(2) == 1)
                {
                    if (_sessions[npc.Target] is { IsPlaying: true } spellTarget && spellTarget.Map == map)
                    {
                        _spells.NpcCastAt(map, slot, spellTarget);
                    }

                    return;
                }

                if (_sessions[npc.Target] is { IsPlaying: true } player && player.Map == map)
                {
                    _combat.TryNpcAttackPlayer(map, slot, player, ranged);
                    if (npc.IsAlive)
                    {
                        _spells.NpcHealAfterAttack(map, slot);
                    }
                }
                else
                {
                    ClearTarget(npc);
                }

                break;

            case TargetType.Npc:
                if (_npcs.On(map)[npc.Target].IsAlive)
                {
                    _combat.TryNpcAttackNpc(map, slot, npc.Target, ranged);
                }
                else
                {
                    ClearTarget(npc);
                }

                break;

            case TargetType.Pet:
                // As in VB6, NPCs don't walk towards pets; they hit them when next to them.
                if (_sessions[npc.Target] is { IsPlaying: true, Character.Pet.Alive: true } owner && owner.Map == map)
                {
                    AttackPet?.Invoke(map, slot, owner);
                }
                else
                {
                    ClearTarget(npc);
                }

                break;
        }
    }

    /// <summary>
    /// Regenerates HP every 10 seconds. VB6 never cleared an NPC's "recently hit" flag, so an NPC that had been
    /// hit never regenerated; here it waits 5 seconds after the last hit, like players.
    /// </summary>
    private void Regenerate(MapNpc npc, long now, bool regen)
    {
        if (npc.StopRegen && npc.StopRegenTimer + RegenDelayAfterHit < now)
        {
            npc.StopRegen = false;
            npc.StopRegenTimer = 0;
        }

        if (!regen || npc.StopRegen || npc.Vitals[(int)Vital.Hp] <= 0)
        {
            return;
        }

        npc.Vitals[(int)Vital.Hp] = Math.Min(npc.Vitals[(int)Vital.Hp] + _npcs.HpRegen(npc.Num), _npcs.MaxVital(npc.Num, Vital.Hp));
    }

    private static void ClearTarget(MapNpc npc)
    {
        npc.Target = 0;
        npc.TargetType = TargetType.None;
    }

    /// <summary>An NPC attacks the pet of this owner: (map, NPC slot, owner). Set by the pet service.</summary>
    public Action<int, int, ClientSession>? AttackPet { get; set; }
}

/// <summary>The in-game clock and day/night (VB6 tmr1000 block): 30 game seconds pass per real second.</summary>
public sealed class WorldClock : IGameTicker
{
    private readonly GameWorld _world;
    private readonly GamePackets _packets;
    private readonly NpcService _npcs;
    private long _nextSecond;

    public WorldClock(GameWorld world, GamePackets packets, NpcService npcs)
    {
        _world = world;
        _packets = packets;
        _npcs = npcs;
    }

    public void Tick(long now)
    {
        if (now < _nextSecond)
        {
            return;
        }

        _nextSecond = now + 1000;
        var second = _world.Second + _world.SecondsPerSecond;
        if (second > 59)
        {
            second = 0;
            if (++_world.Minute > 59)
            {
                _world.Minute = 0;
                if (++_world.Hour > 23)
                {
                    _world.Hour = 0;
                }
            }
        }

        _world.Second = (byte)second;

        var isDay = _world.Hour is >= 6 and < 18;
        if (isDay != _npcs.DayTime)
        {
            _npcs.DayTime = isDay;
            _packets.GlobalMsg(isDay ? "A new day has dawned!" : "Night has fallen!", ChatColor.Yellow);
            _packets.ClientTimeToAll();
        }
    }
}
