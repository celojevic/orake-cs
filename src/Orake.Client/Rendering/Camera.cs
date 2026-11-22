using Orake.Client.Core.State;

namespace Orake.Client.Rendering;

/// <summary>
/// What part of the map is on screen (VB6 <c>UpdateCamera</c>, <c>TileView</c>, <c>Camera</c>, <c>ConvertMapX/Y</c>),
/// following our player, with the screen-size values from VB6 <c>ResizeForm</c>.
/// </summary>
public sealed class Camera
{
    public const int TileSize = 32;

    public void Resize(int screenWidth, int screenHeight)
    {
        // VB6 assigned Singles to Bytes/Integers, which rounds half to even.
        MaxMapX = (int)Math.Round(screenWidth / (double)TileSize, MidpointRounding.ToEven);
        MaxMapY = (int)Math.Round(screenHeight / (double)TileSize, MidpointRounding.ToEven);
        ScreenX = (MaxMapX + 1) * TileSize;
        ScreenY = (MaxMapY + 1) * TileSize;
        StartXValue = (int)Math.Round((MaxMapX + 1) * 0.5, MidpointRounding.ToEven);
        StartYValue = (int)Math.Round((MaxMapY + 1) * 0.5, MidpointRounding.ToEven);
        EndXValue = MaxMapX + 2;
        EndYValue = MaxMapY + 2;
    }

    /// <summary>Tiles across and down the screen, minus one (VB6 <c>MAX_MAPX</c>/<c>MAX_MAPY</c>).</summary>
    public int MaxMapX { get; private set; }

    public int MaxMapY { get; private set; }

    public int ScreenX { get; private set; }

    public int ScreenY { get; private set; }

    public int StartXValue { get; private set; }

    public int StartYValue { get; private set; }

    public int EndXValue { get; private set; }

    public int EndYValue { get; private set; }

    /// <summary>The tiles to draw (VB6 <c>TileView</c>).</summary>
    public int ViewLeft { get; private set; }

    public int ViewTop { get; private set; }

    public int ViewRight { get; private set; }

    public int ViewBottom { get; private set; }

    /// <summary>The pixel offset within the first tile (VB6 <c>Camera.Left</c>/<c>Camera.Top</c>).</summary>
    public int Left { get; private set; }

    public int Top { get; private set; }

    /// <summary>VB6 <c>UpdateCamera</c>.</summary>
    public void Update(ClientState state)
    {
        if (state.Me is not { } me)
        {
            return;
        }

        var map = state.Map;
        var offsetX = me.XOffset + TileSize;
        var offsetY = me.YOffset + TileSize;
        var startX = me.X - StartXValue;
        var startY = me.Y - StartYValue;

        if (startX < 0)
        {
            offsetX = 0;
            if (startX == -1 && me.XOffset > 0)
            {
                offsetX = me.XOffset;
            }

            startX = 0;
        }

        if (startY < 0)
        {
            offsetY = 0;
            if (startY == -1 && me.YOffset > 0)
            {
                offsetY = me.YOffset;
            }

            startY = 0;
        }

        var endX = startX + EndXValue;
        var endY = startY + EndYValue;

        if (endX > map.MaxX)
        {
            offsetX = 32;
            if (endX == map.MaxX + 1 && me.XOffset < 0)
            {
                offsetX = me.XOffset + TileSize;
            }

            endX = map.MaxX;
            startX = endX - MaxMapX - 1;
        }

        if (endY > map.MaxY)
        {
            offsetY = 32;
            if (endY == map.MaxY + 1 && me.YOffset < 0)
            {
                offsetY = me.YOffset + TileSize;
            }

            endY = map.MaxY;
            startY = endY - MaxMapY - 1;
        }

        // A map smaller than the screen: VB6 halved the negative start (integer division rounding to even).
        ViewTop = startY < 0 ? (int)Math.Round(startY / 2.0, MidpointRounding.ToEven) : startY;
        ViewBottom = endY;
        ViewLeft = startX < 0 ? (int)Math.Round(startX / 2.0, MidpointRounding.ToEven) : startX;
        ViewRight = endX;
        Top = offsetY;
        Left = offsetX;
    }

    /// <summary>VB6 <c>ConvertMapX</c>: map pixels to screen pixels.</summary>
    public int ToScreenX(int mapPixelX) => mapPixelX - (ViewLeft * TileSize) - Left;

    public int ToScreenY(int mapPixelY) => mapPixelY - (ViewTop * TileSize) - Top;

    /// <summary>The map tile under a screen point (VB6 <c>CurX</c>/<c>CurY</c> from the mouse).</summary>
    public (int X, int Y) ToTile(int screenX, int screenY) =>
        ((int)Math.Floor((screenX + (ViewLeft * TileSize) + Left) / (double)TileSize),
         (int)Math.Floor((screenY + (ViewTop * TileSize) + Top) / (double)TileSize));

    /// <summary>VB6 <c>IsValidMapPoint</c>.</summary>
    public static bool IsValidMapPoint(ClientState state, int x, int y) => x >= 0 && y >= 0 && x <= state.Map.MaxX && y <= state.Map.MaxY;
}
