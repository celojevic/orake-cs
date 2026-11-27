using System.Buffers.Binary;
using System.Text;
using FontStashSharp;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Orake.Client.Platform;

namespace Orake.Client.Graphics;

/// <summary>
/// VB6 colour numbers used by <c>RenderText</c> and chat (VB6 <c>dx8Colour</c>). 16 was named "dark brown" but is a
/// pale blue-grey; the values are kept.
/// </summary>
public static class VbColors
{
    public const int Black = 0, Blue = 1, Green = 2, Cyan = 3, Red = 4, Magenta = 5, Brown = 6, Grey = 7, DarkGrey = 8,
        BrightBlue = 9, BrightGreen = 10, BrightCyan = 11, BrightRed = 12, Pink = 13, Yellow = 14, White = 15,
        DarkBrown = 16, Orange = 17;

    private static readonly Color[] Table =
    [
        new(0, 0, 0), new(16, 104, 237), new(119, 188, 84), new(16, 224, 237), new(201, 0, 0), new(255, 0, 255),
        new(175, 149, 92), new(192, 192, 192), new(128, 128, 128), new(126, 182, 240), new(126, 240, 137),
        new(157, 242, 242), new(255, 0, 0), new(255, 118, 221), new(255, 255, 0), new(255, 255, 255),
        new(152, 194, 201), new(255, 96, 0),
    ];

    /// <summary>The colour for a VB6 colour number; unknown numbers are black, as in VB6.</summary>
    public static Color Get(int colour, int alpha = 255)
    {
        var c = colour >= 0 && colour < Table.Length ? Table[colour] : Color.Black;
        return new Color(c.R, c.G, c.B) * (alpha / 255f);
    }
}

/// <summary>A font that draws strings; the VB6 bitmap fonts, or a system font when the game's fonts are missing.</summary>
public interface IGameFont
{
    /// <summary>Line height (VB6 <c>CharHeight</c>).</summary>
    int LineHeight { get; }

    /// <summary>VB6 <c>EngineGetTextWidth</c>.</summary>
    int Width(string text);

    /// <summary>The texture its characters come from, if it is a single one (for <see cref="DrawProfiler"/>).</summary>
    Texture2D? Texture { get; }

    void Draw(SpriteBatch batch, string text, Vector2 position, Color color);
}

/// <summary>
/// A VB6 bitmap font (<c>graphics\fonts\*.png</c> plus a <c>.dat</c> header, VB6 <c>LoadFontHeader</c>/<c>RenderText</c>):
/// a grid of equal cells, one per character from <c>BaseCharOffset</c>, each advanced by its own width.
/// </summary>
public sealed class BitmapFont : IGameFont
{
    private static readonly Encoding Windows1252;

    private readonly GameTexture _texture;
    private readonly int _cellWidth;
    private readonly int _cellHeight;
    private readonly int _baseChar;
    private readonly int _rowPitch;
    private readonly byte[] _widths;

    static BitmapFont()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        Windows1252 = Encoding.GetEncoding(1252);
    }

    private BitmapFont(GameTexture texture, int cellWidth, int cellHeight, int baseChar, int bitmapWidth, byte[] widths)
    {
        _texture = texture;
        _cellWidth = cellWidth;
        _cellHeight = cellHeight;
        _baseChar = baseChar;
        _rowPitch = Math.Max(1, bitmapWidth / cellWidth);
        _widths = widths;
        LineHeight = cellHeight - 4;
    }

    public Texture2D? Texture => _texture.Texture;

    public int LineHeight { get; }

    /// <summary>
    /// Reads the VB6 <c>VFH</c> header (written with <c>Put</c>, so unpadded): BitmapWidth, BitmapHeight, CellWidth,
    /// CellHeight as Longs, BaseCharOffset as a Byte, then 256 character widths. The rest (cached vertices) is unused.
    /// </summary>
    public static BitmapFont? Load(TextureCatalog textures, string name)
    {
        var header = Path.Combine(textures.GraphicsDirectory, "fonts", name + ".dat");
        var texture = textures.GetFile(Path.Combine("fonts", name + ".png"), encrypted: false);
        if (texture is null || !ClientPlatform.Files.Exists(header))
        {
            return null;
        }

        var data = ClientPlatform.Files.ReadAllBytes(header);
        if (data.Length < 17 + 256)
        {
            return null;
        }

        var bitmapWidth = BinaryPrimitives.ReadInt32LittleEndian(data);
        var cellWidth = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(8));
        var cellHeight = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(12));
        if (cellWidth <= 0 || cellHeight <= 0)
        {
            return null;
        }

        return new BitmapFont(texture, cellWidth, cellHeight, data[16], bitmapWidth, data.AsSpan(17, 256).ToArray());
    }

    public int Width(string text)
    {
        var width = 0;
        foreach (var b in Windows1252.GetBytes(text))
        {
            width += _widths[b];
        }

        return width;
    }

    public void Draw(SpriteBatch batch, string text, Vector2 position, Color color)
    {
        var lines = text.Split("\r\n");
        for (var line = 0; line < lines.Length; line++)
        {
            var x = position.X;
            var y = position.Y + (line * LineHeight);
            foreach (var b in Windows1252.GetBytes(lines[line]))
            {
                var cell = b - _baseChar;
                if (cell >= 0)
                {
                    var source = new Rectangle((cell % _rowPitch) * _cellWidth, (cell / _rowPitch) * _cellHeight, _cellWidth, _cellHeight);
                    batch.Draw(_texture.Texture, new Vector2(x, y), _texture.Source(source.X, source.Y, source.Width, source.Height), color);
                }

                x += _widths[b];
            }
        }
    }
}

/// <summary>A system TrueType font standing in for a missing VB6 bitmap font.</summary>
public sealed class FallbackFont(SpriteFontBase font) : IGameFont
{
    /// <summary>FontStashSharp keeps its glyphs on textures of its own.</summary>
    public Texture2D? Texture => null;

    public int LineHeight => font.LineHeight;

    public int Width(string text) => (int)Math.Ceiling(font.MeasureString(text).X);

    public void Draw(SpriteBatch batch, string text, Vector2 position, Color color) =>
        batch.DrawString(font, text.Replace("\r\n", "\n"), position, color);

    /// <summary>Georgia (the VB6 font) or another common system font; null if none is installed.</summary>
    public static FallbackFont? Create(int size)
    {
        string[] candidates =
        [
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "georgia.ttf"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "arial.ttf"),
            "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf",
            "/System/Library/Fonts/Supplemental/Georgia.ttf",
        ];

        var file = candidates.FirstOrDefault(ClientPlatform.Files.Exists);
        if (file is null)
        {
            return null;
        }

        var system = new FontSystem();
        system.AddFont(ClientPlatform.Files.ReadAllBytes(file));
        return new FallbackFont(system.GetFont(size));
    }
}

/// <summary>The three VB6 fonts (VB6 <c>Font_Default</c>, <c>Font_Georgia</c>, <c>Font_Numbers</c>).</summary>
public sealed class GameFonts
{
    public GameFonts(TextureCatalog textures)
    {
        IGameFont? fallback = null;
        IGameFont Fallback(int size) => fallback ??= FallbackFont.Create(size) ?? throw new InvalidOperationException(
            "Neither the game's fonts (Data Files\\graphics\\fonts) nor a system font were found.");

        Default = BitmapFont.Load(textures, "texdefault") ?? Fallback(13);
        Georgia = BitmapFont.Load(textures, "georgia") ?? Default;
        Numbers = BitmapFont.Load(textures, "texnumbers") ?? Default;
    }

    public IGameFont Default { get; }

    public IGameFont Georgia { get; }

    public IGameFont Numbers { get; }
}
