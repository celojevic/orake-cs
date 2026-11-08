using Orake.Client.Graphics;
using Orake.Common.Game;

namespace Orake.Client.Rendering;

/// <summary>
/// The map's tile layers (VB6 <c>DrawMapTile</c>, <c>DrawMapFringeTile</c>, <c>DrawRoof</c>) and the whole-screen map
/// effects drawn around the entities: panorama, weather, fog, tint, night, minimap.
/// </summary>
public sealed partial class MapRenderer(ClientContext context)
{
    private Renderer R => context.Renderer;

    /// <summary>Called when a map finished loading (VB6 <c>initAutotiles</c>, <c>CacheNewMapSounds</c>).</summary>
    public void OnMapLoaded()
    {
    }

    /// <summary>Per-frame timers (weather particles, fog scrolling, panorama parallax).</summary>
    public void Update(double elapsedMs)
    {
    }

    /// <summary>VB6: the panorama behind the map.</summary>
    public void DrawPanorama()
    {
    }

    /// <summary>VB6 <c>DrawMapTile</c>: ground, mask and mask 2.</summary>
    public void DrawGround(int x, int y)
    {
        var tile = context.State.Map.Tiles[x, y];
        for (var layer = (int)MapLayer.Ground; layer <= (int)MapLayer.Mask2; layer++)
        {
            DrawLayer(tile, layer, x, y);
        }
    }

    /// <summary>VB6 <c>DrawMapFringeTile</c> and <c>DrawRoof</c>.</summary>
    public void DrawFringe(int x, int y)
    {
        var tile = context.State.Map.Tiles[x, y];
        for (var layer = (int)MapLayer.Fringe; layer <= (int)MapLayer.Fringe2; layer++)
        {
            DrawLayer(tile, layer, x, y);
        }
    }

    public void DrawWeather()
    {
    }

    public void DrawFog()
    {
    }

    public void DrawTint()
    {
    }

    /// <summary>VB6 <c>DrawNight</c>.</summary>
    public void DrawNight()
    {
    }

    /// <summary>VB6 <c>DrawMinimap</c>.</summary>
    public void DrawMinimap()
    {
    }

    private void DrawLayer(MapTile tile, int layer, int x, int y)
    {
        var cell = tile.Layers[layer];
        if (cell.Tileset > 0)
        {
            var camera = context.Camera;
            R.RenderTexture(TextureSet.Tileset, cell.Tileset, camera.ToScreenX(x * 32), camera.ToScreenY(y * 32), cell.X * 32, cell.Y * 32, 32, 32, 32, 32);
        }
    }
}
