using System.Globalization;
using Microsoft.Xna.Framework.Input;

namespace Orake.Client.Input;

/// <summary>
/// The player's key bindings (VB6 <c>modKeybinds</c>: <c>ControlsRec</c>, <c>ResetKeybinds</c>, <c>SaveKeybinds</c>,
/// <c>LoadKeybinds</c>). Keys are Windows virtual-key codes, as VB6 stored them, so a VB6 <c>keybinds.ini</c> loads as
/// is. Each action has two bindings at index 1 and 2 (index 0 unused, like VB6); 0 means unbound.
/// </summary>
public sealed class KeyBindings
{
    /// <summary>Virtual-key codes VB6 used by name (<c>vbKeyShift</c>, <c>vbKeyMinus</c>, ...).</summary>
    public const int VkBack = 8, VkTab = 9, VkReturn = 13, VkShift = 16, VkControl = 17, VkMenu = 18, VkPause = 19,
        VkCapital = 20, VkEscape = 27, VkSpace = 32, VkPageUp = 33, VkPageDown = 34, VkEnd = 35, VkHome = 36, VkLeft = 37,
        VkUp = 38, VkRight = 39, VkDown = 40, VkSnapshot = 44, VkInsert = 45, VkDelete = 46, VkNumpad0 = 96,
        VkMultiply = 106, VkAdd = 107, VkSubtract = 109, VkDecimal = 110, VkDivide = 111, VkF1 = 112, VkNumLock = 144,
        VkScrollLock = 145, VkSemicolon = 186, VkEquals = 187, VkMinus = 189, VkTilde = 192, VkBackslash = 220;

    // gameplay
    public int[] MoveUpKey = new int[3];
    public int[] MoveDownKey = new int[3];
    public int[] MoveLeftKey = new int[3];
    public int[] MoveRightKey = new int[3];
    public int[] AttackKey = new int[3];
    public int[] SprintKey = new int[3];
    public int[] CrawlKey = new int[3];
    public int[] PickupKey = new int[3];
    public int[] RageKey = new int[3];
    public int[] CancelTransformKey = new int[3];

    // chat
    public int[] ChatOnKey = new int[3];
    public int[] ChatOffKey = new int[3];
    public int[] GlobalChatKey = new int[3];
    public int[] MapChatKey = new int[3];
    public int[] EmoteChatKey = new int[3];
    public int[] PartyChatKey = new int[3];
    public int[] GuildChatKey = new int[3];

    // GUI
    public int[] InventoryKey = new int[3];
    public int[] SpellsKey = new int[3];
    public int[] CharInfoKey = new int[3];
    public int[] OptionsKey = new int[3];
    public int[] QuestsKey = new int[3];
    public int[] GuildKey = new int[3];
    public int[] PetKey = new int[3];
    public int[] KeybindsKey = new int[3];
    public int[] GuiKey = new int[3];
    public int[] CyclePageKey = new int[3];
    public int[] MinimapKey = new int[3];
    public int[] TargetKey = new int[3];

    /// <summary>VB6 <c>HotbarKey1</c>..<c>HotbarKey12</c>, 1-based.</summary>
    public int[] HotbarKey = new int[13];

    // externals
    public int[] WikiKey = new int[3];
    public int[] WorldMapKey = new int[3];
    public int[] ShopKey = new int[3];
    public int[] ScreenshotKey = new int[3];

    public KeyBindings() => ResetToDefaults();

    /// <summary>The ini file next to the client (VB6 kept it in <c>Data Files\keybinds.ini</c>).</summary>
    public static string DefaultPath => Path.Combine(AppContext.BaseDirectory, "keybinds.ini");

    /// <summary>The ini names, in VB6 <c>SaveKeybinds</c> order; each name gets " 1" and " 2".</summary>
    private IEnumerable<(string Name, int[] Keys)> Pairs()
    {
        yield return ("Attack/Interact Key", AttackKey);
        yield return ("Crawl/Show Map Items Key", CrawlKey);
        yield return ("Move Down Key", MoveDownKey);
        yield return ("Move Left Key", MoveLeftKey);
        yield return ("Move Right Key", MoveRightKey);
        yield return ("Move Up Key", MoveUpKey);
        yield return ("Sprint Key", SprintKey);
        yield return ("Pickup Key", PickupKey);
        yield return ("Rage Attack Key", RageKey);
        yield return ("Cancel Transform Key", CancelTransformKey);
        yield return ("Close Chat Key", ChatOffKey);
        yield return ("Open Chat Key", ChatOnKey);
        yield return ("Global Chat Channel Key", GlobalChatKey);
        yield return ("Map Chat Channel Key", MapChatKey);
        yield return ("Emote Chat Channel Key", EmoteChatKey);
        yield return ("Party Chat Channel Key", PartyChatKey);
        yield return ("Guild Chat Channel Key", GuildChatKey);
        yield return ("Character Info Key", CharInfoKey);
        yield return ("Cycle Pages Key", CyclePageKey);
        yield return ("Guild Tab Key", GuildKey);
        yield return ("Inventory Key", InventoryKey);
        yield return ("Edit Keybinds Key", KeybindsKey);
        yield return ("Minimap Key", MinimapKey);
        yield return ("Options Key", OptionsKey);
        yield return ("Pet Key", PetKey);
        yield return ("Quest Tab Key", QuestsKey);
        yield return ("Spell Book Key", SpellsKey);
        yield return ("Target Key", TargetKey);
        yield return ("GUI Key", GuiKey);
        yield return ("Wiki Key", WikiKey);
        yield return ("World Map Key", WorldMapKey);
        yield return ("Shop Key", ShopKey);
        yield return ("Screenshot Key", ScreenshotKey);
    }

    /// <summary>VB6 <c>ResetKeybinds</c>: the default bindings.</summary>
    public void ResetToDefaults()
    {
        Set(MoveDownKey, 'S', VkDown);
        Set(MoveLeftKey, 'A', VkLeft);
        Set(MoveRightKey, 'D', VkRight);
        Set(MoveUpKey, 'W', VkUp);
        Set(AttackKey, VkControl, 'F');
        Set(CrawlKey, VkMenu, 0);
        Set(PickupKey, VkSpace, 0);
        Set(RageKey, VkTab, 0);
        Set(SprintKey, VkShift, 0);
        Set(CancelTransformKey, 'T', 0);
        Set(ChatOffKey, VkEscape, 0);
        Set(ChatOnKey, VkReturn, 0);
        Set(GlobalChatKey, VkF1, 0);
        Set(MapChatKey, VkF1 + 1, 0);
        Set(EmoteChatKey, VkF1 + 2, 0);
        Set(PartyChatKey, VkF1 + 3, 0);
        Set(GuildChatKey, VkF1 + 4, 0);
        for (var i = 1; i <= 9; i++)
        {
            HotbarKey[i] = '0' + i;
        }

        HotbarKey[10] = '0';
        HotbarKey[11] = VkMinus;
        HotbarKey[12] = VkEquals;
        Set(CharInfoKey, 'C', 0);
        Set(CyclePageKey, 'X', 0);
        Set(GuildKey, 'G', 0);
        Set(InventoryKey, 'I', 'V');
        Set(KeybindsKey, VkBackslash, 0);
        Set(MinimapKey, 'M', 0);
        Set(OptionsKey, 'O', 0);
        Set(PetKey, 'P', 0);
        Set(QuestsKey, 'Q', 0);
        Set(SpellsKey, 'E', 0);
        Set(TargetKey, 'R', 0);
        Set(GuiKey, 'H', 0);
        Set(WikiKey, VkShift, VkMenu);
        Set(WorldMapKey, VkSemicolon, 0);
        Set(ShopKey, VkTilde, 0);
        Set(ScreenshotKey, VkSnapshot, 0);
    }

    /// <summary>VB6 <c>CheckKeybinds</c>: loads the file, or writes the defaults when there is none.</summary>
    public static KeyBindings LoadOrCreate(string path)
    {
        var bindings = new KeyBindings();
        if (File.Exists(path))
        {
            bindings.Load(path);
        }
        else
        {
            try
            {
                bindings.Save(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The defaults still apply for this session.
            }
        }

        return bindings;
    }

    /// <summary>
    /// VB6 <c>LoadKeybinds</c>: the <c>[Keybinds]</c> section of an ini file. Missing or bad values keep their current
    /// binding (VB6 <c>On Error Resume Next</c>). VB6 read "Screenshot Key 1" into both screenshot bindings; fixed.
    /// </summary>
    public void Load(string path)
    {
        var values = ReadIni(path, "Keybinds");
        foreach (var (name, keys) in Pairs())
        {
            for (var slot = 1; slot <= 2; slot++)
            {
                if (values.TryGetValue($"{name} {slot}", out var text) && int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var vk))
                {
                    keys[slot] = vk;
                }
            }
        }

        for (var i = 1; i <= 12; i++)
        {
            if (values.TryGetValue($"Hotbar Key {i}", out var text) && int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var vk))
            {
                HotbarKey[i] = vk;
            }
        }
    }

    /// <summary>VB6 <c>SaveKeybinds</c>: writes the <c>[Keybinds]</c> section with VB6's key names.</summary>
    public void Save(string path)
    {
        var lines = new List<string> { "[Keybinds]" };
        foreach (var (name, keys) in Pairs())
        {
            lines.Add($"{name} 1={keys[1].ToString(CultureInfo.InvariantCulture)}");
            lines.Add($"{name} 2={keys[2].ToString(CultureInfo.InvariantCulture)}");
        }

        for (var i = 1; i <= 12; i++)
        {
            lines.Add($"Hotbar Key {i}={HotbarKey[i].ToString(CultureInfo.InvariantCulture)}");
        }

        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllLines(path, lines);
    }

    /// <summary>Either binding of an action is held down (VB6 <c>GetKeyState(Controls.X(1)) &lt; 0 Or GetKeyState(Controls.X(2)) &lt; 0</c>).</summary>
    public static bool IsDown(InputState input, int[] keys) => IsDown(input, keys[1]) || IsDown(input, keys[2]);

    /// <summary>Either binding of an action was released this frame (VB6 <c>HandleKeyUp</c> comparing the key code).</summary>
    public static bool WasReleased(InputState input, int[] keys) => WasReleased(input, keys[1]) || WasReleased(input, keys[2]);

    /// <summary>Either binding of an action went down this frame.</summary>
    public static bool WasPressed(InputState input, int[] keys) => WasPressed(input, keys[1]) || WasPressed(input, keys[2]);

    public static bool IsDown(InputState input, int vk) => vk != 0 && ToKeys(vk).Any(input.Down);

    public static bool WasReleased(InputState input, int vk) => vk != 0 && ToKeys(vk).Any(input.Released);

    public static bool WasPressed(InputState input, int vk) => vk != 0 && ToKeys(vk).Any(input.Pressed);

    /// <summary>
    /// The MonoGame keys for a virtual-key code. MonoGame's <see cref="Keys"/> values are the Windows virtual-key codes,
    /// except that Shift, Ctrl and Alt only exist as left/right keys.
    /// </summary>
    public static Keys[] ToKeys(int vk) => vk switch
    {
        VkShift => [Keys.LeftShift, Keys.RightShift],
        VkControl => [Keys.LeftControl, Keys.RightControl],
        VkMenu => [Keys.LeftAlt, Keys.RightAlt],
        _ => [(Keys)vk],
    };

    /// <summary>VB6 <c>ConvertCharCodeToKeybind</c>: the name shown for a key (e.g. on the hotbar); "" for unknown keys.</summary>
    public static string ToDisplay(int vk)
    {
        if (vk is > 47 and < 58 or > 64 and < 91 or > 96 and < 112)
        {
            return ((char)vk).ToString();
        }

        return vk switch
        {
            VkSnapshot => "Print Screen",
            VkSemicolon => ";",
            VkTab => "Tab",
            VkReturn => "Enter",
            VkControl => "Ctrl",
            VkMenu => "Alt",
            VkShift => "Shift",
            VkCapital => "Caps Lock",
            VkSpace => "Space",
            VkMinus => "-",
            VkEquals => "=",
            VkTilde => "`",
            VkEscape => "Esc",
            >= VkF1 and <= VkF1 + 11 => "F" + (vk - VkF1 + 1).ToString(CultureInfo.InvariantCulture),
            VkScrollLock => "Scroll Lock",
            VkPause => "Pause | Break",
            VkBack => "Backspace",
            VkInsert => "Insert",
            VkHome => "Home",
            VkPageUp => "Page Up",
            VkDelete => "Delete",
            VkEnd => "End",
            VkPageDown => "Page Down",
            VkUp => "Up",
            VkDown => "Down",
            VkLeft => "Left",
            VkRight => "Right",
            VkNumLock => "Num Lock",
            VkDivide => "Numpad /",
            VkMultiply => "Numpad *",
            VkSubtract => "Numpad -",
            VkAdd => "Numpad +",
            VkDecimal => "Numpad .",
            VkBackslash => "\\",
            _ => string.Empty,
        };
    }

    /// <summary>VB6 <c>ConvertKeybindToKeyCode</c>: the key code for a displayed name (for a key binding editor).</summary>
    public static int FromDisplay(string name) => name switch
    {
        "" => 0,
        "Print Screen" => VkSnapshot,
        ";" => VkSemicolon,
        "Esc" => VkEscape,
        "Scroll Lock" => VkScrollLock,
        "Pause | Break" => VkPause,
        "Space" => VkSpace,
        "Shift" => VkShift,
        "Ctrl" => VkControl,
        "Alt" => VkMenu,
        "Tab" => VkTab,
        "Up" => VkUp,
        "Down" => VkDown,
        "Left" => VkLeft,
        "Right" => VkRight,
        "Enter" => VkReturn,
        "`" or "~" => VkTilde,
        "-" or "_" => VkMinus,
        "=" or "+" => VkEquals,
        "\\" or "|" => VkBackslash,
        _ when name.Length >= 2 && name[0] == 'F' && int.TryParse(name[1..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var f) && f is >= 1 and <= 12 => VkF1 + f - 1,
        _ => char.ToUpperInvariant(name[0]),
    };

    private static void Set(int[] keys, int first, int second)
    {
        keys[1] = first;
        keys[2] = second;
    }

    /// <summary>VB6 <c>GetVar</c> (GetPrivateProfileString) for one section: keys are case-insensitive.</summary>
    private static Dictionary<string, string> ReadIni(string path, string section)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var inSection = false;
        foreach (var raw in File.ReadAllLines(path))
        {
            var line = raw.Trim();
            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                inSection = string.Equals(line[1..^1].Trim(), section, StringComparison.OrdinalIgnoreCase);
                continue;
            }

            var equals = line.IndexOf('=');
            if (inSection && equals > 0)
            {
                values[line[..equals].Trim()] = line[(equals + 1)..].Trim();
            }
        }

        return values;
    }
}
