using Microsoft.Extensions.Logging;
using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Protocol;
using Orake.Common.Storage;
using Orake.Common.Text;
using Orake.GameServer.Content;
using Orake.GameServer.Networking;
using Orake.GameServer.World;

namespace Orake.GameServer.Features;

/// <summary>
/// The map editor (VB6 HandleRequestEditMap, HandleMapData) and the event editor (Events_HandleRequestEditEvents,
/// Events_HandleSaveEventData). Players load events through <see cref="EventFeature"/>.
/// </summary>
public sealed class MapEventEditorFeature : IGameFeature
{
    // Smallest wire size of one tile, sub-event and sub-event value; used to reject impossible counts before
    // allocating (VB6 ReDim'd whatever the client claimed).
    private const int MinTileBytes = (GameConstants.MapLayerCount * 16) + 1 + 12 + 4 + 1;
    private const int MinSubEventBytes = 12;

    private readonly ClientSessions _sessions;
    private readonly GameContent _content;
    private readonly GameWorld _world;
    private readonly GamePackets _packets;
    private readonly IGameContentStores _stores;
    private readonly MapItemService _mapItems;
    private readonly NpcService _npcs;
    private readonly WorldFeature _worldFeature;
    private readonly ILogger<MapEventEditorFeature> _logger;
    private readonly ILogger _adminLog;

    public MapEventEditorFeature(
        ClientSessions sessions,
        GameContent content,
        GameWorld world,
        GamePackets packets,
        IGameContentStores stores,
        MapItemService mapItems,
        NpcService npcs,
        WorldFeature worldFeature,
        ILoggerFactory loggerFactory)
    {
        _sessions = sessions;
        _content = content;
        _world = world;
        _packets = packets;
        _stores = stores;
        _mapItems = mapItems;
        _npcs = npcs;
        _worldFeature = worldFeature;
        _logger = loggerFactory.CreateLogger<MapEventEditorFeature>();
        _adminLog = loggerFactory.CreateLogger("Orake.AdminLog");
    }

    public void Register(ClientPacketRouter router)
    {
        router.Register(ClientPacket.RequestEditMap, HandleRequestEditMap);
        router.Register(ClientPacket.MapData, HandleMapData);
        router.Register(ClientPacket.RequestEditEvents, HandleRequestEditEvents);
        router.Register(ClientPacket.SaveEventData, HandleSaveEventData);
    }

    // ---------------------------------------------------------------------------------------------
    // Map editor
    // ---------------------------------------------------------------------------------------------

    private void HandleRequestEditMap(ClientSession session, PacketReader reader)
    {
        if (session.Access < (byte)AccessLevel.Mapper)
        {
            return;
        }

        ClientSessions.SendTo(session, ClientSessions.Packet(ServerPacket.EditMap, 4));
        _adminLog.LogInformation("{Name} edit map", session.Name);
    }

    /// <summary>
    /// The map editor saves the whole map the admin is standing on. The map is parsed into a new record and only
    /// replaces the old one when the packet was complete (VB6 cleared the map first and kept whatever a truncated
    /// packet left behind).
    /// </summary>
    private async Task HandleMapData(ClientSession session, PacketReader reader)
    {
        if (session.Access < (byte)AccessLevel.Mapper || !session.IsPlaying || session.Character is not { } c)
        {
            return;
        }

        var mapNum = c.Map;
        if (mapNum < 1 || mapNum >= _content.Maps.Length)
        {
            return;
        }

        var map = ReadMap(reader, _content.Maps[mapNum].Revision + 1);
        if (map is null)
        {
            _logger.LogWarning("Rejected an incomplete map save from {Name} for map #{Map}", session.Name, mapNum);
            return;
        }

        _content.Maps[mapNum] = map;

        // VB6 ClearMapNpc ReDim'd the map's NPC slots (all of them, respawn timers included) before respawning.
        var npcs = _npcs.On(mapNum);
        for (var slot = 1; slot <= GameConstants.MaxMapNpcs; slot++)
        {
            npcs[slot] = new MapNpc();
        }

        foreach (var player in _sessions.PlayingOnMap(mapNum))
        {
            _npcs.SendAll(mapNum, player);
        }

        _npcs.SpawnMap(mapNum);
        _mapItems.ResetMap(mapNum);
        _world.RebuildMap(mapNum);

        // Everyone on the map (the mapper included) is "warped" in place: CheckForMap carries the new revision, so
        // clients request the new map data.
        foreach (var player in _sessions.PlayingOnMap(mapNum).ToList())
        {
            _worldFeature.Warp(player, mapNum, player.Character!.X, player.Character.Y);
        }

        _adminLog.LogInformation("{Name} saved map data", session.Name);

        try
        {
            await _stores.Maps.SaveAsync(mapNum, map);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not save map #{Map}", mapNum);
        }
    }

    /// <summary>The CMapData layout (the client's SendMap): the SMapData map cache without the map number.</summary>
    private static MapDefinition? ReadMap(PacketReader reader, int revision)
    {
        var map = new MapDefinition
        {
            Name = VbString.ToFixed(reader.ReadString(), GameConstants.NameLength),
            Music = VbString.ToFixed(reader.ReadString(), GameConstants.MusicLength),
            Bgs = VbString.ToFixed(reader.ReadString(), GameConstants.MusicLength),
            Revision = revision,
            Moral = reader.ReadByte(),
            Up = reader.ReadInt32(),
            Down = reader.ReadInt32(),
            Left = reader.ReadInt32(),
            Right = reader.ReadInt32(),
            BootMap = reader.ReadInt32(),
            BootX = reader.ReadByte(),
            BootY = reader.ReadByte(),
            Weather = reader.ReadInt32(),
            WeatherIntensity = reader.ReadInt32(),
            Fog = reader.ReadInt32(),
            FogSpeed = reader.ReadInt32(),
            FogOpacity = reader.ReadInt32(),
            Red = reader.ReadInt32(),
            Green = reader.ReadInt32(),
            Blue = reader.ReadInt32(),
            Alpha = reader.ReadInt32(),
            MaxX = reader.ReadByte(),
            MaxY = reader.ReadByte(),
        };

        if (reader.HasFailed || reader.Remaining < (map.MaxX + 1) * (map.MaxY + 1) * MinTileBytes)
        {
            return null;
        }

        map.Tiles = new MapTile[map.MaxX + 1, map.MaxY + 1];
        for (var x = 0; x <= map.MaxX; x++)
        {
            for (var y = 0; y <= map.MaxY; y++)
            {
                var tile = new MapTile();
                for (var layer = 1; layer <= GameConstants.MapLayerCount; layer++)
                {
                    tile.Layers[layer].X = reader.ReadInt32();
                    tile.Layers[layer].Y = reader.ReadInt32();
                    tile.Layers[layer].Tileset = reader.ReadInt32();
                }

                // Sent as a Long, stored as a Byte (VB6 raised an overflow error above 255).
                for (var layer = 1; layer <= GameConstants.MapLayerCount; layer++)
                {
                    tile.Autotile[layer] = unchecked((byte)reader.ReadInt32());
                }

                tile.Type = reader.ReadByte();
                tile.Data1 = reader.ReadInt32();
                tile.Data2 = reader.ReadInt32();
                tile.Data3 = reader.ReadInt32();
                tile.Data4 = reader.ReadString();
                tile.DirBlock = reader.ReadByte();
                map.Tiles[x, y] = tile;
            }
        }

        for (var i = 1; i <= GameConstants.MaxMapNpcs; i++)
        {
            map.Npcs[i] = reader.ReadInt32();
            map.NpcSpawnType[i] = reader.ReadInt32();
        }

        map.IsMember = reader.ReadByte();
        map.Panorama = reader.ReadByte();
        map.DayNight = reader.ReadByte();
        map.LoseItems = reader.ReadByte();
        map.Minimap = reader.ReadByte();
        map.FreePvp = reader.ReadByte();
        return reader.HasFailed ? null : map;
    }

    // ---------------------------------------------------------------------------------------------
    // Event editor
    // ---------------------------------------------------------------------------------------------

    private void HandleRequestEditEvents(ClientSession session, PacketReader reader)
    {
        if (session.Access < (byte)AccessLevel.Developer)
        {
            return;
        }

        ClientSessions.SendTo(session, ClientSessions.Packet(ServerPacket.EventEditor, 4));
    }

    /// <summary>
    /// Saves one event definition. VB6 only stored it, so players kept the old definition until they logged in
    /// again; it is now also sent to everyone in game.
    /// </summary>
    private async Task HandleSaveEventData(ClientSession session, PacketReader reader)
    {
        if (session.Access < (byte)AccessLevel.Developer)
        {
            return;
        }

        var eventNum = reader.ReadInt32();
        if (reader.HasFailed || eventNum < 1 || eventNum > GameConstants.MaxEvents || eventNum >= _content.Events.Length)
        {
            return;
        }

        var definition = ReadEvent(reader);
        if (definition is null)
        {
            _logger.LogWarning("Rejected an incomplete event save from {Name} for event #{Event}", session.Name, eventNum);
            return;
        }

        _content.Events[eventNum] = definition;
        foreach (var player in _sessions.Playing)
        {
            _packets.EventData(player, eventNum);
        }

        try
        {
            await _stores.Events.SaveAsync(eventNum, definition);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not save event #{Event}", eventNum);
        }
    }

    /// <summary>The CSaveEventData layout after the event number (same as SEventData).</summary>
    private static EventDefinition? ReadEvent(PacketReader reader)
    {
        var e = new EventDefinition
        {
            Name = VbString.ToFixed(reader.ReadString(), GameConstants.NameLength),
            CheckSwitch = reader.ReadByte(),
            CheckVariable = reader.ReadByte(),
            CheckHasItem = reader.ReadByte(),
            SwitchIndex = reader.ReadInt32(),
            SwitchCompare = reader.ReadByte(),
            VariableIndex = reader.ReadInt32(),
            VariableCompare = reader.ReadByte(),
            VariableCondition = reader.ReadInt32(),
            HasItemIndex = reader.ReadInt32(),
        };

        var subCount = reader.ReadInt32();
        if (reader.HasFailed || subCount > reader.Remaining / MinSubEventBytes)
        {
            return null;
        }

        if (subCount > 0)
        {
            e.SubEvents = GameConstants.OneBased<SubEvent>(subCount);
            for (var s = 1; s <= subCount; s++)
            {
                var sub = e.SubEvents[s];
                sub.Type = reader.ReadInt32();

                var textCount = reader.ReadInt32();
                if (reader.HasFailed || textCount > reader.Remaining / 4)
                {
                    return null;
                }

                if (textCount > 0)
                {
                    sub.Text = new string[textCount + 1];
                    sub.Text[0] = VbString.NewFixed(EventDefinition.TextLength);
                    for (var t = 1; t <= textCount; t++)
                    {
                        sub.Text[t] = VbString.ToFixed(reader.ReadString(), EventDefinition.TextLength);
                    }
                }

                var dataCount = reader.ReadInt32();
                if (reader.HasFailed || dataCount > reader.Remaining / 4)
                {
                    return null;
                }

                if (dataCount > 0)
                {
                    sub.Data = new int[dataCount + 1];
                    for (var d = 1; d <= dataCount; d++)
                    {
                        sub.Data[d] = reader.ReadInt32();
                    }
                }
            }
        }

        e.Trigger = reader.ReadByte();
        e.WalkThrough = reader.ReadByte();
        e.Animated = reader.ReadByte();
        for (var g = 0; g <= 2; g++)
        {
            e.Graphic[g] = reader.ReadInt32();
        }

        return reader.HasFailed ? null : e;
    }
}
