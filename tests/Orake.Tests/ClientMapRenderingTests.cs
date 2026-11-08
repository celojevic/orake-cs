using Orake.Client;
using Orake.Client.Core.State;
using Orake.Client.Rendering;
using Orake.Common.Game;
using Orake.Common.Persistence;

namespace Orake.Tests;

/// <summary>The renderer-independent parts of the MonoGame client's map renderer, screen effects and disk cache.</summary>
public sealed class ClientMapRenderingTests
{
    private const int Ground = (int)MapLayer.Ground;

    private static MapDefinition NewMap(int maxX, int maxY)
    {
        var map = new MapDefinition { MaxX = (byte)maxX, MaxY = (byte)maxY, Tiles = new MapTile[maxX + 1, maxY + 1] };
        for (var x = 0; x <= maxX; x++)
        {
            for (var y = 0; y <= maxY; y++)
            {
                map.Tiles[x, y] = new MapTile();
                map.Tiles[x, y].Layers[Ground].Tileset = 1;
            }
        }

        return map;
    }

    private static void SetAutotile(MapDefinition map, int x, int y, byte type, int cellX = 0, int cellY = 3)
    {
        var tile = map.Tiles[x, y];
        tile.Autotile[Ground] = type;
        tile.Layers[Ground].X = cellX;
        tile.Layers[Ground].Y = cellY;
    }

    /// <summary>The quarter source positions (relative to the autotile cell) of a tile's ground layer, as letters.</summary>
    private static string Letters(Autotiles autotiles, int x, int y)
    {
        var layer = autotiles[x, y].Layers[Ground];
        var letters = new char[4];
        for (var q = 1; q <= 4; q++)
        {
            letters[q - 1] = '?';
            for (var c = 'a'; c <= 't'; c++)
            {
                if (Autotiles.Letter(c) == (layer.QuarterX[q], layer.QuarterY[q]))
                {
                    letters[q - 1] = c;
                    break;
                }
            }
        }

        return new string(letters);
    }

    [Fact]
    public void AutotileLettersMatchTheVb6Tables()
    {
        Assert.Equal((32, 0), Autotiles.Letter('a'));
        Assert.Equal((48, 16), Autotiles.Letter('d'));
        Assert.Equal((0, 32), Autotiles.Letter('e'));
        Assert.Equal((16, 48), Autotiles.Letter('h'));
        Assert.Equal((48, 32), Autotiles.Letter('j'));
        Assert.Equal((0, 64), Autotiles.Letter('m'));
        Assert.Equal((32, 64), Autotiles.Letter('q'));
        Assert.Equal((48, 80), Autotiles.Letter('t'));
    }

    [Fact]
    public void NormalAutotileBlockPicksEdgesCornersAndFill()
    {
        // A 3x3 block of the same autotile in the middle of a 7x7 map of plain ground.
        var map = NewMap(6, 6);
        for (var x = 2; x <= 4; x++)
        {
            for (var y = 2; y <= 4; y++)
            {
                SetAutotile(map, x, y, Autotiles.AutotileNormal);
            }
        }

        var autotiles = Autotiles.Build(map, tilesetCount: 1);

        Assert.Equal("efgh", Letters(autotiles, 2, 2)); // top-left corner: inner, horizontal, vertical, fill
        Assert.Equal("ifkh", Letters(autotiles, 3, 2)); // top edge: horizontal on top, fill below
        Assert.Equal("qnkh", Letters(autotiles, 3, 3)); // centre: all fill
        Assert.Equal("qnsp", Letters(autotiles, 3, 4)); // bottom edge: fill on top, horizontal below
        Assert.Equal("qrst", Letters(autotiles, 4, 4)); // bottom-right corner: fill, vertical, horizontal, inner
    }

    [Fact]
    public void LoneAutotileIsAllInnerAndOffMapCountsAsAMatch()
    {
        var map = NewMap(4, 4);
        SetAutotile(map, 2, 2, Autotiles.AutotileNormal);
        SetAutotile(map, 0, 0, Autotiles.AutotileNormal);
        var autotiles = Autotiles.Build(map, tilesetCount: 1);

        Assert.Equal("ejot", Letters(autotiles, 2, 2));

        // Top-left corner of the map: north, west and north-west are off the map, so they match.
        Assert.Equal("qrst", Letters(autotiles, 0, 0));
    }

    [Fact]
    public void OuterCornerWhenBothSidesMatchButNotTheDiagonal()
    {
        // An L: (1,1) has neighbours north (1,0) and west (0,1) but not north-west (0,0).
        var map = NewMap(3, 3);
        SetAutotile(map, 1, 1, Autotiles.AutotileNormal);
        SetAutotile(map, 1, 0, Autotiles.AutotileNormal);
        SetAutotile(map, 0, 1, Autotiles.AutotileNormal);
        var autotiles = Autotiles.Build(map, tilesetCount: 1);

        Assert.Equal('a', Letters(autotiles, 1, 1)[0]);
    }

    [Fact]
    public void FakeNeighboursMatchAndOtherCellsDoNot()
    {
        var map = NewMap(3, 3);
        SetAutotile(map, 1, 1, Autotiles.AutotileNormal);
        SetAutotile(map, 1, 0, Autotiles.AutotileFake, cellX: 7, cellY: 7);
        SetAutotile(map, 0, 1, Autotiles.AutotileNormal, cellX: 2);
        var autotiles = Autotiles.Build(map, tilesetCount: 1);

        // North matches (fake), west doesn't (another cell): vertical on the NW quarter.
        Assert.Equal('m', Letters(autotiles, 1, 1)[0]);

        // A fake autotile draws as a normal tile.
        Assert.Equal(Autotiles.RenderStateNormal, autotiles[1, 0].Layers[Ground].RenderState);
    }

    [Fact]
    public void RenderStateAndSourcePositions()
    {
        var map = NewMap(2, 2);
        SetAutotile(map, 1, 1, Autotiles.AutotileNormal, cellX: 2, cellY: 3);
        map.Tiles[0, 0].Layers[Ground].Tileset = 0;
        map.Tiles[2, 2].Layers[Ground].Tileset = 5;
        var autotiles = Autotiles.Build(map, tilesetCount: 4);

        Assert.Equal(Autotiles.RenderStateNone, autotiles[0, 0].Layers[Ground].RenderState);
        Assert.Equal(Autotiles.RenderStateNone, autotiles[2, 2].Layers[Ground].RenderState);
        Assert.Equal(Autotiles.RenderStateNormal, autotiles[1, 0].Layers[Ground].RenderState);
        Assert.Equal(Autotiles.RenderStateNone, autotiles[1, 0].Layers[(int)MapLayer.Mask].RenderState);

        var layer = autotiles[1, 1].Layers[Ground];
        Assert.Equal(Autotiles.RenderStateAutotile, layer.RenderState);

        // Alone: 'e' (0, 32) for the NW quarter, 't' (48, 80) for the SE quarter, on top of the cell at (64, 96).
        Assert.Equal((64, 128), (layer.SrcX[1], layer.SrcY[1]));
        Assert.Equal((112, 176), (layer.SrcX[4], layer.SrcY[4]));
    }

    [Fact]
    public void WaterfallsAndCliffs()
    {
        var map = NewMap(3, 2);
        SetAutotile(map, 1, 1, Autotiles.AutotileWaterfall);
        SetAutotile(map, 2, 1, Autotiles.AutotileWaterfall);
        var autotiles = Autotiles.Build(map, tilesetCount: 1);
        Assert.Equal("efgh", Letters(autotiles, 1, 1)); // edge on the west, extended to the east
        Assert.Equal("ijkl", Letters(autotiles, 2, 1)); // extended to the west, edge on the east

        var cliff = NewMap(3, 3);
        SetAutotile(cliff, 1, 1, Autotiles.AutotileCliff);
        SetAutotile(cliff, 1, 0, Autotiles.AutotileCliff);
        SetAutotile(cliff, 0, 1, Autotiles.AutotileCliff);
        var cliffs = Autotiles.Build(cliff, tilesetCount: 1);

        // Both sides match but not the corner: cliffs have no outer corner, so the NW quarter stays at (0, 0).
        Assert.Equal((0, 0), (cliffs[1, 1].Layers[Ground].QuarterX[1], cliffs[1, 1].Layers[Ground].QuarterY[1]));
        Assert.Equal("?rst", Letters(cliffs, 1, 1));
    }

    [Fact]
    public void AutotileAnimationOffsets()
    {
        Assert.Equal((0, -32), MapRenderer.AutotileFrameOffset(Autotiles.AutotileWaterfall, 0, 0));
        Assert.Equal((0, 32), MapRenderer.AutotileFrameOffset(Autotiles.AutotileWaterfall, 2, 0));
        Assert.Equal((128, 0), MapRenderer.AutotileFrameOffset(Autotiles.AutotileAnim, 0, 2));
        Assert.Equal((0, -32), MapRenderer.AutotileFrameOffset(Autotiles.AutotileCliff, 1, 1));
        Assert.Equal((0, 0), MapRenderer.AutotileFrameOffset(Autotiles.AutotileNormal, 1, 1));
    }

    [Theory]
    [InlineData(12, 0, false)]
    [InlineData(18, 0, true)]
    [InlineData(5, 0, true)]
    [InlineData(6, 0, false)]
    [InlineData(12, 1, true)]
    [InlineData(23, 2, false)]
    public void DayAndNight(int hours, int dayNight, bool night) => Assert.Equal(night, MapEffectsLogic.IsNight(hours, dayNight));

    [Fact]
    public void ParallaxFogAndFadeSteps()
    {
        var x = 0;
        for (var i = 0; i < 800; i++)
        {
            x = MapEffectsLogic.StepParallaxX(x, 800);
        }

        Assert.Equal(-800, x);
        Assert.Equal(0, MapEffectsLogic.StepParallaxX(x, 800));

        Assert.Equal(-256, MapEffectsLogic.StepFogOffset(-255));
        Assert.Equal(0, MapEffectsLogic.StepFogOffset(-256));
        Assert.Equal(55, MapEffectsLogic.FogInterval(200));

        Assert.Equal(5, MapEffectsLogic.StepFade(1, 0));
        Assert.Equal(255, MapEffectsLogic.StepFade(1, 255));
        Assert.Equal(250, MapEffectsLogic.StepFade(0, 255));
        Assert.Equal(0, MapEffectsLogic.StepFade(0, 0));
        Assert.Equal(100, MapEffectsLogic.StepFade(2, 100));
    }

    [Fact]
    public void WeatherSpawnsMovesAndExpires()
    {
        // Every roll returns its lower bound: always spawn, from the left edge, at velocity 8.
        var weather = new WeatherSystem((low, _) => low);
        weather.Step(MapEffectsLogic.WeatherSnow, 50, viewLeft: 0, viewTop: 0, viewRight: 24, viewBottom: 18, 800, 600);

        var p = weather.Particles[1];
        Assert.True(p.InUse);
        Assert.Equal(MapEffectsLogic.WeatherSnow, p.Type);
        Assert.Equal(8, p.Velocity);
        Assert.Equal((-32 + 8, -32 + 8), (p.X, p.Y));

        weather.Step(MapEffectsLogic.WeatherNone, 0, 0, 0, 24, 18, 800, 600);
        Assert.Equal((-32 + 16, -32 + 16), (weather.Particles[1].X, weather.Particles[1].Y));
        Assert.False(weather.Particles[2].InUse);

        for (var i = 0; i < 200; i++)
        {
            weather.Step(MapEffectsLogic.WeatherNone, 0, 0, 0, 24, 18, 800, 600);
        }

        Assert.False(weather.Particles[1].InUse);
        Assert.Equal(0, WeatherSystem.SpriteColumn(MapEffectsLogic.WeatherStorm));
        Assert.Equal(1, WeatherSystem.SpriteColumn(MapEffectsLogic.WeatherSnow));
    }

    [Fact]
    public void ThunderRollsLikeVb6()
    {
        var calls = new List<(int Low, int High)>();
        var thunder = ScreenEffects.RollThunder(100, (low, high) =>
        {
            calls.Add((low, high));
            return low;
        });

        Assert.Equal(1, thunder);
        Assert.Equal([(1, 800), (1, 1)], calls);
    }

    [Fact]
    public void MapSoundVolumeFadesOverTwoHundredFiftySixPixels()
    {
        Assert.Equal(1f, MapSounds.SoundVolume(16, 16, 0, 0), 3);
        Assert.Equal(0.5f, MapSounds.SoundVolume(16 + 128, 16, 0, 0), 3);
        Assert.Equal(0f, MapSounds.SoundVolume(16 + 256, 16, 0, 0));
    }

    [Fact]
    public void FileCacheRoundTripsMapsInTheVb6Layout()
    {
        using var folder = new TempFolder();
        var cache = new FileClientCache(folder.Path);
        var map = NewMap(10, 8);
        map.Name = "Cached".PadRight(GameConstants.NameLength);
        map.Revision = 7;
        map.Weather = 2;
        map.Tiles[3, 4].Data4 = "rain.wav";
        SetAutotile(map, 5, 5, Autotiles.AutotileWaterfall);

        Assert.False(cache.TryLoadMap(1, out _));
        cache.SaveMap(1, map);

        var path = Path.Combine(folder.Path, "maps", "map1.map");
        Assert.Equal(Vb6Binary.Write(map), File.ReadAllBytes(path));
        Assert.True(cache.TryLoadMap(1, out var loaded));
        Assert.Equal(Vb6Binary.Write(map), Vb6Binary.Write(loaded));
        Assert.Equal(7, loaded.Revision);
        Assert.Equal("rain.wav", loaded.Tiles[3, 4].Data4);
    }

    [Fact]
    public void FileCacheKeepsDataRevisionsInTheVb6Ini()
    {
        using var folder = new TempFolder();
        var cache = new FileClientCache(folder.Path);
        Assert.All(cache.LoadDataRevisions().Skip(1), r => Assert.Equal(-1, r));

        var revisions = ClientState.NewDataRevisions();
        revisions[(int)DataRevision.Item] = 12;
        revisions[(int)DataRevision.Pet] = 3;
        cache.SaveDataRevisions(revisions);

        var ini = IniFile.Load(Path.Combine(folder.Path, "data_revision.ini"));
        Assert.Equal("12", ini.Get("Revision", "Item"));
        Assert.Equal("-1", ini.Get("Revision", "Npc"));
        Assert.Equal(revisions, new FileClientCache(folder.Path).LoadDataRevisions());

        // VB6 SaveDataRevision wrote Str(n), with a leading space.
        File.WriteAllText(Path.Combine(folder.Path, "data_revision.ini"), "[Revision]\r\nItem= 5\r\nNpc= 9\r\n");
        var vb6 = cache.LoadDataRevisions();
        Assert.Equal(5, vb6[(int)DataRevision.Item]);
        Assert.Equal(9, vb6[(int)DataRevision.Npc]);
    }

    [Fact]
    public void FileCacheStoresContentRecordsInTheVb6FileLayout()
    {
        using var folder = new TempFolder();
        var cache = new FileClientCache(folder.Path);
        var item = new ItemDefinition { Name = "Bronze Sword".PadRight(GameConstants.NameLength), Pic = 4, Type = (byte)ItemType.Weapon };
        var memory = Vb6MemoryWriter.Write(item);

        Assert.False(cache.TryLoadContent(DataRevision.Item, 3, out _));
        cache.SaveContent(DataRevision.Item, 3, memory);

        var path = Path.Combine(folder.Path, "cache", "items", "item3.dat");
        Assert.Equal(Vb6Binary.Write(item), File.ReadAllBytes(path));
        Assert.True(cache.TryLoadContent(DataRevision.Item, 3, out var loaded));
        Assert.Equal(memory, loaded);

        var npc = new NpcDefinition { Name = "Rat".PadRight(GameConstants.NameLength), Sprite = 6, Hp = 5 };
        cache.SaveContent(DataRevision.Npc, 1, Vb6MemoryWriter.Write(npc));
        Assert.True(File.Exists(Path.Combine(folder.Path, "cache", "npcs", "npc1.dat")));
        Assert.True(cache.TryLoadContent(DataRevision.Npc, 1, out var npcData));
        Assert.Equal(6, Vb6MemoryReader.Read<NpcDefinition>(npcData).Sprite);

        // A record of the wrong size is not cached.
        cache.SaveContent(DataRevision.Spell, 1, [1, 2, 3]);
        Assert.False(File.Exists(Path.Combine(folder.Path, "cache", "spells", "spell1.dat")));
    }

    private sealed class TempFolder : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "orake-tests", Guid.NewGuid().ToString("N"));

        public void Dispose()
        {
            try
            {
                Directory.Delete(Path, recursive: true);
            }
            catch (DirectoryNotFoundException)
            {
            }
        }
    }
}
