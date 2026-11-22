using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Storage;
using Orake.Common.Text;
using Orake.GameServer.Content;

namespace Orake.GameServer.World;

/// <summary>Shared world state that is not per-player. Only touched from the game loop (after startup).</summary>
public sealed class GameWorld
{
    private readonly GameContent _content;
    private byte[]?[] _mapCaches = [];

    public GameWorld(GameContent content)
    {
        _content = content;
    }

    /// <summary>Content revisions, indexed by <see cref="DataRevision"/>.</summary>
    public short[] DataRevisions { get; private set; } = new short[10];

    public GameMarket Market { get; private set; } = new();

    /// <summary>Resource nodes per map (1-based maps). Index 0 of each list is unused, as in VB6.</summary>
    public MapResource[][] Resources { get; private set; } = [];

    // Game clock (VB6 Options.Hour/Minute/Second; SecondPerSecond is forced to 30 at startup).
    public byte Hour;
    public byte Minute;
    public byte Second;
    public byte SecondsPerSecond = 30;

    public bool WorldBless;
    public bool WorldBless2;
    public int Bless1Seconds;
    public int Bless2Seconds;
    public bool IsShuttingDown;

    public async Task LoadAsync(IGameContentStores stores, IMarketStore market, CancellationToken cancellationToken)
    {
        DataRevisions = await stores.LoadDataRevisionsAsync(cancellationToken);
        Market = await market.LoadAsync(cancellationToken);
        _mapCaches = new byte[_content.Maps.Length][];
        Resources = new MapResource[_content.Maps.Length][];
        for (var map = 1; map < _content.Maps.Length; map++)
        {
            RebuildMap(map);
        }
    }

    /// <summary>
    /// The serialized map sent with SMapData (VB6 <c>MapCache</c>), built the first time it's asked for so maps
    /// nobody visits don't hold one.
    /// </summary>
    public byte[] MapCache(int map) => _mapCaches[map] ??= BuildMapCache(map, _content.Maps[map]);

    /// <summary>Recomputes caches after a map changes (VB6 <c>MapCache_Create</c> + <c>CacheResources</c>).</summary>
    public void RebuildMap(int map)
    {
        _mapCaches[map] = null;
        Resources[map] = BuildResources(_content.Maps[map]);
    }

    private static byte[] BuildMapCache(int mapNum, MapDefinition map)
    {
        var writer = new PacketWriter(64 * 1024);
        writer.WriteInt32(mapNum);
        writer.WriteString(VbString.Trim(map.Name));
        writer.WriteString(VbString.Trim(map.Music));
        writer.WriteString(VbString.Trim(map.Bgs));
        writer.WriteInt32(map.Revision);
        writer.WriteByte(map.Moral);
        writer.WriteInt32(map.Up);
        writer.WriteInt32(map.Down);
        writer.WriteInt32(map.Left);
        writer.WriteInt32(map.Right);
        writer.WriteInt32(map.BootMap);
        writer.WriteByte(map.BootX);
        writer.WriteByte(map.BootY);
        writer.WriteInt32(map.Weather);
        writer.WriteInt32(map.WeatherIntensity);
        writer.WriteInt32(map.Fog);
        writer.WriteInt32(map.FogSpeed);
        writer.WriteInt32(map.FogOpacity);
        writer.WriteInt32(map.Red);
        writer.WriteInt32(map.Green);
        writer.WriteInt32(map.Blue);
        writer.WriteInt32(map.Alpha);
        writer.WriteByte(map.MaxX);
        writer.WriteByte(map.MaxY);

        for (var x = 0; x <= map.MaxX; x++)
        {
            for (var y = 0; y <= map.MaxY; y++)
            {
                var tile = map.Tiles[x, y];
                for (var layer = 1; layer <= GameConstants.MapLayerCount; layer++)
                {
                    writer.WriteInt32(tile.Layers[layer].X);
                    writer.WriteInt32(tile.Layers[layer].Y);
                    writer.WriteInt32(tile.Layers[layer].Tileset);
                }

                // Autotile is a Byte in the record but VB6 sends it as a Long.
                for (var layer = 1; layer <= GameConstants.MapLayerCount; layer++)
                {
                    writer.WriteInt32(tile.Autotile[layer]);
                }

                writer.WriteByte(tile.Type);
                writer.WriteInt32(tile.Data1);
                writer.WriteInt32(tile.Data2);
                writer.WriteInt32(tile.Data3);
                writer.WriteString(tile.Data4);
                writer.WriteByte(tile.DirBlock);
            }
        }

        for (var i = 1; i <= GameConstants.MaxMapNpcs; i++)
        {
            writer.WriteInt32(map.Npcs[i]);
            writer.WriteInt32(map.NpcSpawnType[i]);
        }

        writer.WriteByte(map.IsMember);
        writer.WriteByte(map.Panorama);
        writer.WriteByte(map.DayNight);
        writer.WriteByte(map.LoseItems);
        writer.WriteByte(map.Minimap);
        writer.WriteByte(map.FreePvp);
        return writer.ToArray();
    }

    /// <summary>
    /// Resource tiles in x-major order. (VB6 stopped scanning the whole map at the first resource tile without a
    /// resource number and left the count at 0; here such tiles are simply skipped.)
    /// </summary>
    private MapResource[] BuildResources(MapDefinition map)
    {
        var resources = new List<MapResource> { new() };
        for (var x = 0; x <= map.MaxX; x++)
        {
            for (var y = 0; y <= map.MaxY; y++)
            {
                var tile = map.Tiles[x, y];
                if (tile.Type != (byte)TileType.Resource || tile.Data1 <= 0 || tile.Data1 >= _content.Resources.Length)
                {
                    continue;
                }

                resources.Add(new MapResource { X = x, Y = y, Health = _content.Resources[tile.Data1].Health });
            }
        }

        return resources.ToArray();
    }
}

/// <summary>A resource node on a map (VB6 <c>MapResourceRec</c>).</summary>
public sealed class MapResource
{
    public byte State;
    /// <summary>When the node was emptied; it refills after the resource's respawn time.</summary>
    public long EmptiedAt;
    public int X;
    public int Y;
    public int Health;
}

/// <summary>Loads world state after content (hosted services start in registration order).</summary>
public sealed class GameWorldLoader : IHostedService
{
    private readonly GameWorld _world;
    private readonly IGameContentStores _stores;
    private readonly IMarketStore _market;
    private readonly MapItemService _mapItems;
    private readonly NpcService _npcs;
    private readonly ILogger<GameWorldLoader> _logger;

    public GameWorldLoader(GameWorld world, IGameContentStores stores, IMarketStore market, MapItemService mapItems, NpcService npcs, ILogger<GameWorldLoader> logger)
    {
        _world = world;
        _stores = stores;
        _market = market;
        _mapItems = mapItems;
        _npcs = npcs;
        _logger = logger;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await _world.LoadAsync(_stores, _market, cancellationToken);
        _mapItems.SpawnAll();
        _npcs.SpawnAll();
        _logger.LogInformation("World ready: {Resources} resource nodes, market loaded", _world.Resources.Sum(r => r?.Length - 1 ?? 0));
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
