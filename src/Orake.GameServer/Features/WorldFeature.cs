using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Protocol;
using Orake.Common.Text;
using Orake.GameServer.Content;
using Orake.GameServer.Networking;
using Orake.GameServer.World;

namespace Orake.GameServer.Features;

/// <summary>
/// Entering and leaving the world, warping, map loading and movement (VB6 JoinGame, LeftGame, PlayerWarp,
/// HandleNeedMap, PlayerMove, HandlePlayerMove/Dir). Other systems plug in through the tile handlers and events
/// declared here.
/// </summary>
public sealed class WorldFeature : IGameFeature
{
    public const int StartMap = 77;
    public const byte StartX = 14;
    public const byte StartY = 9;

    private readonly GameServerOptions _options;
    private readonly ClientSessions _sessions;
    private readonly ClientListener _clients;
    private readonly MainServerLink _mainServer;
    private readonly GameContent _content;
    private readonly GameWorld _world;
    private readonly GamePackets _packets;
    private readonly PlayerStats _stats;
    private readonly PlayerPersistence _persistence;
    private readonly Inventory _inventory;
    private readonly MapItemService _mapItems;
    private readonly NpcService _npcs;
    private readonly Combat _combat;
    private readonly ILogger<WorldFeature> _logger;

    /// <summary>
    /// Handlers for tile types owned by other systems (shops, banks, events, guild warps, CTF flags...). A handler
    /// returns true if the player "moved" (VB6 <c>Moved = 1</c>).
    /// </summary>
    public Dictionary<TileType, Func<ClientSession, MapTile, Direction, bool>> TileHandlers { get; } = new();

    /// <summary>
    /// Runs for a warp tile before the normal warp (instances, party warps); return true if it handled the warp.
    /// </summary>
    public Func<ClientSession, MapTile, bool>? WarpTileOverride { get; set; }

    /// <summary>After the player has entered the world (VB6 JoinGame: guild check, market payouts...).</summary>
    public event Action<ClientSession>? PlayerJoined;

    /// <summary>When an in-game player disconnects, before saving (VB6 LeftGame: trade, party, pets, guild...).</summary>
    public event Action<ClientSession>? PlayerLeaving;

    /// <summary>When a player is about to change map: (player, old map, new map).</summary>
    public event Action<ClientSession, int, int>? MapChanging;

    /// <summary>When a player asks to move (VB6 closes an open event conversation here).</summary>
    public event Action<ClientSession>? PlayerMoving;

    public WorldFeature(
        IOptions<GameServerOptions> options,
        ClientSessions sessions,
        ClientListener clients,
        MainServerLink mainServer,
        GameContent content,
        GameWorld world,
        GamePackets packets,
        PlayerStats stats,
        PlayerPersistence persistence,
        Inventory inventory,
        MapItemService mapItems,
        NpcService npcs,
        Combat combat,
        SpellService spells,
        ILogger<WorldFeature> logger)
    {
        _options = options.Value;
        _sessions = sessions;
        _clients = clients;
        _mainServer = mainServer;
        _content = content;
        _world = world;
        _packets = packets;
        _stats = stats;
        _persistence = persistence;
        _inventory = inventory;
        _mapItems = mapItems;
        _npcs = npcs;
        _combat = combat;
        _logger = logger;
        combat.Warp = Warp;
        spells.Warp = Warp;

        _clients.SessionClosed += LeftGame;
        _mainServer.PlayerMessageReceived += (session, message) => _packets.PlayerMsg(session, message, ChatColor.White);
        _mainServer.RedeemItemReceived += (session, item, amount) =>
        {
            if (_inventory.IsValidItem(item))
            {
                _inventory.Give(session, item, amount);
                _logger.LogInformation("{Name} redeemed {Amount} {Item} from a code", session.Name, amount, _inventory.ItemName(item));
            }
        };
    }

    public void Register(ClientPacketRouter router)
    {
        router.Register(ClientPacket.NeedMap, HandleNeedMap);
        router.Register(ClientPacket.RequestNewMap, HandleRequestNewMap);
        router.Register(ClientPacket.PlayerMove, HandlePlayerMove);
        router.Register(ClientPacket.PlayerDir, HandlePlayerDir);
        router.Register(ClientPacket.CheckPing, (session, _) => GamePackets.Ping(session));
        router.Register(ClientPacket.Quit, (session, _) => _clients.AlertMsg(session, "You have been logged out successfully."));
        router.Register(ClientPacket.WhosOnline, (session, _) => SendWhosOnline(session));
    }

    // ---------------------------------------------------------------------------------------------
    // Joining and leaving
    // ---------------------------------------------------------------------------------------------

    /// <summary>VB6 <c>UseChar</c>.</summary>
    public void UseCharacter(ClientSession session)
    {
        if (session.LoggingIn || session.IsPlaying || session.Character is not { } c || VbString.TrimToNull(c.Name).Length == 0)
        {
            return;
        }

        session.LoggingIn = true;
        JoinGame(session);
    }

    private void JoinGame(ClientSession session)
    {
        // The ported clients take all of this compressed in one packet (about 25 times smaller).
        var bundle = (session.Features & ClientFeatures.CompactLogin) != 0;
        if (bundle)
        {
            session.Connection.BeginBundle();
        }

        try
        {
            EnterGame(session);
        }
        finally
        {
            if (bundle)
            {
                session.Connection.EndBundle();
            }
        }
    }

    private void EnterGame(ClientSession session)
    {
        var c = session.Character!;
        session.InGame = true;
        _packets.LoginOk(session);

        for (var s = 1; s <= GameConstants.StatCount; s++)
        {
            if (c.Stats[s] <= 0 || c.StatToNextLevel[s] <= 0)
            {
                c.Stats[s] = 1;
                PlayerStats.SetNextLevel(c, (Stat)s);
            }
        }

        if (c.Sprite != c.SpriteOld)
        {
            c.Sprite = c.SpriteOld;
            session.Transformed = false;
        }

        CheckEquippedItems(c);
        _packets.Classes(session, newCharacterOnly: false);
        _packets.AllContent(session);
        _packets.Inventory(session);
        _packets.WornEquipment(session);
        _packets.MapEquipment(session);
        _packets.PlayerSpells(session);
        _packets.Hotbar(session);
        _packets.ClientTime(session);
        _packets.QuestsRecipesPets(session);
        _packets.Threshold(session);
        _packets.MarketData(session);
        _packets.UpdatePlayerRevision(session);
        c.SpriteOld = c.Sprite;

        _packets.Vital(session, Vital.Hp);
        _packets.Vital(session, Vital.Mp);

        if ((session.Features & ClientFeatures.CompactLogin) != 0)
        {
            _packets.EventStates(session);
            for (var e = 1; e <= GameConstants.MaxEvents; e++)
            {
                if (!_packets.IsEmptyEvent(e))
                {
                    _packets.EventData(session, e);
                }
            }
        }
        else
        {
            for (var e = 1; e <= GameConstants.MaxEvents; e++)
            {
                _packets.EventData(session, e);
                _packets.MapKey(session, c.EventOpen[e], e);
                _packets.EventGraphic(session, c.EventGraphic[e], e);
            }
        }

        _packets.Experience(session);
        _packets.Stats(session);

        // Group-warp copies (maps 301-500) don't survive a logout: start over at map 4 (VB6 InInstanceMap).
        if (c.Map <= 0 || c.Map > GameConstants.MaxMaps || InstancedMapService.IsGroupInstanceMap(c.Map))
        {
            Warp(session, 4, 10, 10);
        }
        else
        {
            Warp(session, c.Map, c.X, c.Y);
        }

        if (_options.Welcome.Length > 0)
        {
            _packets.PlayerMsg(session, _options.Welcome, ChatColor.BrightCyan);
        }

        _packets.PlayerMsg(session, "Welcome to Orake Classic.", ChatColor.BrightBlue);
        _packets.PlayerMsg(session, "Use 'F1-F5' to change chat channels.", ChatColor.BrightBlue);

        PlayerJoined?.Invoke(session);
        foreach (var other in _sessions.Playing.ToList())
        {
            _packets.FriendsList(other, _mainServer.FindCharacterServer);
        }

        _packets.PlayerBlock(session);
        _packets.ResourceCache(session);
        SendBlessMessage(session);
        CheckMembership(session);

        if (_options.PvP)
        {
            _packets.PlayerMsg(session, "You will lose all your items if you die on this server!", ChatColor.BrightRed);
        }

        if (_inventory.HasItem(session, Inventory.RedFlag) > 0)
        {
            _inventory.Take(session, Inventory.RedFlag, 10);
        }

        if (_inventory.HasItem(session, Inventory.BlueFlag) > 0)
        {
            _inventory.Take(session, Inventory.BlueFlag, 10);
        }

        session.HighStat = Progression.HighestCombatStat(session);
        _mainServer.AddPlayerOnline(session.Login, session.Name);
        c.Flag = 0;
        _packets.Flags(session, 0);
        _packets.CtfTeam(session, 0);
        session.InDeathMatch = false;
        session.DeathMatchTeamChoice = 0;
        session.DeathMatchIndex = 0;
        _packets.CtfScore(session, 0, 0);
        _packets.InGame(session);
        _packets.News(session);
        session.LoggingIn = false;
        session.AttackCount = 0;
        session.MovementCount = 0;
        _logger.LogInformation("{Name} ({Login}) entered the game on map {Map}", session.Name, session.Login, c.Map);
    }

    /// <summary>VB6 <c>LeftGame</c>: runs when the connection closes.</summary>
    private void LeftGame(ClientSession session)
    {
        if (session.Account is null)
        {
            return;
        }

        _mainServer.RemovePlayerOnline(session.Login);

        if (session.InGame && session.Character is { } c)
        {
            session.InGame = false;
            c.Sprite = c.SpriteOld;

            PlayerLeaving?.Invoke(session);

            // VB6 re-warps everyone left on the map so their clients reload the player list.
            foreach (var other in _sessions.PlayingOnMap(c.Map).ToList())
            {
                Warp(other, c.Map, other.Character!.X, other.Character.Y);
            }

            foreach (var other in _sessions.Playing.ToList())
            {
                _packets.FriendsList(other, _mainServer.FindCharacterServer);
            }

            _packets.LeftGame(session);
            _logger.LogInformation("{Name} ({Login}) left the game", session.Name, session.Login);
        }

        _persistence.SaveAccount(session);
        _persistence.SaveBanks(session);
    }

    // ---------------------------------------------------------------------------------------------
    // Warping and maps
    // ---------------------------------------------------------------------------------------------

    /// <summary>VB6 <c>PlayerWarp</c>.</summary>
    public void Warp(ClientSession session, int map, int x, int y)
    {
        if (session.Character is not { } c || !session.IsPlaying || map <= 0 || map > GameConstants.MaxMaps)
        {
            return;
        }

        var target = _content.Maps[map];
        if (session.Access < (byte)AccessLevel.Mapper && target.IsMember > session.Account!.IsMember)
        {
            _packets.BattleMsg(session, "This is a members-only map and can not be visited without membership.", ChatColor.BrightRed);
            GamePackets.MapDone(session);
            return;
        }

        x = Math.Clamp(x, 0, target.MaxX);
        y = Math.Clamp(y, 0, target.MaxY);

        session.Target = 0;
        session.TargetType = TargetType.None;
        _packets.Target(session);

        if (map == c.Map)
        {
            c.X = (byte)x;
            c.Y = (byte)y;
            _packets.PlayerXYToMap(session);
        }
        else
        {
            MapChanging?.Invoke(session, c.Map, map);
            var oldMap = c.Map;
            _packets.LeaveMap(session, c.Map);
            c.Map = map;
            c.X = (byte)x;
            c.Y = (byte)y;
            MapChanged?.Invoke(session, oldMap);
        }

        _packets.SpecBar(session);
        _packets.MapEquipment(session);
        foreach (var other in _sessions.PlayingOnMap(map).ToList())
        {
            _packets.MapEquipmentTo(other, session);
        }

        session.GettingMap = true;
        Warped?.Invoke(session, map);
        _packets.CheckForMap(session, map, originalMap: 0);
    }

    /// <summary>The client has checked its map cache; send the map (if needed) and everything on it.</summary>
    private void HandleNeedMap(ClientSession session, PacketReader reader)
    {
        var needsMapData = reader.ReadByte() == 1;
        if (session.Character is not { } c || c.Map == 0)
        {
            return;
        }

        if (needsMapData)
        {
            _packets.MapData(session, c.Map);
        }

        _mapItems.SendAll(c.Map, session);
        _npcs.SendAll(c.Map, session);
        SendJoinMap(session);
        _packets.ResourceCache(session);
        session.GettingMap = false;
        GamePackets.MapDone(session);
    }

    private void SendJoinMap(ClientSession session)
    {
        foreach (var other in _sessions.PlayingOnMap(session.Map).Where(o => o != session).ToList())
        {
            ClientSessions.SendTo(session, _packets.PlayerData(other));
            ClientSessions.SendTo(session, _packets.PlayerDead(other));
        }

        _sessions.SendToMapBut(session, session.Map, _packets.PlayerDead(session));
        ClientSessions.SendTo(session, _packets.PlayerDead(session));
        _sessions.SendToMap(session.Map, _packets.PlayerData(session));
    }

    private void HandleRequestNewMap(ClientSession session, PacketReader reader)
    {
        var dir = reader.ReadByte();
        if (dir <= (byte)Direction.Right)
        {
            Move(session, (Direction)dir, MovementType.Walking);
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Movement
    // ---------------------------------------------------------------------------------------------

    private void HandlePlayerMove(ClientSession session, PacketReader reader)
    {
        if (!session.IsPlaying || session.InDeath || session.StunDuration > 0)
        {
            return;
        }

        var dir = reader.ReadByte();
        var movement = reader.ReadByte();
        var clientX = reader.ReadByte();
        var clientY = reader.ReadByte();

        if (session.MovementTimer < GameLoop.Now)
        {
            session.MovementCount = 0;
            session.MovementTimer = GameLoop.Now + 1000;
        }

        if (session.MovementCount > 15)
        {
            _logger.LogWarning("{Name} ({Ip}) kicked for speed hacking", session.Name, session.Connection.RemoteIp);
            _clients.AlertMsg(session, "You have lost connection to the server!");
            return;
        }

        if (dir > (byte)Direction.Right || movement is < 1 or > 3)
        {
            return;
        }

        if (session.SpellBufferSpell > 0)
        {
            _packets.PlayerXY(session);
            return;
        }

        session.InBank = false;
        session.BankUsed = 0;
        session.InMarket = false;

        var c = session.Character!;
        if (session.StunDuration > 0 || session.InShop > 0 || c.X != clientX || c.Y != clientY)
        {
            _packets.PlayerXY(session);
            return;
        }

        PlayerMoving?.Invoke(session);
        if (session.InSpec != 0)
        {
            _packets.PlayerXY(session);
            return;
        }

        Move(session, (Direction)dir, (MovementType)movement);
        session.MovementCount++;
    }

    /// <summary>
    /// VB6 <c>ForcePlayerMove</c>: pushes the player one step (slide and threshold tiles), unless at the map edge.
    /// </summary>
    public void ForceMove(ClientSession session, Direction dir)
    {
        var c = session.Character!;
        var map = _content.Maps[c.Map];
        var atEdge = dir switch
        {
            Direction.Up => c.Y == 0,
            Direction.Left => c.X == 0,
            Direction.Down => c.Y == map.MaxY,
            Direction.Right => c.X == map.MaxX,
            _ => true,
        };

        if (!atEdge)
        {
            Move(session, dir, MovementType.Walking, sendToSelf: true);
        }
    }

    /// <summary>VB6 <c>PlayerMove</c>: one step, or onto the neighbouring map at an edge.</summary>
    private void Move(ClientSession session, Direction dir, MovementType movement, bool sendToSelf = false)
    {
        if (!session.IsPlaying || session.Account!.IsFrozen == 1)
        {
            return;
        }

        var c = session.Character!;
        c.Dir = (byte)dir;
        var mapNum = c.Map;
        if (mapNum <= 0 || mapNum > GameConstants.MaxMaps)
        {
            return;
        }

        var map = _content.Maps[mapNum];
        int x = c.X, y = c.Y;
        if (x > map.MaxX || y > map.MaxY)
        {
            return;
        }

        var moved = false;
        switch (dir)
        {
            case Direction.Up:
                var upEdge = map.Up > 0 ? 1 : 0;
                if (y > upEdge)
                {
                    y--;
                }
                else if (map.Up > 0)
                {
                    Warp(session, map.Up, x, _content.Maps[map.Up].MaxY - upEdge);
                    moved = true;
                }

                break;
            case Direction.Down:
                var downEdge = map.Down > 0 ? 1 : 0;
                if (y < map.MaxY - downEdge)
                {
                    y++;
                }
                else if (map.Down > 0)
                {
                    Warp(session, map.Down, x, downEdge);
                    moved = true;
                }

                break;
            case Direction.Left:
                var leftEdge = map.Left > 0 ? 1 : 0;
                if (x > leftEdge)
                {
                    x--;
                }
                else if (map.Left > 0)
                {
                    Warp(session, map.Left, _content.Maps[map.Left].MaxX - leftEdge, y);
                    moved = true;
                }

                break;
            case Direction.Right:
                var rightEdge = map.Right > 0 ? 1 : 0;
                if (x < map.MaxX - rightEdge)
                {
                    x++;
                }
                else if (map.Right > 0)
                {
                    Warp(session, map.Right, rightEdge, y);
                    moved = true;
                }

                break;
        }

        if (moved)
        {
            // Now on the neighbouring map; VB6 continues with that map's tile at the new position.
            mapNum = c.Map;
            map = _content.Maps[mapNum];
            x = c.X;
            y = c.Y;
        }
        else if (!IsDirBlocked(map.Tiles[c.X, c.Y].DirBlock, (byte)dir))
        {
            var tile = map.Tiles[x, y];
            var canEnter = (TileType)tile.Type switch
            {
                TileType.Blocked or TileType.Resource => false,
                TileType.SkillDoor => tile.Data1 is >= 1 and <= GameConstants.StatCount && c.Stats[tile.Data1] >= tile.Data2,
                TileType.Event => tile.Data1 > 0 && tile.Data1 < _content.Events.Length
                                  && (_content.Events[tile.Data1].WalkThrough == 1 || c.EventOpen[tile.Data1] == 1),
                _ => true,
            };

            if (canEnter)
            {
                c.X = (byte)x;
                c.Y = (byte)y;
                _packets.PlayerMove(session, movement, sendToSelf);
                moved = true;
            }
        }

        moved |= ApplyTileEffect(session, map.Tiles[x, y], dir);

        if (!moved)
        {
            // Blocked: put the client back where the server thinks it is.
            Warp(session, c.Map, c.X, c.Y);
        }

        PlayerMoved?.Invoke(session);
    }

    /// <summary>Effects of the tile the player is on (VB6 <c>PlayerMove</c>'s second Select Case).</summary>
    private bool ApplyTileEffect(ClientSession session, MapTile tile, Direction dir)
    {
        var c = session.Character!;
        for (var i = 1; i <= 4; i++)
        {
            session.Craft[i] = 0;
        }

        switch ((TileType)tile.Type)
        {
            case TileType.Warp:
                if (WarpTileOverride?.Invoke(session, tile) != true)
                {
                    Warp(session, tile.Data1, tile.Data2, tile.Data3);
                }

                return true;

            case TileType.Heal:
                var vital = (Vital)tile.Data1;
                if (vital is Vital.Hp or Vital.Mp && c.Vitals[tile.Data1] != _stats.MaxVital(session, vital))
                {
                    _packets.ActionMsg(c.Map, "+" + tile.Data2, vital == Vital.Hp ? ChatColor.BrightGreen : ChatColor.BrightBlue,
                        ActionMessageType.Scroll, c.X * 32, c.Y * 32, session);
                    c.Vitals[tile.Data1] = Math.Min(c.Vitals[tile.Data1] + tile.Data2, _stats.MaxVital(session, vital));
                    _packets.BattleMsg(session, "You feel rejuvinating forces flowing through your boy.", ChatColor.BrightGreen);
                    _packets.Vital(session, vital);
                }

                return true;

            case TileType.Trap:
                _packets.ActionMsg(c.Map, "-" + tile.Data1, ChatColor.BrightRed, ActionMessageType.Scroll, c.X * 32, c.Y * 32, session);
                if (c.Vitals[(int)Vital.Hp] - tile.Data1 <= 0)
                {
                    _combat.KillPlayer(session, null, TargetType.None);
                    _packets.BattleMsg(session, "You've been killed by a trap.", ChatColor.BrightRed);
                    return true;
                }

                c.Vitals[(int)Vital.Hp] -= tile.Data1;
                _packets.BattleMsg(session, "You've been injured by a trap.", ChatColor.BrightRed);
                _packets.Vital(session, Vital.Hp);
                _combat.PartyVitals?.Invoke(session);
                return true;

            case TileType.Threshold:
                c.Threshold = c.Threshold == 1 ? (byte)0 : (byte)1;
                ForceMove(session, dir);
                _packets.Threshold(session);
                return true;

            case TileType.Craft:
                if (tile.Data1 is > 0 and <= 5)
                {
                    session.Craft[tile.Data1] = 1;
                }

                return true;

            default:
                return TileHandlers.TryGetValue((TileType)tile.Type, out var handler) && handler(session, tile, dir);
        }
    }

    /// <summary>VB6 <c>isDirBlocked(DirBlock, dir + 1)</c>: bit (dir + 1) set means that side is blocked.</summary>
    public static bool IsDirBlocked(byte dirBlock, byte dir) => (dirBlock & (1 << (dir + 1))) != 0;

    private void HandlePlayerDir(ClientSession session, PacketReader reader)
    {
        if (session.GettingMap || !session.IsPlaying)
        {
            return;
        }

        var dir = reader.ReadByte();
        if (dir > (byte)Direction.Right)
        {
            return;
        }

        session.Character!.Dir = dir;
        _packets.PlayerDir(session);
    }

    // ---------------------------------------------------------------------------------------------
    // Misc
    // ---------------------------------------------------------------------------------------------

    private void SendWhosOnline(ClientSession session)
    {
        var others = _sessions.Playing.Where(s => s != session).Select(s => s.Name).ToList();
        var text = others.Count switch
        {
            0 => "There are no other players online.",
            1 => $"There is 1 other player online: {others[0]}.",
            _ => $"There are {others.Count} other players online: {string.Join(", ", others)}.",
        };
        _packets.PlayerMsg(session, text, ChatColor.BrightBlue);
    }

    /// <summary>VB6 resets equipment whose item no longer matches the slot (e.g. after an admin edits items).</summary>
    private void CheckEquippedItems(Character c)
    {
        for (var slot = 1; slot <= GameConstants.EquipmentCount; slot++)
        {
            var itemNum = c.Equipment[slot];
            var expected = (EquipmentSlot)slot switch
            {
                EquipmentSlot.Weapon => ItemType.Weapon,
                EquipmentSlot.Armor => ItemType.Armor,
                EquipmentSlot.Helmet => ItemType.Helmet,
                EquipmentSlot.Shield => ItemType.Shield,
                EquipmentSlot.Aura => ItemType.Aura,
                EquipmentSlot.Ring => ItemType.Ring,
                EquipmentSlot.Boots => ItemType.Boots,
                EquipmentSlot.Legs => ItemType.Legs,
                EquipmentSlot.Cosmetic => ItemType.Cosmetic,
                EquipmentSlot.CostumeRing => ItemType.CostumeRing,
                EquipmentSlot.CostumeArmor => ItemType.CostumeArmor,
                EquipmentSlot.CostumeLegs => ItemType.CostumeLegs,
                EquipmentSlot.CostumeRing2 => ItemType.CostumeRing2,
                EquipmentSlot.Necklace => ItemType.Necklace,
                EquipmentSlot.Gloves => ItemType.Gloves,
                _ => ItemType.None,
            };

            if (itemNum <= 0 || itemNum >= _content.Items.Length || _content.Items[itemNum].Type != (byte)expected)
            {
                c.Equipment[slot] = 0;
            }
        }
    }

    private void SendBlessMessage(ClientSession session)
    {
        var message = (_world.WorldBless, _world.WorldBless2) switch
        {
            (true, true) => "The world is currently blessed with an 80% EXP boost!",
            (true, false) => _options.PvP ? "The world is currently blessed with a 10% EXP boost!" : "The world is currently blessed with a 30% EXP boost!",
            (false, true) => "The world is currently blessed with a 50% EXP boost!",
            _ => null,
        };

        if (message is not null)
        {
            _packets.PlayerMsg(session, message, ChatColor.Yellow);
        }
    }

    /// <summary>Membership expiry. The end date is stored as text (m/d/yyyy).</summary>
    private void CheckMembership(ClientSession session)
    {
        var account = session.Account!;
        if (account.IsMember != 1)
        {
            return;
        }

        var text = VbString.TrimToNull(account.DateCount);
        if (!DateTime.TryParse(text, CultureInfo.GetCultureInfo("en-US"), DateTimeStyles.None, out var endDate))
        {
            _logger.LogWarning("Membership end date '{Date}' of {Login} is not a date", text, account.LoginName);
            return;
        }

        var daysLeft = (endDate.Date - DateTime.Today).Days;
        if (daysLeft > 0)
        {
            _packets.PlayerMsg(session, $"You have {daysLeft} days remaining for your membership!", ChatColor.Yellow);
            return;
        }

        _packets.PlayerMsg(session, "Your membership has expired.", ChatColor.BrightRed);
        UnequipMemberItems(session);
        var map = _content.Maps[session.Map];
        if (map.IsMember > 0)
        {
            Warp(session, map.BootMap, map.BootX, map.BootY);
        }

        account.IsMember = 0;
        _persistence.SaveAccount(session);
    }

    /// <summary>
    /// VB6 <c>MemberUnEquipItem</c>: members-only equipment goes to the inventory, else the bank, else is lost.
    /// (VB6 also stripped every item from staff accounts, and its bank branch indexed the bank with the equipment
    /// slot and an unset bank tab; here only members-only items move, into the first bank tab.)
    /// </summary>
    private void UnequipMemberItems(ClientSession session)
    {
        var c = session.Character!;
        _packets.PlayerMsg(session, "All members-only items that are currently equipped will either go into your inventory or bank. If your inventory and bank is full, you'll lose the items. If you were in an members-only area, then you will be automatically warped out.", ChatColor.BrightRed);
        for (var slot = 1; slot <= GameConstants.EquipmentCount; slot++)
        {
            var itemNum = c.Equipment[slot];
            if (!_inventory.IsValidItem(itemNum) || _content.Items[itemNum].IsMember == 0)
            {
                continue;
            }

            if (_inventory.FindOpenSlot(session, itemNum) > 0)
            {
                _inventory.Unequip(session, slot);
                continue;
            }

            var bank = session.Banks.Tabs[1];
            var bankSlot = _inventory.FindOpenBankSlot(bank, itemNum);
            if (bankSlot > 0)
            {
                bank.Items[bankSlot].Value = bank.Items[bankSlot].ItemNum == itemNum ? bank.Items[bankSlot].Value + 1 : 1;
                bank.Items[bankSlot].ItemNum = itemNum;
                Inventory.CopyRandom(c.RandomEquipment[slot], bank.RandomItems[bankSlot]);
                _persistence.SaveBanks(session);
            }

            c.Equipment[slot] = 0;
            Inventory.ClearRandom(c.RandomEquipment[slot]);
        }

        _packets.WornEquipment(session);
        _packets.MapEquipment(session);
        _persistence.SaveAccount(session);
        _sessions.SendToMap(c.Map, _packets.PlayerData(session));
    }

    /// <summary>After every warp, including same-map warps and entering the world: (player, map). Quest "reach" tasks.</summary>
    public event Action<ClientSession, int>? Warped;

    /// <summary>After every move attempt, blocked or not (VB6 <c>CheckPlayerOnItem</c> at the end of PlayerMove).</summary>
    public event Action<ClientSession>? PlayerMoved;

    /// <summary>After a player has moved to another map, with the new position set: (player, old map).</summary>
    public event Action<ClientSession, int>? MapChanged;
}
