using Orake.Common.Game;
using Orake.Common.Protocol;
using Orake.GameServer.Content;
using Orake.GameServer.Features;
using Orake.GameServer.Networking;

namespace Orake.GameServer.World;

/// <summary>
/// Poison Wars, the PvP minigame on map 131 (VB6 CreatePWProjectile, PoisonWarsArrowLoop, CheckPlayerOnItem,
/// HandleScriptedTiles, PoisonWars, RespawnPoisonWars and the Poison Wars timers of the 25 ms loop). Players with
/// the Poison Bow shoot arrows that fly in a straight line and kill the first player they hit; every shot leaves a
/// bomb that kills whoever steps on it.
/// </summary>
public sealed class PoisonWarsService : IGameTicker
{
    public const int Map = 131;
    public const int PoisonBow = 1010;
    public const int Bomb = 1011;
    public const int GrakToken = 624;
    private const int ArrowStep = 8;
    private const int CooldownMs = 60_000;
    private const int GraceMs = 5500;
    private const int RespawnMs = 120_000;

    private static readonly (int X, int Y)[] EntryPoints = [(14, 18), (30, 18), (25, 15), (18, 15), (13, 9), (21, 8), (30, 9)];

    private readonly ClientSessions _sessions;
    private readonly GameContent _content;
    private readonly GamePackets _packets;
    private readonly Inventory _inventory;
    private readonly MapItemService _mapItems;
    private readonly Combat _combat;
    private readonly WorldFeature _world;
    private readonly DeathmatchService _deathmatch;
    private readonly List<Arrow> _arrows = [];
    private long _nextFast;
    private long _nextRespawn;

    public PoisonWarsService(
        ClientSessions sessions,
        GameContent content,
        GamePackets packets,
        Inventory inventory,
        MapItemService mapItems,
        Combat combat,
        WorldFeature world,
        CombatFeature combatFeature,
        DeathmatchService deathmatch)
    {
        _sessions = sessions;
        _content = content;
        _packets = packets;
        _inventory = inventory;
        _mapItems = mapItems;
        _combat = combat;
        _world = world;
        _deathmatch = deathmatch;

        combatFeature.PoisonWarsShot = Shoot;
        world.TileHandlers[TileType.Scripted] = (session, tile, _) =>
        {
            ScriptedTile(session, tile);
            return true;
        };
        world.PlayerMoved += CheckForBomb;
        world.PlayerJoined += session =>
        {
            // The cooldown start is a tick count, which means nothing after a restart or on another server.
            if (session.Account!.PoisonWarsCooldown == 1)
            {
                session.Account.PoisonWarsTimer = TickCount(GameLoop.Now);
            }
        };
    }

    public void Tick(long now)
    {
        if (now >= _nextFast)
        {
            _nextFast = now + 25;
            foreach (var session in _sessions.Playing.ToList())
            {
                UpdateTimers(session, now);
            }

            MoveArrows();
        }

        // VB6 resent the clock (with the deathmatch time left) and cleared the Poison Wars map every 2 minutes,
        // starting with the first loop.
        if (now >= _nextRespawn)
        {
            _nextRespawn = now + RespawnMs;
            _packets.ClientTimeToAll(_deathmatch.CurrentMatchSeconds);
            Respawn();
        }
    }

    /// <summary>VB6 tmr25: the 1-minute cooldown after dying and the 5.5-second grace period after joining.</summary>
    private static void UpdateTimers(ClientSession session, long now)
    {
        var account = session.Account!;
        if (account.PoisonWarsCooldown == 1 && unchecked(TickCount(now) - account.PoisonWarsTimer) > CooldownMs)
        {
            account.PoisonWarsTimer = 0;
            account.PoisonWarsCooldown = 0;
        }

        if (session.PoisonWarsCanGetHit == 0 && session.PoisonWarsGraceTimer + GraceMs < now)
        {
            session.PoisonWarsGraceTimer = 0;
            session.PoisonWarsCanGetHit = 1;
        }
    }

    /// <summary>VB6 kept tick counts in a Long; the saved cooldown start uses the same 32-bit wrap-around.</summary>
    private static int TickCount(long now) => unchecked((int)now);

    private static void StartCooldown(ClientSession session)
    {
        session.Account!.PoisonWarsCooldown = 1;
        session.Account.PoisonWarsTimer = TickCount(GameLoop.Now);
    }

    // ---------------------------------------------------------------------------------------------
    // Joining
    // ---------------------------------------------------------------------------------------------

    /// <summary>VB6 <c>HandleScriptedTiles</c>: script 0 is the Poison Wars entrance.</summary>
    private void ScriptedTile(ClientSession session, MapTile tile)
    {
        if (tile.Data1 != 0)
        {
            return;
        }

        if (session.Character!.Equipment[(int)EquipmentSlot.Weapon] != PoisonBow)
        {
            _packets.PlayerMsg(session, "You must equip a Poison Bow!", ChatColor.BrightRed);
            return;
        }

        if (session.Account!.PoisonWarsCooldown == 1)
        {
            _packets.PlayerMsg(session, "Poison Wars has a cooldown of 1 minute!", ChatColor.BrightRed);
            return;
        }

        Join(session);
    }

    /// <summary>VB6 <c>PoisonWars</c>: a random entry point, then a grace period before arrows can hit.</summary>
    private void Join(ClientSession session)
    {
        session.PoisonWarsCanGetHit = 0;
        session.PoisonWarsGraceTimer = GameLoop.Now;
        var (x, y) = EntryPoints[VbRandom.Rand(0, EntryPoints.Length - 1)];
        _world.Warp(session, Map, x, y);
        _packets.PlayerMsg(session, "You have joined Poison Wars! Kill as many opponents as you can! The more people you kill, the more Grak Tokens you will receive!", ChatColor.BrightGreen);
    }

    // ---------------------------------------------------------------------------------------------
    // Arrows and bombs
    // ---------------------------------------------------------------------------------------------

    /// <summary>VB6 <c>CreatePWProjectile</c>: an arrow in the facing direction, and a bomb where the shooter stands.</summary>
    private void Shoot(ClientSession session, int graphic)
    {
        var c = session.Character!;
        _arrows.Add(new Arrow { Shooter = session, Map = c.Map, Dir = (Direction)c.Dir, X = c.X * 32, Y = c.Y * 32 });
        _packets.Animation(c.Map, 112, c.X, c.Y);
        _mapItems.Spawn(Bomb, 1, c.Map, c.X, c.Y);
        PlaySound(c.Map, "magic26.wav");

        var p = ClientSessions.Packet(ServerPacket.CreateProjectile, 40);
        p.WriteInt32(session.Slot);
        p.WriteInt32(0);
        p.WriteInt32(0);
        p.WriteInt32(0);
        p.WriteInt32(graphic);
        p.WriteInt32(0);
        p.WriteInt32(0);
        p.WriteInt32(1); // a Poison Wars arrow
        p.WriteInt32(c.Dir);
        _sessions.SendToMap(c.Map, p);
    }

    /// <summary>
    /// VB6 <c>PoisonWarsArrowLoop</c>: arrows move 8 pixels per 25 ms, stop at blocked tiles and the map edge, and
    /// kill a player whose tile they pass exactly. Like VB6, the first arrow removed ends this tick's pass.
    /// (VB6 kept an arrow of a player who logged out and credited the kill to whoever took that player slot; such
    /// arrows are dropped now.)
    /// </summary>
    private void MoveArrows()
    {
        if (_arrows.Count == 0)
        {
            return;
        }

        foreach (var arrow in _arrows)
        {
            var map = _content.Maps[arrow.Map];
            switch (arrow.Dir)
            {
                case Direction.Up:
                    arrow.Y = Math.Max(arrow.Y - ArrowStep, 0);
                    break;
                case Direction.Right:
                    arrow.X += ArrowStep;
                    if (arrow.X > map.MaxX * 32)
                    {
                        arrow.X = map.MaxX; // sic: VB6 clamps the pixel position to the tile count
                    }

                    break;
                case Direction.Down:
                    arrow.Y += ArrowStep;
                    if (arrow.Y > map.MaxY * 32)
                    {
                        arrow.Y = map.MaxY; // sic
                    }

                    break;
                case Direction.Left:
                    arrow.X = Math.Max(arrow.X - ArrowStep, 0);
                    break;
            }
        }

        for (var i = 0; i < _arrows.Count; i++)
        {
            var arrow = _arrows[i];
            if (!_sessions.IsCurrent(arrow.Shooter) || arrow.Shooter.Character is null)
            {
                _arrows.RemoveAt(i);
                return;
            }

            var map = _content.Maps[arrow.Map];
            var tileX = arrow.X / 32.0;
            var tileY = arrow.Y / 32.0;
            var insideX = tileX >= 1 && tileX < map.MaxX;
            var insideY = tileY >= 1 && tileY < map.MaxY;
            if (insideX && insideY)
            {
                // VB6 indexed the tile array with the Double quotient, which rounds half to even.
                var tx = (int)Math.Round(tileX, MidpointRounding.ToEven);
                var ty = (int)Math.Round(tileY, MidpointRounding.ToEven);
                if (map.Tiles[tx, ty].Type == (byte)TileType.Blocked)
                {
                    _arrows.RemoveAt(i);
                    return;
                }
            }
            else if (tileX == 0 || tileX == map.MaxX || tileY == 0 || tileY == map.MaxY)
            {
                _arrows.RemoveAt(i);
                return;
            }

            foreach (var victim in _sessions.Playing.ToList())
            {
                var v = victim.Character!;
                if (victim.PoisonWarsCanGetHit != 1 || victim == arrow.Shooter || victim.InDeath || v.Map != arrow.Map
                    || v.X != tileX || v.Y != tileY)
                {
                    continue;
                }

                Hit(arrow.Shooter, victim);
                _arrows.RemoveAt(i);
                i--;
                break;
            }
        }
    }

    private void Hit(ClientSession shooter, ClientSession victim)
    {
        var v = victim.Character!;
        StartCooldown(victim);
        PlaySound(v.Map, "magic53.wav");
        _packets.Animation(v.Map, 111, v.X, v.Y);
        _combat.KillPlayer(victim, null, TargetType.None);
        _packets.BattleMsg(victim, $"You were killed in Poison Wars by {shooter.Name}!", ChatColor.BrightRed);
        _packets.BattleMsg(shooter, $"You killed {victim.Name} in Poison Wars!", ChatColor.Yellow);

        if (_inventory.FreeSlots(shooter) > 0)
        {
            _inventory.GiveMany(shooter, GrakToken, 6);
            _packets.BattleMsg(shooter, "+6 Grak Tokens!", ChatColor.BrightRed);
        }
        else
        {
            _packets.BattleMsg(shooter, "Your inventory is full so you weren't given +4 Grak Tokens!", ChatColor.BrightRed);
        }
    }

    /// <summary>VB6 <c>CheckPlayerOnItem</c>, after every move on any map: stepping on a bomb kills.</summary>
    private void CheckForBomb(ClientSession session)
    {
        var c = session.Character!;
        if (c.Map <= 0 || c.Map >= _content.Maps.Length)
        {
            return;
        }

        var items = _mapItems.On(c.Map);
        for (var i = 1; i <= GameConstants.MaxMapItems; i++)
        {
            var item = items[i];
            if (item.ItemNum != Bomb || item.X != c.X || item.Y != c.Y)
            {
                continue;
            }

            item.Clear();
            _mapItems.SpawnInSlot(i, 0, 0, c.Map, 0, 0);
            PlaySound(c.Map, "bomb.wav");
            _packets.Animation(c.Map, 110, c.X, c.Y);
            _combat.KillPlayer(session, null, TargetType.None);
            _packets.PlayerMsg(session, "You stepped on a bomb and exploded!", ChatColor.BrightRed);
            StartCooldown(session);
            return;
        }
    }

    /// <summary>
    /// VB6 <c>RespawnPoisonWars</c>: removes everything lying on the map. (VB6 sent one packet per item slot, 500 in
    /// all; the cleared item list is sent once.)
    /// </summary>
    private void Respawn()
    {
        if (Map >= _content.Maps.Length)
        {
            return;
        }

        foreach (var item in _mapItems.On(Map).Skip(1))
        {
            item.Clear();
        }

        _mapItems.SendAll(Map);
        _packets.MapMsg(Map, "The Poison Wars PvP map has been respawned. All bombs have been removed.", ChatColor.Blue);
    }

    /// <summary>VB6 <c>PlaySoundToMap</c>.</summary>
    private void PlaySound(int map, string sound)
    {
        var p = ClientSessions.Packet(ServerPacket.PlaySound, sound.Length + 8);
        p.WriteString(sound.Trim());
        _sessions.SendToMap(map, p);
    }

    private sealed class Arrow
    {
        public required ClientSession Shooter;
        public int Map;
        public Direction Dir;
        public int X;
        public int Y;
    }
}
