using Microsoft.Extensions.Logging;
using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Protocol;
using Orake.GameServer.Content;
using Orake.GameServer.Networking;
using Orake.GameServer.World;

namespace Orake.GameServer.Features;

/// <summary>Attacking and picking targets (VB6 HandleAttack, HandleSearch, HandleTarget).</summary>
public sealed class CombatFeature : IGameFeature
{
    private const int MaxAttacksPerSecond = 5;
    private const int SoundEntityItem = 2;
    private const int PoisonWarsMap = 131;
    private const int PoisonWarsBow = 1010;

    /// <summary>Poison Wars arrows (set by the Poison Wars service).</summary>
    public Action<ClientSession, int>? PoisonWarsShot { get; set; }

    /// <summary>Events on the tile in front of the attacker (VB6 CheckEvent; set by the event service).</summary>
    public Action<ClientSession, int, int>? TileEvent { get; set; }

    private readonly ClientSessions _sessions;
    private readonly ClientListener _clients;
    private readonly GameContent _content;
    private readonly GamePackets _packets;
    private readonly NpcService _npcs;
    private readonly Combat _combat;
    private readonly SpellService _spells;
    private readonly ILogger<CombatFeature> _logger;

    public CombatFeature(
        ClientSessions sessions,
        ClientListener clients,
        GameContent content,
        GamePackets packets,
        NpcService npcs,
        Combat combat,
        SpellService spells,
        ILogger<CombatFeature> logger)
    {
        _spells = spells;
        _sessions = sessions;
        _clients = clients;
        _content = content;
        _packets = packets;
        _npcs = npcs;
        _combat = combat;
        _logger = logger;
    }

    public void Register(ClientPacketRouter router)
    {
        router.Register(ClientPacket.Attack, HandleAttack);
        router.Register(ClientPacket.Search, HandleSearch);
        router.Register(ClientPacket.Target, HandleTarget);
    }

    private void HandleAttack(ClientSession session, PacketReader reader)
    {
        var spec = reader.ReadByte() == 1;
        if (!session.IsPlaying || session.Character is not { } c || session.InDeath || session.Account!.IsFrozen == 1)
        {
            return;
        }

        if (_spells.IsCasting(session))
        {
            return;
        }

        var now = GameLoop.Now;
        if (session.AttackCountTimer < now)
        {
            session.AttackCount = 0;
            session.AttackCountTimer = now + 1000;
        }

        if (session.AttackTimer > now)
        {
            session.AttackCount++;
            return;
        }

        if (session.AttackCount > MaxAttacksPerSecond)
        {
            _logger.LogWarning("IP: {Ip} username: {Login}, Speed Hacking Attack Projectile", session.Connection.RemoteIp, session.Login);
            _clients.AlertMsg(session, "You have lost connection to the server!");
            return;
        }

        var map = c.Map;
        if (map is <= 0 or > GameConstants.MaxMaps)
        {
            return;
        }

        _combat.PlayerAttackAnimation(session);
        session.AttackCount++;

        var weaponNum = c.Equipment[(int)EquipmentSlot.Weapon];
        var weapon = weaponNum > 0 ? _content.Items[weaponNum] : null;
        if (weapon is not null)
        {
            if (spec && weapon.BarCost <= c.Spec)
            {
                // The rage attack itself runs from the player timers.
                session.InSpec = 1;
                return;
            }

            _packets.Sound(session, c.X, c.Y, SoundEntityItem, weaponNum);
        }

        if (session.CurrentSpec > 0)
        {
            return;
        }

        session.AttackTimer = now + (weapon?.Speed ?? 1000);

        var shoot = weapon is { Projectile: > 0 };
        if (session.Target > 0 && spec && weapon is { Projectiles: 1 })
        {
            shoot = weapon.BarCost > c.Spec;
        }

        if (shoot)
        {
            if (map == PoisonWarsMap)
            {
                if (weaponNum == PoisonWarsBow)
                {
                    PoisonWarsShot?.Invoke(session, weapon!.Projectile);
                    return;
                }
            }
            else
            {
                switch (session.TargetType)
                {
                    case TargetType.Npc:
                        _combat.TryPlayerShootNpc(session, session.Target, spec: false);
                        break;
                    case TargetType.Player when _sessions[session.Target] is { } victim:
                        _combat.TryPlayerShootPlayer(session, victim, spec: false);
                        break;
                }

                // VB6 stopped here whenever a target was set.
                if (session.TargetType != TargetType.None)
                {
                    return;
                }
            }
        }

        foreach (var other in _sessions.All.Where(o => o != session && o.Character is not null).ToList())
        {
            if (_combat.TryPlayerAttackPlayer(session, other, spec: false))
            {
                return;
            }
        }

        for (var slot = 1; slot <= GameConstants.MaxMapNpcs; slot++)
        {
            if (_combat.TryPlayerAttackNpc(session, slot, spec: false))
            {
                return;
            }
        }

        var definition = _content.Maps[map];
        (int X, int Y)? front = (Direction)c.Dir switch
        {
            Direction.Up when c.Y > 0 => (c.X, c.Y - 1),
            Direction.Down when c.Y < definition.MaxY => (c.X, c.Y + 1),
            Direction.Left when c.X > 0 => (c.X - 1, c.Y),
            Direction.Right when c.X < definition.MaxX => (c.X + 1, c.Y),
            _ => null,
        };

        if (front is { } tile && !_combat.HitResource(session, tile.X, tile.Y))
        {
            TileEvent?.Invoke(session, tile.X, tile.Y);
        }
    }

    /// <summary>Clicking the map: target (or untarget) the player or NPC at that tile.</summary>
    private void HandleSearch(ClientSession session, PacketReader reader)
    {
        var x = reader.ReadInt32();
        var y = reader.ReadInt32();
        var ySize = reader.ReadInt32();
        var xSize = reader.ReadInt32();
        if (reader.HasFailed || session.Character is not { } c || c.Map <= 0)
        {
            return;
        }

        var map = _content.Maps[c.Map];
        if (x < 0 || x > map.MaxX || y < 0 || y > map.MaxY)
        {
            return;
        }

        foreach (var other in _sessions.PlayingOnMap(c.Map))
        {
            if (other.Character!.X == x && other.Character.Y == y)
            {
                ToggleTarget(session, other.Slot, TargetType.Player);
                return;
            }
        }

        // Big NPCs can be clicked a sprite's width to either side or a sprite's height above.
        var npcs = _npcs.On(c.Map);
        for (var slot = 1; slot <= GameConstants.MaxMapNpcs; slot++)
        {
            var npc = npcs[slot];
            if (!npc.IsAlive)
            {
                continue;
            }

            var halfX = xSize / 32.0;
            var halfY = ySize / 32.0;
            var columnHit = npc.X - halfX == x || npc.X == x || npc.X + halfX == x;
            var rowHit = npc.Y - halfY == y || npc.Y == y;
            if (columnHit && rowHit)
            {
                ToggleTarget(session, slot, TargetType.Npc);
                return;
            }
        }
    }

    private void ToggleTarget(ClientSession session, int target, TargetType type)
    {
        if (session.TargetType == type && session.Target == target)
        {
            session.Target = 0;
            session.TargetType = TargetType.None;
        }
        else
        {
            session.Target = target;
            session.TargetType = type;
        }

        _packets.Target(session);
    }

    private void HandleTarget(ClientSession session, PacketReader reader)
    {
        var target = reader.ReadInt32();
        if (reader.HasFailed || !session.IsPlaying || target <= 0 || _sessions[target] is not { IsPlaying: true })
        {
            return;
        }

        session.Target = target;
        session.TargetType = TargetType.Player;
        _packets.Target(session);
    }
}
