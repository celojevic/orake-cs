using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Orake.Client.Graphics;

/// <summary>
/// The VB6 drawing primitives on a <see cref="SpriteBatch"/>: <c>RenderTexture</c> (stretch a source rectangle to a
/// destination rectangle, optionally tinted and rotated), <c>RenderText</c> and filled rectangles. Port drawing code
/// call for call; coordinates are screen pixels.
/// </summary>
public sealed class Renderer
{
    private readonly SpriteBatch _batch;

    public Renderer(GraphicsDevice device, TextureCatalog textures, GameFonts fonts)
    {
        Device = device;
        Textures = textures;
        Fonts = fonts;
        _batch = new SpriteBatch(device);
    }

    public GraphicsDevice Device { get; }

    /// <summary>Where the draw calls go (off unless enabled; <c>--profile-draws</c> or the /drawcalls command).</summary>
    public DrawProfiler Profiler { get; } = new();

    public TextureCatalog Textures { get; }

    public GameFonts Fonts { get; }

    /// <summary>The batch, for code that needs it directly (fonts, effects).</summary>
    public SpriteBatch Batch => _batch;

    /// <summary>The logical screen size (VB6 <c>ScreenWidth</c>/<c>ScreenHeight</c>).</summary>
    public int ScreenWidth { get; set; } = 800;

    public int ScreenHeight { get; set; } = 600;

    /// <summary>
    /// Starts a frame. Point sampling and alpha blending, like the VB6 D3D8 device. With <paramref name="sortByTexture"/>
    /// the sprites are drawn grouped by texture instead of in order, one draw call per texture: only for sprites that
    /// don't overlap, such as the tiles of one map layer.
    /// </summary>
    public void Begin(BlendState? blend = null, bool sortByTexture = false)
    {
        Profiler.OnBegin(sortByTexture);
        _batch.Begin(sortByTexture ? SpriteSortMode.Texture : SpriteSortMode.Deferred, blend ?? BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None, RasterizerState.CullNone);
    }

    public void End()
    {
        Profiler.OnEnd();
        _batch.End();
    }

    /// <summary>
    /// VB6 <c>RenderTexture</c>. <paramref name="color"/> defaults to white (VB6 -1); <paramref name="degrees"/>
    /// rotates around the destination's centre.
    /// </summary>
    /// <remarks>
    /// VB6 loaded every image into a power-of-two texture padded with transparency (<c>GetNearestPOT</c>), so a
    /// source rectangle running past the image still drew the image, with the rest transparent: the item and
    /// spell tooltips ask for 190 pixels of the 189-wide GUI 8, for example. Here the rectangle is clipped to the
    /// image and the destination shrunk to match; a rectangle starting outside the image draws nothing.
    /// </remarks>
    public void RenderTexture(GameTexture? texture, float dx, float dy, float sx, float sy, float dWidth, float dHeight,
        float sWidth, float sHeight, Color? color = null, float degrees = 0)
    {
        if (texture is null || sx < 0 || sy < 0 || sx >= texture.Width || sy >= texture.Height
            || sWidth <= 0 || sHeight <= 0 || dWidth == 0 || dHeight == 0)
        {
            return;
        }

        if (sx + sWidth > texture.Width)
        {
            var visible = texture.Width - sx;
            dWidth *= visible / sWidth;
            sWidth = visible;
        }

        if (sy + sHeight > texture.Height)
        {
            var visible = texture.Height - sy;
            dHeight *= visible / sHeight;
            sHeight = visible;
        }

        Profiler.OnDraw(texture.Texture);
        var source = texture.Source((int)sx, (int)sy, (int)sWidth, (int)sHeight);
        var scale = new Vector2(dWidth / sWidth, dHeight / sHeight);
        var tint = color ?? Color.White;
        if (degrees == 0 || degrees == 360)
        {
            _batch.Draw(texture.Texture, new Vector2(dx, dy), source, tint, 0, Vector2.Zero, scale, SpriteEffects.None, 0);
            return;
        }

        var origin = new Vector2(sWidth / 2f, sHeight / 2f);
        var center = new Vector2(dx + (dWidth / 2f), dy + (dHeight / 2f));
        _batch.Draw(texture.Texture, center, source, tint, MathHelper.ToRadians(degrees), origin, scale, SpriteEffects.None, 0);
    }

    public void RenderTexture(TextureSet set, int number, float dx, float dy, float sx, float sy, float dWidth, float dHeight,
        float sWidth, float sHeight, Color? color = null, float degrees = 0) =>
        RenderTexture(Textures.Get(set, number, ref sy), dx, dy, sx, sy, dWidth, dHeight, sWidth, sHeight, color, degrees);

    public void RenderTexture(MiscTexture texture, float dx, float dy, float sx, float sy, float dWidth, float dHeight,
        float sWidth, float sHeight, Color? color = null, float degrees = 0) =>
        RenderTexture(Textures.Get(texture), dx, dy, sx, sy, dWidth, dHeight, sWidth, sHeight, color, degrees);

    /// <summary>A whole GUI image at its own size (the common VB6 <c>RenderTexture Tex_GUI(n), x, y, 0, 0, w, h, w, h</c>).</summary>
    public void Gui(int number, float x, float y, Color? color = null)
    {
        var texture = Textures.Get(TextureSet.Gui, number);
        if (texture is not null)
        {
            RenderTexture(texture, x, y, 0, 0, texture.Width, texture.Height, texture.Width, texture.Height, color);
        }
    }

    public void Fill(Rectangle area, Color color)
    {
        var white = Textures.White;
        Profiler.OnDraw(white.Texture);
        _batch.Draw(white.Texture, area, white.Source(0, 0, 1, 1), color);
    }

    public void Outline(Rectangle area, Color color, int thickness = 1)
    {
        Fill(new Rectangle(area.X, area.Y, area.Width, thickness), color);
        Fill(new Rectangle(area.X, area.Bottom - thickness, area.Width, thickness), color);
        Fill(new Rectangle(area.X, area.Y, thickness, area.Height), color);
        Fill(new Rectangle(area.Right - thickness, area.Y, thickness, area.Height), color);
    }

    /// <summary>VB6 <c>RenderText</c>: <paramref name="colour"/> is a VB6 colour number (<see cref="VbColors"/>); alpha 0 is opaque, as in VB6.</summary>
    public void RenderText(IGameFont font, string text, float x, float y, int colour, int alpha = 0)
    {
        RenderText(font, text, x, y, VbColors.Get(colour, 255 - alpha));
    }

    public void RenderText(string text, float x, float y, int colour, int alpha = 0) => RenderText(Fonts.Default, text, x, y, colour, alpha);

    public void RenderText(IGameFont font, string text, float x, float y, Color color)
    {
        if (text.Length > 0)
        {
            if (font.Texture is { } texture)
            {
                Profiler.OnDraw(texture, text.Length);
            }

            font.Draw(_batch, text, new Vector2(x, y), color);
        }
    }

    /// <summary>VB6 <c>EngineGetTextWidth</c> with the default font.</summary>
    public int TextWidth(string text) => Fonts.Default.Width(text);

    /// <summary>VB6 <c>RenderTextureRectangle</c>: a 9-slice box from GUI image 2 (12 px corners).</summary>
    public void RenderTextureRectangle(int x, int y, int width, int height)
    {
        var t = Textures.Get(TextureSet.Gui, 2);
        RenderTexture(t, x, y, 0, 0, 12, 12, 12, 12);
        RenderTexture(t, x + width - 12, y, 24, 0, 12, 12, 12, 12);
        RenderTexture(t, x, y + height - 12, 0, 24, 12, 12, 12, 12);
        RenderTexture(t, x + width - 12, y + height - 12, 24, 24, 12, 12, 12, 12);
        RenderTexture(t, x, y + 12, 0, 12, 12, height - 24, 12, 12);
        RenderTexture(t, x + width - 12, y + 12, 24, 12, 12, height - 24, 12, 12);
        RenderTexture(t, x + 12, y, 12, 0, width - 24, 12, 12, 12);
        RenderTexture(t, x + 12, y + height - 12, 12, 24, width - 24, 12, 12, 12);
        RenderTexture(t, x + 12, y + 12, 12, 12, width - 24, height - 24, 12, 12);
    }
}
