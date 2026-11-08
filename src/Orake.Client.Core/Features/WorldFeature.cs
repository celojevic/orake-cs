using Orake.Client.Core.State;
using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Protocol;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.Core.Features;

/// <summary>Maps, players on the map, and movement.</summary>
public sealed class WorldFeature(GameClient client) : ClientFeature(client)
{
    /// <summary>Tile size in pixels (VB6 <c>PIC_X</c>/<c>PIC_Y</c>); movement offsets start one tile back.</summary>
    public const int TileSize = 32;

    /// <summary>Raised before a map change clears the map's NPCs, items and effects (VB6 <c>ClearMapNpcs</c> etc.); other features hook it.</summary>
    public event Action? MapChanging;

    public override void Register()
    {
        Handle(ServerPacket.CheckForMap, HandleCheckForMap);
        Handle(ServerPacket.MapData, HandleMapData);
        Handle(ServerPacket.MapDone, HandleMapDone);
        Handle(ServerPacket.PlayerData, HandlePlayerData);
        Handle(ServerPacket.Left, HandleLeft);
        Handle(ServerPacket.PlayerMove, HandlePlayerMove);
        Handle(ServerPacket.PlayerDir, HandlePlayerDir);
        Handle(ServerPacket.PlayerXY, r => SetPosition(State.Me, r));
        Handle(ServerPacket.PlayerXYMap, r => SetPosition(PlayerAt(r.ReadInt32()), r));
    }

    // ---- Senders ----

    /// <summary>VB6 <c>SendPlayerMove</c>: our direction, movement type and the tile we moved to.</summary>
    public void SendPlayerMove()
    {
        if (State.Me is not { } me)
        {
            return;
        }

        var p = Packet(ClientPacket.PlayerMove, 8);
        p.WriteByte((byte)me.Dir);
        p.WriteByte((byte)me.Moving);
        p.WriteByte((byte)me.X);
        p.WriteByte((byte)me.Y);
        Send(p);
    }

    public void SendPlayerDir()
    {
        if (State.Me is not { } me)
        {
            return;
        }

        var p = Packet(ClientPacket.PlayerDir, 8);
        p.WriteByte((byte)me.Dir);
        Send(p);
    }

    /// <summary>Walking off the map edge (VB6 <c>SendPlayerRequestNewMap</c>).</summary>
    public void SendPlayerRequestNewMap()
    {
        if (State.Me is not { } me)
        {
            return;
        }

        var p = Packet(ClientPacket.RequestNewMap, 8);
        p.WriteByte((byte)me.Dir);
        Send(p);
    }

    /// <summary>
    /// Steps our player one tile and tells the server (the network half of VB6 <c>CheckMovement</c>/<c>MovePlayer</c>).
    /// Collision checks belong to the front end's input code; the server re-checks every move anyway.
    /// </summary>
    public void Move(Direction direction, MovementType movement = MovementType.Walking)
    {
        if (State.Me is not { } me || !State.CanMove)
        {
            return;
        }

        me.Dir = direction;
        me.Moving = movement;

        // The packet carries the tile we're leaving; the server checks it against where it thinks we are.
        SendPlayerMove();
        switch (direction)
        {
            case Direction.Up:
                me.Y--;
                me.YOffset = TileSize;
                break;
            case Direction.Down:
                me.Y++;
                me.YOffset = -TileSize;
                break;
            case Direction.Left:
                me.X--;
                me.XOffset = TileSize;
                break;
            case Direction.Right:
                me.X++;
                me.XOffset = -TileSize;
                break;
        }

        // Stepping onto a warp: stop moving until the new map arrives. (VB6 checked this only when the offsets were
        // already 0, which never happens right after a step, so the check never fired; the server's CheckForMap
        // does the same job.)
    }

    // ---- Handlers ----

    private void HandleCheckForMap(PacketReader r)
    {
        for (var i = 1; i < State.Players.Length; i++)
        {
            if (i != State.MyIndex)
            {
                State.Players[i].Map = 0;
            }
        }

        MapChanging?.Invoke();
        State.Map = new MapDefinition();

        // The first long is the real map when on an instance (then the instanced number follows), else 0.
        var instance = r.ReadInt32();
        int map;
        if (instance > 0)
        {
            map = instance;
            State.InstanceMapNumber = r.ReadInt32();
        }
        else
        {
            map = r.ReadInt32();
            State.InstanceMapNumber = 0;
        }

        var revision = r.ReadInt32();
        State.MapNumber = map;
        State.CanMove = false;

        var needMap = true;
        if (!IsInstanceMap(map) && Client.Cache.TryLoadMap(map, out var cached))
        {
            State.Map = cached;
            needMap = cached.Revision != revision;
        }

        var p = Packet(ClientPacket.NeedMap, 8);
        p.WriteByte(needMap ? (byte)1 : (byte)0);
        Send(p);
        State.GettingMap = true;
    }

    /// <summary>VB6 <c>InInstanceMap</c>: maps 301-500 are instance templates and are always downloaded.</summary>
    public static bool IsInstanceMap(int map) => map is > 300 and <= 500;

    private void HandleMapData(PacketReader r)
    {
        var mapNumber = r.ReadInt32();
        var map = new MapDefinition
        {
            Name = r.ReadString(),
            Music = r.ReadString(),
            Bgs = r.ReadString(),
            Revision = r.ReadInt32(),
            Moral = r.ReadByte(),
            Up = r.ReadInt32(),
            Down = r.ReadInt32(),
            Left = r.ReadInt32(),
            Right = r.ReadInt32(),
            BootMap = r.ReadInt32(),
            BootX = r.ReadByte(),
            BootY = r.ReadByte(),
            Weather = r.ReadInt32(),
            WeatherIntensity = r.ReadInt32(),
            Fog = r.ReadInt32(),
            FogSpeed = r.ReadInt32(),
            FogOpacity = r.ReadInt32(),
            Red = r.ReadInt32(),
            Green = r.ReadInt32(),
            Blue = r.ReadInt32(),
            Alpha = r.ReadInt32(),
        };

        map.MaxX = r.ReadByte();
        map.MaxY = r.ReadByte();
        map.Tiles = new MapTile[map.MaxX + 1, map.MaxY + 1];
        for (var x = 0; x <= map.MaxX; x++)
        {
            for (var y = 0; y <= map.MaxY; y++)
            {
                var tile = map.Tiles[x, y] = new MapTile();
                for (var layer = 1; layer <= MapLayerCount; layer++)
                {
                    tile.Layers[layer].X = r.ReadInt32();
                    tile.Layers[layer].Y = r.ReadInt32();
                    tile.Layers[layer].Tileset = r.ReadInt32();
                }

                for (var layer = 1; layer <= MapLayerCount; layer++)
                {
                    tile.Autotile[layer] = (byte)r.ReadInt32();
                }

                tile.Type = r.ReadByte();
                tile.Data1 = r.ReadInt32();
                tile.Data2 = r.ReadInt32();
                tile.Data3 = r.ReadInt32();
                tile.Data4 = r.ReadString();
                tile.DirBlock = r.ReadByte();
            }
        }

        for (var i = 1; i <= MaxMapNpcs; i++)
        {
            map.Npcs[i] = r.ReadInt32();
            map.NpcSpawnType[i] = r.ReadInt32();
        }

        map.IsMember = r.ReadByte();
        map.Panorama = r.ReadByte();
        map.DayNight = r.ReadByte();
        map.LoseItems = r.ReadByte();
        map.Minimap = r.ReadByte();
        map.FreePvp = r.ReadByte();

        if (r.HasFailed)
        {
            Client.Log($"Map {mapNumber} data was truncated; ignoring it.");
            return;
        }

        State.Map = map;
        Client.Cache.SaveMap(mapNumber, map);
    }

    private void HandleMapDone(PacketReader r)
    {
        var music = State.Map.Music.Trim();
        Events.RaiseMapMusic(music.Length == 0 || music == "None." ? null : music);

        var effects = State.Effects;
        var map = State.Map;
        effects.Weather = map.Weather;
        effects.WeatherIntensity = map.WeatherIntensity;
        effects.Fog = map.Fog;
        effects.FogSpeed = map.FogSpeed;
        effects.FogOpacity = map.FogOpacity;
        effects.TintRed = map.Red;
        effects.TintGreen = map.Green;
        effects.TintBlue = map.Blue;
        effects.TintAlpha = map.Alpha;
        State.GettingMap = false;
        State.CanMove = true;
        Events.RaiseMapLoaded();
    }

    private void HandlePlayerData(PacketReader r)
    {
        var index = r.ReadInt32();
        if (PlayerAt(index) is not { } player)
        {
            return;
        }

        player.Name = r.ReadString();
        player.Level = r.ReadByte();
        player.Sprite = r.ReadInt32();
        player.Map = r.ReadInt32();
        player.X = r.ReadByte();
        player.Y = r.ReadByte();
        player.Dir = (Direction)r.ReadByte();
        player.Access = r.ReadByte();
        player.Pk = r.ReadByte();
        player.Class = r.ReadInt32();
        player.TenSecondLogoutTimer = r.ReadInt32();
        player.KillCount = r.ReadInt32();
        player.ItemLeft = r.ReadInt32();
        player.ItemRight = r.ReadInt32();
        for (var s = 1; s <= StatCount; s++)
        {
            player.EquipmentStats[s] = r.ReadInt32();
            player.Stats[s] = r.ReadInt32();
        }

        if (r.ReadByte() == 1)
        {
            player.GuildName = r.ReadString();
            player.GuildTag = r.ReadString();
            player.GuildColor = r.ReadInt32();
        }
        else
        {
            player.GuildName = string.Empty;
            player.GuildTag = string.Empty;
            player.GuildColor = 0;
        }

        player.CtfTeam = r.ReadByte();
        player.IsMember = r.ReadByte();
        player.Spec = r.ReadByte();

        var pet = player.Pet;
        if (r.ReadByte() == 1)
        {
            pet.Alive = true;
            pet.Name = r.ReadString();
            pet.Sprite = r.ReadInt32();
            pet.Health = r.ReadInt32();
            pet.Mana = r.ReadInt32();
            pet.Level = r.ReadInt32();
            for (var s = 1; s <= StatCount; s++)
            {
                pet.Stats[s] = r.ReadByte();
            }

            for (var s = 1; s <= MaxPetSpells; s++)
            {
                pet.Spells[s] = r.ReadInt32();
            }

            pet.X = r.ReadByte();
            pet.Y = r.ReadByte();
            pet.Dir = (Direction)r.ReadByte();
            pet.MaxHp = r.ReadInt32();
            pet.MaxMp = r.ReadInt32();
            pet.AttackBehaviour = r.ReadInt32();
            pet.Moving = 0;
            pet.XOffset = 0;
            pet.YOffset = 0;
        }
        else
        {
            pet.Alive = false;
        }

        player.Invisible = r.ReadByte() != 0;
        player.IsFrozen = r.ReadByte() != 0;
        player.Transformed = r.ReadByte();
        StopMoving(player);
    }

    private void HandleLeft(PacketReader r)
    {
        var index = r.ReadInt32();
        if (PlayerAt(index) is not { } player || index == State.MyIndex)
        {
            return;
        }

        // Party members stay known (for the party window); they just leave the map.
        if (State.Party.Contains(index))
        {
            player.Map = 0;
            return;
        }

        State.ClearPlayer(index);
    }

    private void HandlePlayerMove(PacketReader r)
    {
        if (PlayerAt(r.ReadInt32()) is not { } player)
        {
            return;
        }

        player.X = r.ReadByte();
        player.Y = r.ReadByte();
        player.Dir = (Direction)r.ReadByte();
        player.Moving = (MovementType)r.ReadByte();
        player.XOffset = 0;
        player.YOffset = 0;
        switch (player.Dir)
        {
            case Direction.Up:
                player.YOffset = TileSize;
                break;
            case Direction.Down:
                player.YOffset = -TileSize;
                break;
            case Direction.Left:
                player.XOffset = TileSize;
                break;
            case Direction.Right:
                player.XOffset = -TileSize;
                break;
        }
    }

    private void HandlePlayerDir(PacketReader r)
    {
        if (PlayerAt(r.ReadInt32()) is not { } player)
        {
            return;
        }

        player.Dir = (Direction)r.ReadByte();
        StopMoving(player);
    }

    private static void SetPosition(ClientPlayer? player, PacketReader r)
    {
        if (player is null)
        {
            return;
        }

        player.X = r.ReadByte();
        player.Y = r.ReadByte();
        player.Dir = (Direction)r.ReadByte();
        StopMoving(player);
    }

    private static void StopMoving(ClientPlayer player)
    {
        player.Moving = 0;
        player.XOffset = 0;
        player.YOffset = 0;
    }
}
