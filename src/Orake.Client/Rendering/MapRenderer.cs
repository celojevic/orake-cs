using Microsoft.Xna.Framework;
using Orake.Client.Graphics;
using Orake.Common.Game;
using static Orake.Client.Rendering.MapEffectsLogic;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.Rendering;

/// <summary>
/// The map's tile layers (VB6 <c>DrawMapTile</c>, <c>DrawMapFringeTile</c>, <c>DrawRoof</c>, with autotiles) and the
/// whole-screen map effects drawn around the entities: panorama, weather, fog, tint, night, minimap. Also runs the
/// VB6 game loop timers behind them (fog scrolling, parallax, autotile frames, <c>ProcessWeather</c>) and the looping
/// map sounds (<c>CacheNewMapSounds</c>, <c>UpdateSounds</c>).
/// </summary>
public sealed partial class MapRenderer
{
    /// <summary>
    /// How often VB6 <c>ProcessWeather</c> runs. VB6 ran it on every pass of the game loop, so particle speed depended
    /// on the machine; here it is a fixed step, once per frame at 60 fps.
    /// </summary>
    public const int WeatherStepMs = 16;

    private readonly ClientContext _context;
    private readonly MapSounds _sounds;
    private Autotiles? _autotiles;
    private long _fogTimer;
    private long _parallaxTimer;
    private long _frameTimer;
    private long _weatherTimer;

    public MapRenderer(ClientContext context)
    {
        _context = context;
        _sounds = new MapSounds(context);
    }

    private Renderer R => _context.Renderer;

    /// <summary>VB6 <c>ParallaxX</c>: the panorama's scroll, 0 to -ScreenWidth.</summary>
    public int ParallaxX { get; private set; }

    /// <summary>VB6 <c>ParallaxY</c> (scrolled like VB6 but, as in VB6, never used for drawing).</summary>
    public int ParallaxY { get; private set; }

    /// <summary>VB6 <c>fogOffsetX</c>/<c>fogOffsetY</c>.</summary>
    public int FogOffsetX { get; private set; }

    public int FogOffsetY { get; private set; }

    /// <summary>VB6 <c>waterfallFrame</c> (0-2) and <c>autoTileFrame</c> (0-2), stepped every 500 ms.</summary>
    public int WaterfallFrame { get; private set; }

    public int AutotileFrame { get; private set; }

    /// <summary>VB6 <c>WeatherParticle()</c>.</summary>
    public WeatherSystem Weather { get; } = new();

    /// <summary>VB6 <c>HUDClose</c>: the minimap shows only while it is set (the HUD toggles <see cref="ClientContext.HudClose"/>).</summary>
    public bool HudClosed => _context.HudClose;

    /// <summary>VB6 <c>NightDisabled</c> (an option; night is drawn unless it is set).</summary>
    public bool NightDisabled { get; set; }

    /// <summary>The cached autotile layout of the current map (VB6 <c>Autotile()</c>).</summary>
    public Autotiles? Autotiles => _autotiles;

    /// <summary>Called when a map finished loading (VB6 <c>initAutotiles</c>, <c>CacheNewMapSounds</c>).</summary>
    public void OnMapLoaded()
    {
        var textures = R.Textures;

        // Without the game's art every tileset number gets a placeholder, so nothing counts as missing.
        var tilesets = textures.HasArt ? textures.Count(TextureSet.Tileset) : int.MaxValue;
        _autotiles = Rendering.Autotiles.Build(_context.State.Map, tilesets);
        _sounds.CacheNewMapSounds(_context.State.Map);
    }

    /// <summary>Per-frame timers (VB6 <c>GameLoop</c>: fog scrolling, panorama parallax, autotile frames, weather, sounds).</summary>
    public void Update(double elapsedMs)
    {
        var tick = _context.Tick;
        var effects = _context.State.Effects;

        if (_fogTimer < tick && effects.FogSpeed > 0)
        {
            FogOffsetX = StepFogOffset(FogOffsetX);
            FogOffsetY = StepFogOffset(FogOffsetY);
            _fogTimer = tick + FogInterval(effects.FogSpeed);
        }

        if (_parallaxTimer < tick)
        {
            ParallaxX = StepParallaxX(ParallaxX, R.ScreenWidth);
            ParallaxY = ParallaxY == 0 ? -R.ScreenHeight : ParallaxY + 1;
            _parallaxTimer = tick + 50;
        }

        if (_frameTimer < tick)
        {
            WaterfallFrame = (WaterfallFrame + 1) % 3;
            AutotileFrame = (AutotileFrame + 1) % 3;
            _frameTimer = tick + 500;
        }

        if (_weatherTimer < tick)
        {
            var camera = _context.Camera;
            Weather.Step(effects.Weather, effects.WeatherIntensity, camera.ViewLeft, camera.ViewTop, camera.ViewRight, camera.ViewBottom,
                R.ScreenWidth, R.ScreenHeight);
            _weatherTimer = tick + WeatherStepMs;
        }

        _sounds.Update(tick);
    }

    /// <summary>VB6 <c>Render_Graphics</c> "draw pano": the panorama stretched over the screen twice, side by side, scrolled by <see cref="ParallaxX"/>.</summary>
    public void DrawPanorama()
    {
        var number = _context.State.Map.Panorama;
        if (number == 0 || R.Textures.Get(TextureSet.Panorama, number) is not { } pano)
        {
            return;
        }

        R.RenderTexture(pano, ParallaxX, 0, 0, 0, R.ScreenWidth, R.ScreenHeight, pano.Width, pano.Height);
        R.RenderTexture(pano, ParallaxX + R.ScreenWidth - 1, 0, 0, 0, R.ScreenWidth, R.ScreenHeight, pano.Width, pano.Height);
    }

    /// <summary>
    /// VB6 <c>DrawMapTile</c> (ground, mask and mask 2) for every tile in view. VB6 drew all three layers of one tile
    /// before the next tile; this draws one layer across the view at a time. Tiles of a layer never overlap, so the
    /// picture is the same, but a layer mostly comes from one tileset, so the sprite batch switches textures (and
    /// issues draw calls) a few times instead of once or twice per tile. That matters in the browser, where every
    /// draw call goes through JavaScript.
    /// </summary>
    public void DrawGroundLayers()
    {
        for (var layer = (int)MapLayer.Ground; layer <= (int)MapLayer.Mask2; layer++)
        {
            DrawLayerInView(layer, layer >= (int)MapLayer.Mask);
        }
    }

    /// <summary>VB6 <c>DrawMapFringeTile</c> then <c>DrawRoof</c>, for every tile in view, a layer at a time (see <see cref="DrawGroundLayers"/>).</summary>
    public void DrawFringeLayers()
    {
        for (var layer = (int)MapLayer.Fringe; layer <= (int)MapLayer.Fringe2; layer++)
        {
            DrawLayerInView(layer, hideOnOpenedDoor: false);
        }

        // Roof tiles don't overlap either.
        R.End();
        R.Begin(sortByTexture: true);
        var camera = _context.Camera;
        for (var x = camera.ViewLeft; x <= camera.ViewRight; x++)
        {
            for (var y = camera.ViewTop; y <= camera.ViewBottom; y++)
            {
                if (Camera.IsValidMapPoint(_context.State, x, y))
                {
                    DrawRoof(x, y);
                }
            }
        }

        R.End();
        R.Begin();
    }

    /// <summary>
    /// One layer of every tile in view, in its own sprite batch sorted by texture: a layer's tiles don't overlap, so
    /// the order doesn't matter, and a layer that mixes tilesets takes one draw call per tileset instead of one per
    /// switch between them. Expects the frame's batch (<see cref="Graphics.Renderer.Begin"/>) to be open.
    /// </summary>
    private void DrawLayerInView(int layer, bool hideOnOpenedDoor)
    {
        R.End();
        R.Begin(sortByTexture: true);
        DrawLayerTiles(layer, hideOnOpenedDoor);
        R.End();
        R.Begin();
    }

    private void DrawLayerTiles(int layer, bool hideOnOpenedDoor)
    {
        var camera = _context.Camera;
        var state = _context.State;
        for (var x = camera.ViewLeft; x <= camera.ViewRight; x++)
        {
            for (var y = camera.ViewTop; y <= camera.ViewBottom; y++)
            {
                if (!Camera.IsValidMapPoint(state, x, y))
                {
                    continue;
                }

                var tile = state.Map.Tiles[x, y];

                // An opened door: an event tile that blocks until opened (MapKey) hides its mask. VB6 left the whole
                // routine there, so mask 2 is hidden too.
                if (hideOnOpenedDoor && RenderState(x, y, (int)MapLayer.Mask) == Rendering.Autotiles.RenderStateNormal && IsOpenedEventTile(tile))
                {
                    continue;
                }

                DrawLayer(tile, layer, x, y);
            }
        }
    }

    /// <summary>
    /// VB6 <c>DrawRoof</c>: the roof layer, hidden while we stand under a roof. VB6 tested
    /// <c>Player(MyIndex).Threshold</c>, which <c>DrawPlayer</c> set every frame from the roof layer under us; that
    /// test is done here directly.
    /// </summary>
    public void DrawRoof(int x, int y)
    {
        if (IsUnderRoof())
        {
            return;
        }

        var roof = _context.State.Map.Tiles[x, y].Layers[(int)MapLayer.Roof];
        if (roof.Tileset > 0)
        {
            var camera = _context.Camera;
            R.RenderTexture(TextureSet.Tileset, roof.Tileset, camera.ToScreenX(x * 32), camera.ToScreenY(y * 32), roof.X * 32, roof.Y * 32, 32, 32, 32, 32);
        }
    }

    /// <summary>VB6 <c>DrawWeather</c>: each particle is a 32x32 cell of <c>weather.png</c>, one column per weather type.</summary>
    public void DrawWeather()
    {
        var camera = _context.Camera;
        var particles = Weather.Particles;
        for (var i = 1; i <= WeatherSystem.MaxParticles; i++)
        {
            ref var p = ref particles[i];
            if (p.InUse)
            {
                R.RenderTexture(MiscTexture.Weather, camera.ToScreenX(p.X), camera.ToScreenY(p.Y), WeatherSystem.SpriteColumn(p.Type) * 32, 0, 32, 32, 32, 32);
            }
        }
    }

    /// <summary>VB6 <c>DrawFog</c>: the fog image tiled over the screen (not the map), faded by the fog opacity.</summary>
    public void DrawFog()
    {
        var effects = _context.State.Effects;
        var fog = effects.Fog;
        if (fog <= 0 || (R.Textures.HasArt && fog > R.Textures.Count(TextureSet.Fog)))
        {
            return;
        }

        var color = Rgba(255, 255, 255, 255 - effects.FogOpacity);
        var map = _context.State.Map;

        // VB6 "For X = 0 To ((Map.MaxX * 32) / 192) + 1": a Double limit, so the last column is its floor.
        var columns = (int)Math.Floor((map.MaxX * 32 / 192.0) + 1);
        var rows = (int)Math.Floor((map.MaxY * 32 / 192.0) + 1);
        for (var x = 0; x <= columns; x++)
        {
            for (var y = 0; y <= rows; y++)
            {
                R.RenderTexture(TextureSet.Fog, fog, (x * 256) + FogOffsetX, (y * 256) + FogOffsetY, 0, 0, 256, 256, 256, 256, color);
            }
        }
    }

    /// <summary>VB6 <c>DrawTint</c>: the map's (or a special effect's) colour over the whole screen.</summary>
    public void DrawTint()
    {
        var e = _context.State.Effects;
        if (e.TintAlpha <= 0)
        {
            return;
        }

        R.Fill(new Rectangle(0, 0, R.ScreenWidth, R.ScreenHeight), Rgba(e.TintRed, e.TintGreen, e.TintBlue, e.TintAlpha));
    }

    /// <summary>
    /// VB6 <c>DrawNight</c>: at night (see <see cref="MapEffectsLogic.IsNight"/>) the 2000x1500 lightmap, stretched to
    /// twice the screen and centred on us, darkens everything but a circle around us.
    /// </summary>
    public void DrawNight()
    {
        var state = _context.State;
        if (NightDisabled || state.Me is not { } me || !IsNight(state.Session.GameHours, state.Map.DayNight))
        {
            return;
        }

        var width = R.ScreenWidth * 2;
        var height = R.ScreenHeight * 2;
        var camera = _context.Camera;
        R.RenderTexture(MiscTexture.Lightmap, camera.ToScreenX(me.X * 32) + me.XOffset - (width / 2f), camera.ToScreenY(me.Y * 32) + me.YOffset - (height / 2f),
            0, 0, width, height, 2000, 1500, Argb(255, 0, 0, 0));
    }

    /// <summary>
    /// VB6 <c>DrawMinimap</c> (drawn while the HUD is closed and the map allows it): a 4 px cell per tile with the
    /// blocked, warp and resource tiles marked, players as white dots and NPCs coloured by behaviour.
    /// <para>
    /// Changed from VB6: dots use the current positions (VB6 cached them in <c>MiniMapPlayer</c>/<c>MiniMapNPC</c>
    /// when they moved, so a freshly spawned NPC showed at the corner), and an NPC's behaviour comes from its own
    /// definition (VB6 looked up <c>NPC(slot)</c> by map slot instead of <c>NPC(MapNpc(slot).Num)</c>).
    /// </para>
    /// </summary>
    public void DrawMinimap()
    {
        var state = _context.State;
        var map = state.Map;
        if (!HudClosed || map.Minimap != 0 || state.Me is not { } me)
        {
            return;
        }

        const int cameraXSize = 320;
        const int top = 110;
        var left = cameraXSize - (map.MaxX * 4);
        for (var x = 0; x <= map.MaxX; x++)
        {
            for (var y = 0; y <= map.MaxY; y++)
            {
                Dot(left + (x * 4), top + (y * 4), Rgba(255, 255, 255, 150));
            }
        }

        for (var x = 0; x <= map.MaxX; x++)
        {
            for (var y = 0; y <= map.MaxY; y++)
            {
                Color? color = (TileType)map.Tiles[x, y].Type switch
                {
                    TileType.Blocked => Rgba(0, 0, 0, 150),
                    TileType.Warp or TileType.GuildWarp or TileType.GuildCreateWarp => Rgba(255, 255, 155, 255),
                    TileType.Resource or TileType.SkillDoor => Rgba(0, 0, 255, 200),
                    _ => null,
                };
                if (color is { } c)
                {
                    Dot(left + (x * 4), top + (y * 4), c);
                }
            }
        }

        for (var i = 1; i <= state.PlayerHighIndex && i < state.Players.Length; i++)
        {
            var player = state.Players[i];
            if (player.IsPlaying && player.Map == me.Map && player.Pk is 0 or 1)
            {
                Dot(left + (player.X * 4), top + (player.Y * 4), Rgba(255, 255, 255, 255));
            }
        }

        for (var i = 1; i <= MaxMapNpcs; i++)
        {
            var npc = state.MapNpcs[i];
            if (npc.Num <= 0 || npc.Num >= state.Npcs.Length)
            {
                continue;
            }

            Color? color = state.Npcs[npc.Num].Behaviour switch
            {
                0 or 2 or 3 => Rgba(255, 0, 0, 255), // attack on sight, friendly, shopkeeper
                1 => Rgba(255, 0, 100, 255), // attack when attacked
                4 => Rgba(0, 255, 255, 200), // guard
                _ => null,
            };
            if (color is { } c)
            {
                Dot(left + (npc.X * 4), top + (npc.Y * 4), c);
            }
        }
    }

    /// <summary>VB6 <c>DrawAutoTile</c>'s offsets: waterfalls move down a tile per frame, animated autotiles across 64 px, cliffs sit a tile up.</summary>
    public static (int X, int Y) AutotileFrameOffset(byte autotile, int waterfallFrame, int autotileFrame) => autotile switch
    {
        Rendering.Autotiles.AutotileWaterfall => (0, (waterfallFrame - 1) * 32),
        Rendering.Autotiles.AutotileAnim => (autotileFrame * 64, 0),
        Rendering.Autotiles.AutotileCliff => (0, -32),
        _ => (0, 0),
    };

    /// <summary>VB6 <c>RenderTexture Tex_White, x, y, 0, 0, 4, 4, 4, 4, colour</c>.</summary>
    private void Dot(int x, int y, Color color) => R.Fill(new Rectangle(x, y, 4, 4), color);

    /// <summary>VB6 <c>DrawMapTile</c>'s test: an event tile whose event blocks until opened, and we opened it.</summary>
    private bool IsOpenedEventTile(MapTile tile)
    {
        if (tile.Type != (byte)TileType.Event || tile.Data1 <= 0 || tile.Data1 > MaxEvents)
        {
            return false;
        }

        var state = _context.State;
        return state.Events.Definitions[tile.Data1].WalkThrough == 0 && state.Items.EventOpen[tile.Data1] == 1;
    }

    private bool IsUnderRoof()
    {
        var state = _context.State;
        return state.Me is { } me && Camera.IsValidMapPoint(state, me.X, me.Y)
            && state.Map.Tiles[me.X, me.Y].Layers[(int)MapLayer.Roof].Tileset > 0;
    }

    /// <summary>The cached render state of a layer; before the first MapDone (or if the map changed size since) every layer draws normally.</summary>
    private int RenderState(int x, int y, int layer)
    {
        var map = _context.State.Map;
        if (_autotiles is not { } autotiles || autotiles.MaxX != map.MaxX || autotiles.MaxY != map.MaxY)
        {
            return Rendering.Autotiles.RenderStateNormal;
        }

        return autotiles[x, y].Layers[layer].RenderState;
    }

    /// <summary>One layer of <c>DrawMapTile</c>/<c>DrawMapFringeTile</c>: normal, or as four autotile quarters.</summary>
    private void DrawLayer(MapTile tile, int layer, int x, int y)
    {
        var camera = _context.Camera;
        var state = RenderState(x, y, layer);
        var cell = tile.Layers[layer];
        if (state == Rendering.Autotiles.RenderStateNormal)
        {
            if (cell.Tileset > 0)
            {
                R.RenderTexture(TextureSet.Tileset, cell.Tileset, camera.ToScreenX(x * 32), camera.ToScreenY(y * 32), cell.X * 32, cell.Y * 32, 32, 32, 32, 32);
            }
        }
        else if (state == Rendering.Autotiles.RenderStateAutotile)
        {
            DrawAutoTile(layer, camera.ToScreenX(x * 32), camera.ToScreenY(y * 32), 1, x, y);
            DrawAutoTile(layer, camera.ToScreenX((x * 32) + 16), camera.ToScreenY(y * 32), 2, x, y);
            DrawAutoTile(layer, camera.ToScreenX(x * 32), camera.ToScreenY((y * 32) + 16), 3, x, y);
            DrawAutoTile(layer, camera.ToScreenX((x * 32) + 16), camera.ToScreenY((y * 32) + 16), 4, x, y);
        }
    }

    /// <summary>VB6 <c>DrawAutoTile</c>: one 16x16 quarter, offset by the animation frame for animated autotiles and waterfalls.</summary>
    private void DrawAutoTile(int layer, int destX, int destY, int quarter, int x, int y)
    {
        var tile = _context.State.Map.Tiles[x, y];
        var cache = _autotiles![x, y].Layers[layer];
        var (xOffset, yOffset) = AutotileFrameOffset(tile.Autotile[layer], WaterfallFrame, AutotileFrame);
        R.RenderTexture(TextureSet.Tileset, tile.Layers[layer].Tileset, destX, destY, cache.SrcX[quarter] + xOffset, cache.SrcY[quarter] + yOffset, 16, 16, 16, 16);
    }
}
