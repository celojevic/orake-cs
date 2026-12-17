using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Orake.Client.Platform;

namespace Orake.Client.Graphics;

/// <summary>The numbered texture folders the VB6 client scanned at startup (VB6 <c>CheckTilesets</c>, <c>CheckCharacters</c>, ...).</summary>
public enum TextureSet
{
    Tileset,
    Character,
    Paperdoll,
    Animation,
    Item,
    Resource,
    SpellIcon,
    Face,
    NpcFace,
    Fog,
    Panorama,
    Gui,
    Button,
    ButtonClicked,
    ButtonHover,
    Projectile,
    Aura,
    Event,
}

/// <summary>Single textures from <c>graphics\misc</c> (VB6 <c>Tex_Note</c>, <c>Tex_Bars</c>, ...).</summary>
public enum MiscTexture
{
    Note,
    QuestComplete,
    Lightmap,
    Shadow,
    Slash,
    Fade,
    Weather,
    White,
    Direction,
    Target,
    Blood,
    Bars,
    Selection,
}

/// <summary>
/// Finds and loads the VB6 client's textures from its <c>Data Files\graphics</c> folder. Textures load on first use
/// (VB6 <c>SetTexture</c>). Most files are lightly obfuscated: the first six bytes are swapped in pairs (VB6
/// <c>DecryptByte</c>). A missing file gets a generated placeholder, so the client runs without the game's art.
/// </summary>
public sealed class TextureCatalog : IDisposable
{
    private static readonly Dictionary<TextureSet, (string Folder, string Suffix, bool Encrypted)> Sets = new()
    {
        [TextureSet.Tileset] = ("tilesets", "", true),
        [TextureSet.Character] = ("characters", "", true),
        [TextureSet.Paperdoll] = ("paperdolls", "", true),
        [TextureSet.Animation] = ("animations", "", true),
        [TextureSet.Item] = ("items", "", true),
        [TextureSet.Resource] = ("resources", "", true),
        [TextureSet.SpellIcon] = ("spellicons", "", true),
        [TextureSet.Face] = ("Faces", "", true),
        [TextureSet.NpcFace] = ("NPCFaces", "", true),
        [TextureSet.Fog] = ("fogs", "", true),
        [TextureSet.Panorama] = ("panoramas", "", true),
        [TextureSet.Gui] = (Path.Combine("gui", "Mountain"), "", false),
        [TextureSet.Button] = (Path.Combine("gui", "Mountain", "buttons"), "", false),
        [TextureSet.ButtonClicked] = (Path.Combine("gui", "Mountain", "buttons"), "_c", false),
        [TextureSet.ButtonHover] = (Path.Combine("gui", "Mountain", "buttons"), "_h", false),
        [TextureSet.Projectile] = ("projectiles", "", true),
        [TextureSet.Aura] = ("auras", "", true),
        [TextureSet.Event] = ("Events", "", true),
    };

    private readonly GraphicsDevice _device;
    private readonly string _graphicsDirectory;
    private readonly Dictionary<TextureSet, int> _counts = new();
    private readonly Dictionary<string, GameTexture[]> _loaded = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(int Width, int Height, int Seed), GameTexture> _placeholders = new();
    private readonly List<Texture2D> _ownTextures = [];
    private readonly TextureAtlas _atlas;
    private readonly Action<string> _log;

    /// <summary>
    /// Sets whose images keep a texture of their own: tilesets are drawn a layer at a time grouped by texture anyway
    /// (and are mostly too big for a page), panoramas fill the screen, animations are large sheets.
    /// </summary>
    private static readonly HashSet<TextureSet> OwnTextureSets = [TextureSet.Tileset, TextureSet.Panorama, TextureSet.Animation];

    /// <summary>
    /// Images taller than this are cut into pages of this height. Some tilesets are 448 x 14400, past what the HiDef
    /// profile and many browsers' WebGL allow (4096). A multiple of 32, so no tile straddles two pages.
    /// </summary>
    public const int PageHeight = 4096;

    public TextureCatalog(GraphicsDevice device, string dataDirectory, Action<string> log)
    {
        _device = device;
        _log = log;
        _atlas = new TextureAtlas(device);
        White = _atlas.Add("white (filled rectangles)", 1, 1, [255, 255, 255, 255]);
        _graphicsDirectory = Path.Combine(dataDirectory, "graphics");
        foreach (var (set, info) in Sets)
        {
            // VB6 counted 1.png, 2.png, ... until the first gap.
            var count = 0;
            while (ClientPlatform.Files.Exists(FilePath(info, count + 1)))
            {
                count++;
            }

            _counts[set] = count;
        }

        HasArt = _counts[TextureSet.Gui] > 0;
        if (!HasArt)
        {
            _log($"No game graphics found under '{_graphicsDirectory}'; drawing placeholders.");
        }
    }

    /// <summary>The game's GUI art was found (otherwise everything is a placeholder).</summary>
    public bool HasArt { get; }

    /// <summary>A 1x1 white image for filled rectangles.</summary>
    public GameTexture White { get; }

    /// <summary>How many textures a set has (VB6 <c>NumTileSets</c>, <c>NumCharacters</c>, ...).</summary>
    public int Count(TextureSet set) => _counts[set];

    /// <summary>Texture <paramref name="number"/> (1-based) of a set, or null when it doesn't exist.</summary>
    public GameTexture? Get(TextureSet set, int number)
    {
        var info = Sets[set];
        if (number < 1)
        {
            return null;
        }

        if (number > _counts[set])
        {
            // Without the game's art, anything referenced still gets a visible placeholder.
            return HasArt ? null : Placeholder(set);
        }

        return Pages(set, number)?[0];
    }

    /// <summary>
    /// Like <see cref="Get(TextureSet, int)"/>, but for a texture cut into pages (see <see cref="PageHeight"/>) returns the
    /// page holding source row <paramref name="sourceY"/> and makes <paramref name="sourceY"/> relative to that page.
    /// </summary>
    public GameTexture? Get(TextureSet set, int number, ref float sourceY)
    {
        if (number < 1 || number > _counts[set])
        {
            return Get(set, number);
        }

        var pages = Pages(set, number);
        if (pages is null || pages.Length == 1)
        {
            return pages?[0];
        }

        var page = Math.Clamp((int)(sourceY / PageHeight), 0, pages.Length - 1);
        sourceY -= page * PageHeight;
        return pages[page];
    }

    /// <summary>
    /// The texture's pages, or null while its file is still downloading (in the browser): it's drawn from the frame it
    /// arrives on, rather than the game waiting for it. The interface's own images always load at once.
    /// </summary>
    private GameTexture[]? Pages(TextureSet set, int number)
    {
        var info = Sets[set];
        var path = FilePath(info, number);
        if (!_loaded.ContainsKey(path) && !LoadsAtOnce.Contains(set) && !ClientPlatform.Files.IsReady(path))
        {
            ClientPlatform.Files.Fetch(path);
            return null;
        }

        return Load(path, info.Encrypted, !OwnTextureSets.Contains(set));
    }

    /// <summary>Sets that windows measure themselves by, so they can't be missing for a frame.</summary>
    private static readonly HashSet<TextureSet> LoadsAtOnce = [TextureSet.Gui, TextureSet.Button, TextureSet.ButtonClicked, TextureSet.ButtonHover];

    public GameTexture Get(MiscTexture texture)
    {
        var path = Path.Combine(_graphicsDirectory, "misc", MiscFileName(texture));
        return ClientPlatform.Files.Exists(path) ? Load(path, encrypted: true, atlas: true)[0] : texture == MiscTexture.White ? White : PlaceholderOfSize(32, 32);
    }

    /// <summary>A texture outside the numbered sets (fonts and such), by path relative to the graphics folder.</summary>
    public GameTexture? GetFile(string relativePath, bool encrypted)
    {
        var path = Path.Combine(_graphicsDirectory, relativePath);
        return ClientPlatform.Files.Exists(path) ? Load(path, encrypted, atlas: true)[0] : null;
    }

    public string GraphicsDirectory => _graphicsDirectory;

    private string FilePath((string Folder, string Suffix, bool Encrypted) info, int number) =>
        Path.Combine(_graphicsDirectory, info.Folder, $"{number}{info.Suffix}.png");

    private static string MiscFileName(MiscTexture texture) => texture switch
    {
        MiscTexture.Note => "note.png",
        MiscTexture.QuestComplete => "questcomplete.png",
        MiscTexture.Lightmap => "lightmap.png",
        MiscTexture.Shadow => "shadow.png",
        MiscTexture.Slash => "Slash.png",
        MiscTexture.Fade => "fader.png",
        MiscTexture.Weather => "weather.png",
        MiscTexture.White => "white.png",
        MiscTexture.Direction => "direction.png",
        MiscTexture.Target => "target.png",
        MiscTexture.Blood => "blood.png",
        MiscTexture.Bars => "bars.png",
        _ => "select.png",
    };

    /// <summary>Loads an image: onto an atlas page when <paramref name="atlas"/> and it's small enough, otherwise as its own texture(s).</summary>
    private GameTexture[] Load(string path, bool encrypted, bool atlas)
    {
        if (_loaded.TryGetValue(path, out var pages))
        {
            return pages;
        }

        try
        {
            var bytes = ClientPlatform.Files.ReadAllBytes(path);
            if (encrypted)
            {
                Decrypt(bytes);
            }

            var (width, height, pixels) = Decode(bytes);
            var name = Path.GetRelativePath(_graphicsDirectory, path).Replace('\\', '/');
            pages = atlas && TextureAtlas.Fits(width, height)
                ? [_atlas.Add(name, width, height, pixels)]
                : OwnTextures(name, width, height, pixels);
        }
        catch (Exception ex)
        {
            _log($"Could not load '{path}': {ex.Message}");
            pages = [PlaceholderOfSize(32, 32)];
        }

        _loaded[path] = pages;
        return pages;
    }

    /// <summary>
    /// Decodes an image file into RGBA bytes with premultiplied alpha (what <see cref="BlendState.AlphaBlend"/> expects).
    /// Decoding here rather than with <c>Texture2D.FromStream</c> gives the same pixels on every platform, the browser included.
    /// </summary>
    public static (int Width, int Height, byte[] Pixels) Decode(byte[] bytes)
    {
        var image = StbImageSharp.ImageResult.FromMemory(bytes, StbImageSharp.ColorComponents.RedGreenBlueAlpha);
        var pixels = image.Data;
        for (var i = 0; i < pixels.Length; i += 4)
        {
            var alpha = pixels[i + 3];
            if (alpha != 255)
            {
                pixels[i] = (byte)((pixels[i] * alpha + 127) / 255);
                pixels[i + 1] = (byte)((pixels[i + 1] * alpha + 127) / 255);
                pixels[i + 2] = (byte)((pixels[i + 2] * alpha + 127) / 255);
            }
        }

        return (image.Width, image.Height, pixels);
    }

    /// <summary>An image as texture(s) of its own; images taller than <see cref="PageHeight"/> become several, top to bottom.</summary>
    private GameTexture[] OwnTextures(string name, int width, int height, byte[] pixels)
    {
        var rowBytes = width * 4;
        var pages = new GameTexture[(height + PageHeight - 1) / PageHeight];
        for (var i = 0; i < pages.Length; i++)
        {
            var top = i * PageHeight;
            var pageHeight = Math.Min(PageHeight, height - top);
            var pageName = pages.Length == 1 ? name : $"{name} (page {i + 1})";
            var texture = new Texture2D(_device, width, pageHeight) { Name = pageName };
            texture.SetData(pixels, top * rowBytes, pageHeight * rowBytes);
            _ownTextures.Add(texture);
            pages[i] = new GameTexture(texture, 0, 0, width, pageHeight, pageName);
        }

        return pages;
    }

    /// <summary>VB6 <c>DecryptByte</c>: swaps bytes 0/1, 2/3 and 4/5 (its own inverse).</summary>
    public static void Decrypt(byte[] data)
    {
        for (var i = 0; i + 1 < Math.Min(6, data.Length); i += 2)
        {
            (data[i], data[i + 1]) = (data[i + 1], data[i]);
        }
    }

    /// <summary>Placeholder sized like the real sheets (characters are 8 frames x 4 directions of 32x48, tilesets 8 tiles wide, ...).</summary>
    private GameTexture Placeholder(TextureSet set) => set switch
    {
        TextureSet.Character or TextureSet.Paperdoll => PlaceholderOfSize(256, 192, (int)set),
        TextureSet.Tileset => PlaceholderOfSize(256, 256, (int)set),
        TextureSet.Gui => PlaceholderOfSize(64, 64, (int)set),
        TextureSet.Panorama or TextureSet.Fog => PlaceholderOfSize(256, 256, (int)set),
        TextureSet.Animation => PlaceholderOfSize(960, 192, (int)set),
        _ => PlaceholderOfSize(32, 32, (int)set),
    };

    /// <summary>
    /// A grid of 32x32 cells, each a different colour (from the set and the cell's position), so screenshots show which
    /// cell of a sheet was drawn.
    /// </summary>
    private GameTexture PlaceholderOfSize(int width, int height, int seed = 0)
    {
        if (_placeholders.TryGetValue((width, height, seed), out var texture))
        {
            return texture;
        }

        var pixels = new Color[width * height];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var cell = ((y / 32) * 31) + ((x / 32) * 7) + (seed * 53);
                var hue = (cell * 47) % 360;
                var edge = x % 32 == 0 || y % 32 == 0 || x % 32 == 31 || y % 32 == 31;
                pixels[(y * width) + x] = FromHue(hue, edge ? 0.95f : 0.6f);
            }
        }

        var own = new Texture2D(_device, width, height) { Name = $"placeholder {width}x{height}" };
        own.SetData(pixels);
        _ownTextures.Add(own);
        texture = new GameTexture(own, 0, 0, width, height, own.Name);
        _placeholders[(width, height, seed)] = texture;
        return texture;
    }

    private static Color FromHue(int hue, float value)
    {
        var c = value * 0.55f;
        var h = hue / 60f;
        var x = c * (1 - Math.Abs((h % 2) - 1));
        var (r, g, b) = (int)h switch
        {
            0 => (c, x, 0f),
            1 => (x, c, 0f),
            2 => (0f, c, x),
            3 => (0f, x, c),
            4 => (x, 0f, c),
            _ => (c, 0f, x),
        };
        var m = value - c;
        return new Color(r + m, g + m, b + m);
    }

    public void Dispose()
    {
        foreach (var texture in _ownTextures)
        {
            texture.Dispose();
        }

        _atlas.Dispose();
    }
}
