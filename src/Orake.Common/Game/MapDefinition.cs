using static Orake.Common.Game.GameConstants;
using Orake.Common.Persistence;

namespace Orake.Common.Game;

/// <summary>
/// VB6 <c>MapRec</c> (data/maps/mapN.dat). The file is written field by field (not as one UDT), with the
/// tile grid sized by <see cref="MaxX"/>/<see cref="MaxY"/> and stored x-major.
/// </summary>
public sealed class MapDefinition : IVb6Record
{
    public string Name = new(' ', NameLength);
    public string Music = Text.VbString.NewFixed(MusicLength);
    public string Bgs = Text.VbString.NewFixed(MusicLength);
    public int Revision;
    public byte Moral;
    public int Up;
    public int Down;
    public int Left;
    public int Right;
    public int BootMap;
    public byte BootX;
    public byte BootY;
    public int Weather;
    public int WeatherIntensity;
    public int Fog;
    public int FogSpeed;
    public int FogOpacity;
    public int Red;
    public int Green;
    public int Blue;
    public int Alpha;
    public byte MaxX = MaxMapX;
    public byte MaxY = MaxMapY;
    /// <summary>Indexed [x, y], 0..MaxX and 0..MaxY inclusive.</summary>
    public MapTile[,] Tiles = CreateTiles(MaxMapX, MaxMapY);
    public readonly int[] Npcs = new int[MaxMapNpcs + 1];
    public readonly int[] NpcSpawnType = new int[MaxMapNpcs + 1];
    public byte IsMember;
    public byte Panorama;
    public byte DayNight;
    public byte LoseItems;
    public byte Minimap;
    public byte FreePvp;

    public void Visit(IVb6Visitor v)
    {
        v.FixedString(ref Name, NameLength);
        v.FixedString(ref Music, MusicLength);
        v.FixedString(ref Bgs, MusicLength);
        v.Int32(ref Revision);
        v.Byte(ref Moral);
        v.Int32(ref Up);
        v.Int32(ref Down);
        v.Int32(ref Left);
        v.Int32(ref Right);
        v.Int32(ref BootMap);
        v.Byte(ref BootX);
        v.Byte(ref BootY);
        v.Int32(ref Weather);
        v.Int32(ref WeatherIntensity);
        v.Int32(ref Fog);
        v.Int32(ref FogSpeed);
        v.Int32(ref FogOpacity);
        v.Int32(ref Red);
        v.Int32(ref Green);
        v.Int32(ref Blue);
        v.Int32(ref Alpha);
        v.Byte(ref MaxX);
        v.Byte(ref MaxY);

        if (v.IsReading)
        {
            Tiles = CreateTiles(MaxX, MaxY);
        }

        for (var x = 0; x <= MaxX; x++)
        {
            for (var y = 0; y <= MaxY; y++)
            {
                v.Record(Tiles[x, y]);
            }
        }

        for (var i = 1; i <= MaxMapNpcs; i++)
        {
            v.Int32(ref Npcs[i]);
            v.Int32(ref NpcSpawnType[i]);
        }

        v.Byte(ref IsMember);
        v.Byte(ref Panorama);
        v.Byte(ref DayNight);
        v.Byte(ref LoseItems);
        v.Byte(ref Minimap);
        v.Byte(ref FreePvp);
    }

    private static MapTile[,] CreateTiles(int maxX, int maxY)
    {
        var tiles = new MapTile[maxX + 1, maxY + 1];
        for (var x = 0; x <= maxX; x++)
        {
            for (var y = 0; y <= maxY; y++)
            {
                tiles[x, y] = new MapTile();
            }
        }

        return tiles;
    }
}

/// <summary>VB6 <c>TileRec</c>.</summary>
public sealed class MapTile : IVb6Record
{
    /// <summary>1-based. Structs, so a map's 475 tiles don't each carry a separate object per layer.</summary>
    public readonly TileLayer[] Layers = new TileLayer[MapLayerCount + 1];
    public readonly byte[] Autotile = new byte[MapLayerCount + 1];
    public byte Type;
    public int Data1;
    public int Data2;
    public int Data3;
    public string Data4 = string.Empty;
    public byte DirBlock;

    public void Visit(IVb6Visitor v)
    {
        for (var layer = 1; layer <= MapLayerCount; layer++)
        {
            v.Int32(ref Layers[layer].X);
            v.Int32(ref Layers[layer].Y);
            v.Int32(ref Layers[layer].Tileset);
        }

        v.Bytes(Autotile, 1, MapLayerCount);
        v.Byte(ref Type);
        v.Int32(ref Data1);
        v.Int32(ref Data2);
        v.Int32(ref Data3);
        v.String(ref Data4);
        v.Byte(ref DirBlock);
    }
}

/// <summary>
/// VB6 <c>TileDataRec</c>: a tileset image cell. A struct: change it through the array element
/// (<c>tile.Layers[i].X = ...</c>); a copy in a local variable doesn't write back.
/// </summary>
public struct TileLayer
{
    public int X;
    public int Y;
    public int Tileset;
}
