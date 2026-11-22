using Orake.Common.Game;
using Orake.Common.Protocol;
using Orake.Common.Text;
using Orake.GameServer.Content;
using Orake.GameServer.Networking;

namespace Orake.GameServer.World;

/// <summary>An NPC on a map (VB6 <c>MapNpcRec</c> + <c>TempMapNpcRec</c>).</summary>
public sealed class MapNpc
{
    public int Num;
    public int Target;
    public TargetType TargetType;
    public readonly int[] Vitals = new int[GameConstants.VitalCount + 1];
    public byte X;
    public byte Y;
    public byte Dir;
    public readonly long[] SpellTimers = new long[GameConstants.MaxNpcSpells + 1];

    public long SpawnWait;
    public long AttackTimer;
    public int StunDuration;
    public long StunTimer;
    public bool StopRegen;
    public long StopRegenTimer;
    public byte LastDir;
    /// <summary>Player slot the NPC is talking to (events).</summary>
    public int InChatWith;
    /// <summary>On single-fight maps, the one player allowed to fight this NPC for a while.</summary>
    public int SingleAttacker;
    public long SingleAttackTimer;

    /// <summary>Heal spells cast since spawning (limited by the NPC's sorcery).</summary>
    public int Heals;
    private OverTimeEffect[]? _dots;
    private OverTimeEffect[]? _hots;

    /// <summary>
    /// Damage over time (1-based), created when the first effect lands: every map has 30 NPC slots, and 60 effect
    /// records each would cost about 50 MB across 500 maps.
    /// </summary>
    public OverTimeEffect[] Dots => _dots ??= GameConstants.OneBased<OverTimeEffect>(GameConstants.MaxDots);

    /// <summary>Healing over time (1-based), created when the first effect lands.</summary>
    public OverTimeEffect[] Hots => _hots ??= GameConstants.OneBased<OverTimeEffect>(GameConstants.MaxDots);

    /// <summary>False while no effect has landed since the NPC was last cleared, so ticking can skip it.</summary>
    public bool HasOverTimeEffects => _dots is not null || _hots is not null;

    public void ClearOverTimeEffects()
    {
        _dots = null;
        _hots = null;
    }

    public bool IsAlive => Num > 0;
}

/// <summary>NPC types (VB6 <c>BehaviourType</c>).</summary>
public enum NpcBehaviour : byte
{
    AttackOnSight = 0,
    AttackWhenAttacked,
    Friendly,
    Shopkeeper,
    Guard,
    DeathmatchTrainer,
}

/// <summary>
/// NPCs on maps: spawning, movement and pathfinding (VB6 SpawnNpc, CanNpcMove, CanBigNpcMove, NpcMove, NpcDir,
/// DespawnNPC, FindNpcPath, GetNpcDir, IsOneBlockAway, IsBigNpcOneBlockAway, GetNpc* stats).
/// </summary>
public sealed class NpcService
{
    private readonly GameContent _content;
    private readonly ClientSessions _sessions;
    private readonly GamePackets _packets;
    private MapNpc[][] _npcs = [];

    public NpcService(GameContent content, ClientSessions sessions, GamePackets packets)
    {
        _content = content;
        _sessions = sessions;
        _packets = packets;
    }

    /// <summary>Day or night (VB6 <c>DayTime</c>); some NPCs only appear at one of them. Set by the game clock.</summary>
    public bool DayTime { get; set; }

    public MapNpc[] On(int map) => _npcs[map];

    public NpcDefinition Definition(MapNpc npc) => _content.Npcs[npc.Num];

    public void SpawnAll()
    {
        _npcs = new MapNpc[_content.Maps.Length][];
        for (var map = 1; map < _content.Maps.Length; map++)
        {
            _npcs[map] = GameConstants.OneBased<MapNpc>(GameConstants.MaxMapNpcs);
            SpawnMap(map);
        }
    }

    /// <summary>VB6 <c>SpawnMapNpcs</c>.</summary>
    public void SpawnMap(int map)
    {
        var definition = _content.Maps[map];
        for (var slot = 1; slot <= GameConstants.MaxMapNpcs; slot++)
        {
            var npcNum = definition.Npcs[slot];
            if (npcNum > 0 && npcNum < _content.Npcs.Length && AllowedNow(_content.Npcs[npcNum]))
            {
                Spawn(slot, map);
            }
        }
    }

    /// <summary>Whether an NPC may be on the map at this time of day.</summary>
    public bool AllowedNow(NpcDefinition npc) => DayTime ? npc.SpawnAtDay == 0 : npc.SpawnAtNight == 0;

    // ----- Stats (VB6 GetNpc*) -----

    public int MaxVital(int npcNum, Vital vital)
    {
        if (npcNum <= 0 || npcNum >= _content.Npcs.Length)
        {
            return 0;
        }

        var npc = _content.Npcs[npcNum];
        return vital == Vital.Hp ? npc.Hp : 30 + (npc.Stats[(int)Stat.Sorcery] * 10) + 2;
    }

    public int Damage(int npcNum)
    {
        var npc = _content.Npcs[npcNum];
        return PlayerStats.CLng((npc.Stats[(int)Stat.Attack] + npc.Damage) * 1.35);
    }

    public int PDef(int npcNum) => Defence(npcNum, _content.Npcs[npcNum].PDef);

    public int MDef(int npcNum) => Defence(npcNum, _content.Npcs[npcNum].MDef);

    public int RDef(int npcNum) => Defence(npcNum, _content.Npcs[npcNum].RDef);

    private int Defence(int npcNum, int itemDefence) =>
        PlayerStats.CLng((0.085 * _content.Npcs[npcNum].Stats[(int)Stat.Endurance]) + itemDefence);

    public int HpRegen(int npcNum) => PlayerStats.CLng((_content.Npcs[npcNum].Stats[(int)Stat.Endurance] * 0.8) + 6);

    // ----- Spawning -----

    /// <summary>
    /// VB6 <c>SpawnNpc</c>: at its spawn tile, else at a random open tile (100 tries), else at the last open tile.
    /// Maps with a "spawn type" only spawn that NPC when <paramref name="autoSpawn"/> is set (two-stage bosses).
    /// </summary>
    public void Spawn(int slot, int map, int setX = 0, int setY = 0, bool autoSpawn = false)
    {
        if (slot is < 1 or > GameConstants.MaxMapNpcs || map < 1 || map > GameConstants.MaxMaps)
        {
            return;
        }

        var definition = _content.Maps[map];
        var npcNum = definition.Npcs[slot];
        if (definition.NpcSpawnType[slot] > 0 && !autoSpawn)
        {
            return;
        }

        if (npcNum <= 0 || npcNum >= _content.Npcs.Length)
        {
            return;
        }

        var npc = _npcs[map][slot];
        npc.Num = npcNum;
        npc.Target = 0;
        npc.TargetType = TargetType.None;
        npc.Vitals[(int)Vital.Hp] = MaxVital(npcNum, Vital.Hp);
        npc.Vitals[(int)Vital.Mp] = MaxVital(npcNum, Vital.Mp);
        npc.Dir = (byte)VbRandom.Rand(0, 3);
        npc.StopRegen = false;
        npc.Heals = 0;
        npc.StunDuration = 0;
        npc.SingleAttacker = 0;
        npc.InChatWith = 0;

        var spawned = false;
        for (var x = 0; x <= definition.MaxX && !spawned; x++)
        {
            for (var y = 0; y <= definition.MaxY; y++)
            {
                var tile = definition.Tiles[x, y];
                if (tile.Type == (byte)TileType.NpcSpawn && tile.Data1 == slot)
                {
                    npc.X = (byte)x;
                    npc.Y = (byte)y;
                    npc.Dir = (byte)tile.Data2;
                    spawned = true;
                    break;
                }
            }
        }

        for (var attempt = 0; attempt < 100 && !spawned; attempt++)
        {
            var x = setX == 0 && setY == 0 ? VbRandom.RandomRounded(0, definition.MaxX) : setX;
            var y = setX == 0 && setY == 0 ? VbRandom.RandomRounded(0, definition.MaxY) : setY;
            x = Math.Min(x, definition.MaxX);
            y = Math.Min(y, definition.MaxY);
            if (TileIsOpen(map, x, y))
            {
                npc.X = (byte)x;
                npc.Y = (byte)y;
                spawned = true;
            }
        }

        // VB6 kept scanning after a hit, so it ends on the last open tile.
        var found = false;
        for (var x = 0; x <= definition.MaxX && !spawned; x++)
        {
            for (var y = 0; y <= definition.MaxY; y++)
            {
                if (TileIsOpen(map, x, y))
                {
                    npc.X = (byte)x;
                    npc.Y = (byte)y;
                    found = true;
                }
            }
        }

        if (spawned || found)
        {
            SendSpawn(map, slot);
        }

        SendVitals(map, slot);
    }

    public void SendSpawn(int map, int slot)
    {
        var npc = _npcs[map][slot];
        var p = ClientSessions.Packet(ServerPacket.SpawnNpc, 24);
        p.WriteInt32(slot);
        p.WriteInt32(npc.Num);
        p.WriteInt32(npc.X);
        p.WriteInt32(npc.Y);
        p.WriteInt32(npc.Dir);
        _sessions.SendToMap(map, p);
    }

    public void SendVitals(int map, int slot)
    {
        var npc = _npcs[map][slot];
        var p = ClientSessions.Packet(ServerPacket.MapNpcVitals, 16);
        p.WriteInt32(slot);
        for (var v = 1; v <= GameConstants.VitalCount; v++)
        {
            p.WriteInt32(npc.Vitals[v]);
        }

        _sessions.SendToMap(map, p);
    }

    /// <summary>Every NPC slot of a map (SMapNpcData).</summary>
    public void SendAll(int map, ClientSession to)
    {
        var p = ClientSessions.Packet(ServerPacket.MapNpcData, 400);
        for (var slot = 1; slot <= GameConstants.MaxMapNpcs; slot++)
        {
            var npc = _npcs[map][slot];
            p.WriteInt32(npc.Num);
            p.WriteByte(npc.X);
            p.WriteByte(npc.Y);
            p.WriteByte(npc.Dir);
            p.WriteInt32(npc.Vitals[(int)Vital.Hp]);
        }

        ClientSessions.SendTo(to, p);
    }

    /// <summary>VB6 <c>NpcTileIsOpen</c>: no player, no NPC, and a walkable / NPC spawn / item tile.</summary>
    public bool TileIsOpen(int map, int x, int y)
    {
        if (_sessions.PlayingOnMap(map).Any(s => s.Character!.X == x && s.Character.Y == y))
        {
            return false;
        }

        if (_npcs[map].Skip(1).Any(n => n.IsAlive && n.X == x && n.Y == y))
        {
            return false;
        }

        return IsNpcWalkable(_content.Maps[map].Tiles[x, y].Type);
    }

    private static bool IsNpcWalkable(byte tileType) => (TileType)tileType is TileType.Walkable or TileType.Item or TileType.NpcSpawn;

    // ----- Movement -----

    private static (int X, int Y)? Step(MapDefinition map, int x, int y, Direction dir) => dir switch
    {
        Direction.Up when y > 0 => (x, y - 1),
        Direction.Down when y < map.MaxY => (x, y + 1),
        Direction.Left when x > 0 => (x - 1, y),
        Direction.Right when x < map.MaxX => (x + 1, y),
        _ => null,
    };

    /// <summary>VB6 <c>CanNpcMove</c>.</summary>
    public bool CanMove(int map, int slot, Direction dir)
    {
        var npc = _npcs[map][slot];
        var definition = _content.Maps[map];
        if (Step(definition, npc.X, npc.Y, dir) is not var (x, y))
        {
            return false;
        }

        if (!IsNpcWalkable(definition.Tiles[x, y].Type)
            || _sessions.PlayingOnMap(map).Any(s => s.Character!.X == x && s.Character.Y == y)
            || _npcs[map].Where((n, i) => i > 0 && i != slot && n.IsAlive && n.X == x && n.Y == y).Any())
        {
            return false;
        }

        return !Features.WorldFeature.IsDirBlocked(definition.Tiles[npc.X, npc.Y].DirBlock, (byte)dir);
    }

    /// <summary>VB6 <c>CanBigNpcMove</c>: for NPCs whose sprite covers several tiles.</summary>
    public bool CanBigMove(int map, int slot, Direction dir, int sprX, int sprY)
    {
        var npc = _npcs[map][slot];
        var definition = _content.Maps[map];
        if (Step(definition, npc.X, npc.Y, dir) is not var (x, y))
        {
            return false;
        }

        if (!IsNpcWalkable(definition.Tiles[x, y].Type)
            || _npcs[map].Where((n, i) => i > 0 && i != slot && n.IsAlive && n.X == x && n.Y == y).Any()
            || Features.WorldFeature.IsDirBlocked(definition.Tiles[npc.X, npc.Y].DirBlock, (byte)dir))
        {
            return false;
        }

        int halfX = sprX / 2, halfY = sprY / 2; // VB6 Fix(Spr * 0.5)
        foreach (var player in _sessions.PlayingOnMap(map))
        {
            int px = player.Character!.X, py = player.Character.Y;
            if (Math.Abs(py - y) <= halfY && Math.Abs(px - x) <= halfX)
            {
                return false;
            }

            var blocked = (Direction)npc.Dir switch
            {
                Direction.Down => py - halfY - y == 0 && px - x == 0,
                Direction.Up => py + halfY - y == 0 && px - x == 0,
                Direction.Left => py - y == 0 && px + halfX - x == 0,
                Direction.Right => py - y == 0 && px - halfX - x == 0,
                _ => false,
            };

            if (blocked)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>VB6 <c>NpcMove</c>.</summary>
    public void Move(int map, int slot, Direction dir, MovementType movement)
    {
        var npc = _npcs[map][slot];
        npc.Dir = (byte)dir;
        switch (dir)
        {
            case Direction.Up: npc.Y--; break;
            case Direction.Down: npc.Y++; break;
            case Direction.Left: npc.X--; break;
            case Direction.Right: npc.X++; break;
        }

        var p = ClientSessions.Packet(ServerPacket.NpcMove, 12);
        p.WriteInt32(slot);
        p.WriteByte(npc.X);
        p.WriteByte(npc.Y);
        p.WriteByte(npc.Dir);
        p.WriteByte((byte)movement);
        _sessions.SendToMap(map, p);
    }

    /// <summary>VB6 <c>NpcDir</c>.</summary>
    public void Turn(int map, int slot, Direction dir)
    {
        _npcs[map][slot].Dir = (byte)dir;
        var p = ClientSessions.Packet(ServerPacket.NpcDir, 9);
        p.WriteInt32(slot);
        p.WriteByte((byte)dir);
        _sessions.SendToMap(map, p);
    }

    /// <summary>
    /// The first step of a shortest path to the target, or null. (VB6's flood fill gave up past 40 steps or when its
    /// back-trace touched the map edge, and then returned 0 = "up", so NPCs chasing a far or edge target walked up.)
    /// </summary>
    public Direction? FindPath(int map, int slot, int targetX, int targetY)
    {
        var npc = _npcs[map][slot];
        var definition = _content.Maps[map];
        int width = definition.MaxX + 1, height = definition.MaxY + 1;
        if (targetX < 0 || targetY < 0 || targetX >= width || targetY >= height)
        {
            return null;
        }

        var blocked = new bool[width, height];
        for (var x = 0; x < width; x++)
        {
            for (var y = 0; y < height; y++)
            {
                blocked[x, y] = !IsNpcWalkable(definition.Tiles[x, y].Type);
            }
        }

        foreach (var player in _sessions.PlayingOnMap(map))
        {
            blocked[player.Character!.X, player.Character.Y] = true;
        }

        foreach (var other in _npcs[map].Skip(1).Where(n => n.IsAlive))
        {
            blocked[other.X, other.Y] = true;
        }

        blocked[targetX, targetY] = false;

        var firstStep = new Direction?[width, height];
        var visited = new bool[width, height];
        var queue = new Queue<(int X, int Y)>();
        visited[npc.X, npc.Y] = true;
        queue.Enqueue((npc.X, npc.Y));
        while (queue.Count > 0)
        {
            var (cx, cy) = queue.Dequeue();
            foreach (var dir in new[] { Direction.Right, Direction.Left, Direction.Down, Direction.Up })
            {
                if (Step(definition, cx, cy, dir) is not var (nx, ny) || visited[nx, ny] || blocked[nx, ny])
                {
                    continue;
                }

                visited[nx, ny] = true;
                firstStep[nx, ny] = firstStep[cx, cy] ?? dir;
                if (nx == targetX && ny == targetY)
                {
                    return firstStep[nx, ny];
                }

                queue.Enqueue((nx, ny));
            }
        }

        return null;
    }

    /// <summary>VB6 <c>GetNpcDir</c>: the direction of the larger offset, preferring horizontal, then down/up.</summary>
    public static Direction DirectionTowards(int targetX, int targetY, int x, int y)
    {
        var dir = Direction.Right;
        var distance = 0;
        if (targetX - x > 0)
        {
            dir = Direction.Right;
            distance = targetX - x;
        }
        else if (targetX - x < 0)
        {
            dir = Direction.Left;
            distance = x - targetX;
        }

        if (targetY - y > distance)
        {
            dir = Direction.Down;
        }
        else if (y - targetY > distance)
        {
            dir = Direction.Up;
        }

        return dir;
    }

    public static bool IsOneBlockAway(int x1, int y1, int x2, int y2) =>
        (x1 == x2 && Math.Abs(y1 - y2) == 1) || (y1 == y2 && Math.Abs(x1 - x2) == 1);

    /// <summary>VB6 <c>IsBigNpcOneBlockAway</c>.</summary>
    public bool IsBigOneBlockAway(MapNpc npc, int x1, int y1, int x2, int y2, int sprX, int sprY)
    {
        int halfX = sprX / 2, halfY = sprY / 2;
        bool Vertical() => y1 == y2 - halfY - 1 || y1 == y2 + halfY + 1;
        bool Horizontal() => x1 == x2 - halfX - 1 || x1 == x2 + halfX + 1;

        return (Direction)npc.Dir is Direction.Up or Direction.Down
            ? (Math.Abs(x1 - x2) <= halfX ? Vertical() : y1 == y2 && Horizontal())
            : (x1 == x2 ? Vertical() : Math.Abs(y1 - y2) <= halfY && Horizontal());
    }

    /// <summary>The NPC's sprite footprint for its facing (TailleF* up/down, TailleP* left/right); (0, 0) for normal NPCs.</summary>
    public (int X, int Y) SpriteSize(MapNpc npc)
    {
        var d = _content.Npcs[npc.Num];
        return (Direction)npc.Dir is Direction.Up or Direction.Down ? (d.TailleFX, d.TailleFY) : (d.TaillePX, d.TaillePY);
    }

    // ----- Death / despawn -----

    /// <summary>Removes an NPC: clears it, tells the map, and drops it from players' targets.</summary>
    public void Remove(int map, int slot, bool startRespawnTimer)
    {
        var npc = _npcs[map][slot];
        npc.Num = 0;
        npc.Target = 0;
        npc.TargetType = TargetType.None;
        npc.Vitals[(int)Vital.Hp] = 0;
        npc.SpawnWait = startRespawnTimer ? GameLoop.Now : 0;
        npc.ClearOverTimeEffects();

        var dead = ClientSessions.Packet(ServerPacket.NpcDead, 8);
        dead.WriteInt32(slot);
        _sessions.SendToMap(map, dead);

        var bubble = ClientSessions.Packet(ServerPacket.ClearChatBubble, 5);
        bubble.WriteByte((byte)slot);
        _sessions.SendToMap(map, bubble);

        foreach (var player in _sessions.PlayingOnMap(map))
        {
            if (player.TargetType == TargetType.Npc && player.Target == slot)
            {
                player.Target = 0;
                player.TargetType = TargetType.None;
                _packets.Target(player);
            }
        }
    }

    public string Name(MapNpc npc) => VbString.Trim(_content.Npcs[npc.Num].Name);
}
