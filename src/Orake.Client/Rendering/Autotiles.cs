using Orake.Common.Game;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.Rendering;

/// <summary>
/// The cached autotile layout of a map (VB6 <c>Autotile()</c>, <c>initAutotiles</c>, <c>CalculateAutotile</c>,
/// <c>CacheRenderState</c> and the <c>Calculate*_Normal/Cliff/Waterfall</c>, <c>placeAutotile</c>, <c>checkTileMatch</c>
/// family). Each autotile layer of a tile is drawn as four 16x16 quarters picked from the 64x96 autotile sheet by
/// looking at the neighbouring tiles. Pure logic: no textures, so it can be tested.
/// </summary>
public sealed class Autotiles
{
    /// <summary>VB6 <c>AUTOTILE_*</c>: <see cref="MapTile.Autotile"/> values.</summary>
    public const byte AutotileNone = 0, AutotileNormal = 1, AutotileFake = 2, AutotileAnim = 3, AutotileCliff = 4, AutotileWaterfall = 5;

    /// <summary>VB6 <c>RENDER_STATE_*</c>.</summary>
    public const int RenderStateNone = 0, RenderStateNormal = 1, RenderStateAutotile = 2;

    /// <summary>VB6 <c>AUTO_*</c> situations.</summary>
    private const int AutoInner = 1, AutoOuter = 2, AutoHorizontal = 3, AutoVertical = 4, AutoFill = 5;

    /// <summary>
    /// The sub-tile source positions, 1-based by quarter (NW, NE, SW, SE), for the letter groups a-d (inner, VB6
    /// <c>autoInner</c>), e-h (<c>autoNW</c>), i-l (<c>autoNE</c>), m-p (<c>autoSW</c>) and q-t (<c>autoSE</c>).
    /// </summary>
    private static readonly (int X, int Y)[][] Groups =
    [
        [default, (32, 0), (48, 0), (32, 16), (48, 16)],
        [default, (0, 32), (16, 32), (0, 48), (16, 48)],
        [default, (32, 32), (48, 32), (32, 48), (48, 48)],
        [default, (0, 64), (16, 64), (0, 80), (16, 80)],
        [default, (32, 64), (48, 64), (32, 80), (48, 80)],
    ];

    private readonly MapDefinition _map;
    private readonly AutotileTile[,] _tiles;

    private Autotiles(MapDefinition map)
    {
        _map = map;
        _tiles = new AutotileTile[map.MaxX + 1, map.MaxY + 1];
        for (var x = 0; x <= map.MaxX; x++)
        {
            for (var y = 0; y <= map.MaxY; y++)
            {
                _tiles[x, y] = new AutotileTile();
            }
        }
    }

    /// <summary>The layout of tile (x, y); the map's own size.</summary>
    public AutotileTile this[int x, int y] => _tiles[x, y];

    public int MaxX => _map.MaxX;

    public int MaxY => _map.MaxY;

    /// <summary>
    /// VB6 <c>initAutotiles</c>: calculates the quarters and render state of every layer of every tile.
    /// <paramref name="tilesetCount"/> is VB6 <c>NumTileSets</c>; a layer using a tileset above it isn't drawn.
    /// </summary>
    public static Autotiles Build(MapDefinition map, int tilesetCount)
    {
        var autotiles = new Autotiles(map);
        for (var x = 0; x <= map.MaxX; x++)
        {
            for (var y = 0; y <= map.MaxY; y++)
            {
                for (var layer = 1; layer <= MapLayerCount; layer++)
                {
                    autotiles.CalculateAutotile(x, y, layer);
                    autotiles.CacheRenderState(x, y, layer, tilesetCount);
                }
            }
        }

        return autotiles;
    }

    /// <summary>The source position of a sub-tile letter 'a'..'t' (VB6 <c>placeAutotile</c>'s table).</summary>
    public static (int X, int Y) Letter(char letter)
    {
        var index = letter - 'a';
        return Groups[index / 4][(index % 4) + 1];
    }

    /// <summary>VB6 <c>CacheRenderState</c>.</summary>
    private void CacheRenderState(int x, int y, int layer, int tilesetCount)
    {
        var tile = _map.Tiles[x, y];
        var cache = _tiles[x, y].Layers[layer];
        if (tile.Layers[layer].Tileset <= 0 || tile.Layers[layer].Tileset > tilesetCount)
        {
            cache.RenderState = RenderStateNone;
            return;
        }

        if (tile.Autotile[layer] is AutotileNone or AutotileFake)
        {
            cache.RenderState = RenderStateNormal;
            return;
        }

        cache.RenderState = RenderStateAutotile;
        for (var quarter = 1; quarter <= 4; quarter++)
        {
            cache.SrcX[quarter] = (tile.Layers[layer].X * 32) + cache.QuarterX[quarter];
            cache.SrcY[quarter] = (tile.Layers[layer].Y * 32) + cache.QuarterY[quarter];
        }
    }

    /// <summary>VB6 <c>CalculateAutotile</c>.</summary>
    private void CalculateAutotile(int x, int y, int layer)
    {
        switch (_map.Tiles[x, y].Autotile[layer])
        {
            case AutotileNormal or AutotileAnim:
                CalculateNormal(layer, x, y);
                break;
            case AutotileCliff:
                CalculateCliff(layer, x, y);
                break;
            case AutotileWaterfall:
                CalculateWaterfall(layer, x, y);
                break;
        }
    }

    /// <summary>
    /// VB6 <c>CalculateNW_Normal</c>, <c>CalculateNE_Normal</c>, <c>CalculateSW_Normal</c>, <c>CalculateSE_Normal</c>.
    /// For each quarter: the corner neighbour, and the two side neighbours (vertical, horizontal).
    /// </summary>
    private void CalculateNormal(int layer, int x, int y)
    {
        // NW: N and W are the sides, NW the corner.
        PlaceNormal(layer, x, y, 1, Match(layer, x, y, 0, -1), Match(layer, x, y, -1, 0), Match(layer, x, y, -1, -1), "emiaq");
        PlaceNormal(layer, x, y, 2, Match(layer, x, y, 0, -1), Match(layer, x, y, 1, 0), Match(layer, x, y, 1, -1), "jrfbn");
        PlaceNormal(layer, x, y, 3, Match(layer, x, y, 0, 1), Match(layer, x, y, -1, 0), Match(layer, x, y, -1, 1), "ogsck");
        PlaceNormal(layer, x, y, 4, Match(layer, x, y, 0, 1), Match(layer, x, y, 1, 0), Match(layer, x, y, 1, 1), "tlpdh");
    }

    /// <summary>
    /// The situation of a normal autotile quarter. <paramref name="letters"/> are the sub-tiles for inner, vertical
    /// (the vertical neighbour matches), horizontal, outer and fill, in that order.
    /// </summary>
    private void PlaceNormal(int layer, int x, int y, int quarter, bool vertical, bool horizontal, bool corner, string letters)
    {
        var situation = Situation(vertical, horizontal, corner, cliff: false);
        if (situation > 0)
        {
            PlaceAutotile(layer, x, y, quarter, SituationLetter(situation, letters));
        }
    }

    /// <summary>VB6 <c>CalculateNW_Cliff</c> ... <c>CalculateSE_Cliff</c>: like normal, but no outer corners.</summary>
    private void CalculateCliff(int layer, int x, int y)
    {
        PlaceCliff(layer, x, y, 1, Match(layer, x, y, 0, -1), Match(layer, x, y, -1, 0), Match(layer, x, y, -1, -1), "emi q");
        PlaceCliff(layer, x, y, 2, Match(layer, x, y, 0, -1), Match(layer, x, y, 1, 0), Match(layer, x, y, 1, -1), "jrf n");
        PlaceCliff(layer, x, y, 3, Match(layer, x, y, 0, 1), Match(layer, x, y, -1, 0), Match(layer, x, y, -1, 1), "ogs k");
        PlaceCliff(layer, x, y, 4, Match(layer, x, y, 0, 1), Match(layer, x, y, 1, 0), Match(layer, x, y, 1, 1), "tlp h");
    }

    private void PlaceCliff(int layer, int x, int y, int quarter, bool vertical, bool horizontal, bool corner, string letters)
    {
        var situation = Situation(vertical, horizontal, corner, cliff: true);
        if (situation > 0)
        {
            PlaceAutotile(layer, x, y, quarter, SituationLetter(situation, letters));
        }
    }

    /// <summary>VB6 <c>CalculateNW_Waterfall</c> ... <c>CalculateSE_Waterfall</c>: only the sides matter.</summary>
    private void CalculateWaterfall(int layer, int x, int y)
    {
        var west = Match(layer, x, y, -1, 0);
        var east = Match(layer, x, y, 1, 0);
        PlaceAutotile(layer, x, y, 1, west ? 'i' : 'e');
        PlaceAutotile(layer, x, y, 2, east ? 'f' : 'j');
        PlaceAutotile(layer, x, y, 3, west ? 'k' : 'g');
        PlaceAutotile(layer, x, y, 4, east ? 'h' : 'l');
    }

    /// <summary>
    /// The VB6 situation tests, applied in the VB6 order so later ones win. A cliff has no outer corner and tests
    /// inner last; when nothing applies (cliff: both sides match but not the corner) no quarter is placed and it
    /// keeps its previous position (0, 0), as in VB6.
    /// </summary>
    internal static int Situation(bool vertical, bool horizontal, bool corner, bool cliff)
    {
        var situation = 0;
        if (!cliff && !vertical && !horizontal)
        {
            situation = AutoInner;
        }

        if (!vertical && horizontal)
        {
            situation = AutoHorizontal;
        }

        if (vertical && !horizontal)
        {
            situation = AutoVertical;
        }

        if (!cliff && !corner && vertical && horizontal)
        {
            situation = AutoOuter;
        }

        if (corner && vertical && horizontal)
        {
            situation = AutoFill;
        }

        if (cliff && !vertical && !horizontal)
        {
            situation = AutoInner;
        }

        return situation;
    }

    private static char SituationLetter(int situation, string letters) => situation switch
    {
        AutoInner => letters[0],
        AutoVertical => letters[1],
        AutoHorizontal => letters[2],
        AutoOuter => letters[3],
        _ => letters[4],
    };

    /// <summary>VB6 <c>placeAutotile</c>.</summary>
    private void PlaceAutotile(int layer, int x, int y, int quarter, char letter)
    {
        var (sx, sy) = Letter(letter);
        var cache = _tiles[x, y].Layers[layer];
        cache.QuarterX[quarter] = sx;
        cache.QuarterY[quarter] = sy;
    }

    private bool Match(int layer, int x, int y, int dx, int dy) => CheckTileMatch(layer, x, y, x + dx, y + dy);

    /// <summary>
    /// VB6 <c>checkTileMatch</c>: off the map and fake autotiles always match; otherwise the neighbour must be an
    /// autotile using the same tileset cell.
    /// </summary>
    private bool CheckTileMatch(int layer, int x1, int y1, int x2, int y2)
    {
        if (x2 < 0 || x2 > _map.MaxX || y2 < 0 || y2 > _map.MaxY)
        {
            return true;
        }

        var other = _map.Tiles[x2, y2];
        if (other.Autotile[layer] == AutotileFake)
        {
            return true;
        }

        if (other.Autotile[layer] == AutotileNone)
        {
            return false;
        }

        var mine = _map.Tiles[x1, y1].Layers[layer];
        var theirs = other.Layers[layer];
        return mine.Tileset == theirs.Tileset && mine.X == theirs.X && mine.Y == theirs.Y;
    }
}

/// <summary>A tile's cached autotile layout, one entry per map layer (1-based).</summary>
public sealed class AutotileTile
{
    public readonly AutotileLayer[] Layers = OneBased<AutotileLayer>(MapLayerCount);
}

/// <summary>VB6 <c>TileRec</c> in <c>Autotile()</c>: the quarter positions and their final source positions, 1-based by quarter.</summary>
public sealed class AutotileLayer
{
    public int RenderState;
    public readonly int[] QuarterX = new int[5];
    public readonly int[] QuarterY = new int[5];
    public readonly int[] SrcX = new int[5];
    public readonly int[] SrcY = new int[5];
}
