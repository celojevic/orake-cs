using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Orake.Client.Graphics;

/// <summary>
/// An image as the drawing code sees it: its own size, wherever its pixels live. Most small images share an atlas
/// page with others (<see cref="TextureAtlas"/>), at (<see cref="X"/>, <see cref="Y"/>); large ones have a texture
/// of their own at (0, 0). Source rectangles are given relative to the image, as VB6 gave them, and
/// <see cref="Renderer.RenderTexture(GameTexture?, float, float, float, float, float, float, float, float, Color?, float)"/>
/// moves them to the atlas.
/// </summary>
public sealed class GameTexture(Texture2D texture, int x, int y, int width, int height, string name)
{
    /// <summary>The GPU texture holding the pixels (an atlas page or the image's own).</summary>
    public Texture2D Texture { get; } = texture;

    public int X { get; } = x;

    public int Y { get; } = y;

    public int Width { get; } = width;

    public int Height { get; } = height;

    /// <summary>The image's file, relative to the graphics folder.</summary>
    public string Name { get; } = name;

    /// <summary>A rectangle of the image, in <see cref="Texture"/>'s coordinates.</summary>
    public Rectangle Source(int sx, int sy, int width, int height) => new(X + sx, Y + sy, width, height);
}

/// <summary>
/// Where images go on atlas pages: rows ("shelves") filled left to right, a new shelf below when one is full, a new
/// page when the page is full. Each image gets a one-pixel border (see <see cref="TextureAtlas.Extrude"/>). Pure
/// arithmetic, so it can be tested without a graphics device.
/// </summary>
public sealed class AtlasPacker(int pageSize)
{
    private int _x;
    private int _y;
    private int _shelfHeight;

    public int PageSize { get; } = pageSize;

    /// <summary>Pages started so far.</summary>
    public int Pages { get; private set; }

    /// <summary>
    /// Room for a <paramref name="width"/> x <paramref name="height"/> image plus its border: the page (0-based) and the
    /// top-left of the bordered area. The image itself starts one pixel in.
    /// </summary>
    public (int Page, int X, int Y) Place(int width, int height)
    {
        var w = width + 2;
        var h = height + 2;
        if (w > PageSize || h > PageSize)
        {
            throw new ArgumentException($"A {width}x{height} image doesn't fit on a {PageSize} pixel page.");
        }

        if (Pages == 0)
        {
            Pages = 1;
        }

        if (_x + w > PageSize)
        {
            _x = 0;
            _y += _shelfHeight;
            _shelfHeight = 0;
        }

        if (_y + h > PageSize)
        {
            Pages++;
            _x = 0;
            _y = 0;
            _shelfHeight = 0;
        }

        var place = (Pages - 1, _x, _y);
        _x += w;
        _shelfHeight = Math.Max(_shelfHeight, h);
        return place;
    }
}

/// <summary>
/// Shares a few large textures between many small images, so the sprite batch can draw them together. A batch can only
/// merge consecutive sprites from the same texture into one draw call, and the game's art is thousands of separate
/// files: the HUD alone switched between a dozen GUI images and the font several times per window. Images are added as
/// they're loaded, so what's used together (the GUI and fonts, loaded at start) tends to share a page.
/// </summary>
public sealed class TextureAtlas(GraphicsDevice device) : IDisposable
{
    /// <summary>2048 is within every WebGL device's limits.</summary>
    public const int PageSize = 2048;

    /// <summary>Larger images keep a texture of their own; bigger ones would leave pages mostly empty.</summary>
    public const int MaxImageSize = 512;

    private readonly AtlasPacker _packer = new(PageSize);
    private readonly List<Texture2D> _pages = [];

    /// <summary>Whether an image of this size goes on a page.</summary>
    public static bool Fits(int width, int height) => width <= MaxImageSize && height <= MaxImageSize;

    /// <summary>Puts an image (premultiplied RGBA bytes) on a page.</summary>
    public GameTexture Add(string name, int width, int height, byte[] rgba)
    {
        var (page, x, y) = _packer.Place(width, height);
        while (_pages.Count <= page)
        {
            _pages.Add(new Texture2D(device, PageSize, PageSize) { Name = $"atlas page {_pages.Count + 1}" });
        }

        var bordered = Extrude(rgba, width, height);
        _pages[page].SetData(0, new Rectangle(x, y, width + 2, height + 2), bordered, 0, bordered.Length);
        return new GameTexture(_pages[page], x + 1, y + 1, width, height, name);
    }

    /// <summary>
    /// The image with a one-pixel border repeating its edge pixels. A stretched or scaled draw can sample just past
    /// the edge of its source rectangle; with the border it gets the image's own edge (as from a texture of its own
    /// with clamping) instead of the neighbour's pixels.
    /// </summary>
    public static byte[] Extrude(byte[] rgba, int width, int height)
    {
        var w = width + 2;
        var h = height + 2;
        var result = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
        {
            var sy = Math.Clamp(y - 1, 0, height - 1);
            for (var x = 0; x < w; x++)
            {
                var sx = Math.Clamp(x - 1, 0, width - 1);
                Buffer.BlockCopy(rgba, ((sy * width) + sx) * 4, result, ((y * w) + x) * 4, 4);
            }
        }

        return result;
    }

    public void Dispose()
    {
        foreach (var page in _pages)
        {
            page.Dispose();
        }
    }
}
