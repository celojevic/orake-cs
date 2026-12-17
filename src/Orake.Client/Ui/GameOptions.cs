using System.Globalization;
using Orake.Client.Platform;

namespace Orake.Client.Ui;

/// <summary>
/// The player's options (VB6 <c>OptionsRec</c> with <c>musicVol</c>/<c>soundVol</c>/<c>resolution</c>), kept in the
/// <c>[Options]</c> section of <c>config.ini</c> next to the client like VB6 <c>SaveOptions</c>/<c>LoadOptions</c>
/// (VB6 used <c>Data Files\config.ini</c>). The login keys VB6 kept in the same section (Username, Password, SavePass)
/// and any other lines are left as they are when saving.
/// </summary>
public sealed class GameOptions
{
    /// <summary>VB6 <c>MAX_RESOLUTION</c>: resolutions 0..3.</summary>
    public const int MaxResolution = 3;

    /// <summary>VB6 <c>Options.Music</c>.</summary>
    public bool Music { get; set; } = true;

    /// <summary>VB6 <c>Options.Sound</c>.</summary>
    public bool Sound { get; set; } = true;

    /// <summary>Music or sound is on (the title screen's audio toggle).</summary>
    public bool AudioOn => Music || Sound;

    /// <summary>Turns music and sound off together when either is on, otherwise both on.</summary>
    public void ToggleAudio()
    {
        var on = !AudioOn;
        Music = on;
        Sound = on;
    }

    /// <summary>VB6 <c>Options.UsernameOn</c>: names over players.</summary>
    public bool UsernameOn { get; set; } = true;

    /// <summary>VB6 <c>Options.DisableAuto</c>: the attack key doesn't toggle one-press attack.</summary>
    public bool DisableAuto { get; set; }

    /// <summary>VB6 <c>Options.MuteGlobal</c>.</summary>
    public bool MuteGlobal { get; set; }

    /// <summary>VB6 <c>musicVol</c>, 0-100 in steps of 10.</summary>
    public int MusicVolume { get; set; } = 100;

    /// <summary>VB6 <c>soundVol</c>, 0-100 in steps of 10.</summary>
    public int SoundVolume { get; set; } = 100;

    /// <summary>
    /// VB6 <c>resolution</c> (0 800x600, 1 1024x576, 2 1152x648, 3 1280x720). VB6 defaulted to 1; this client's
    /// default size is 800x600, so the default here is 0.
    /// </summary>
    public int Resolution { get; set; }

    /// <summary>The file next to the client.</summary>
    public static string DefaultPath => Path.Combine(AppContext.BaseDirectory, "config.ini");

    /// <summary>The logical screen size of a resolution number (VB6 <c>ChangeResolution</c>).</summary>
    public static (int Width, int Height) ResolutionSize(int resolution) => resolution switch
    {
        0 => (800, 600),
        1 => (1024, 576),
        2 => (1152, 648),
        _ => (1280, 720),
    };

    /// <summary>
    /// VB6 <c>LoadOptions</c>: the file's values, or the defaults (written to a new file) when there is none. Values
    /// that don't parse keep their default (VB6 jumped to its error handler and kept whatever was read so far).
    /// </summary>
    public static GameOptions LoadOrCreate(string path)
    {
        var options = new GameOptions();
        if (!ClientPlatform.Files.Exists(path))
        {
            options.TrySave(path);
            return options;
        }

        Dictionary<string, string> values;
        try
        {
            values = ReadSection(ClientPlatform.ReadAllLines(path), "Options");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return options;
        }

        options.Music = Flag(values, "Music", options.Music);
        options.Sound = Flag(values, "Sound", options.Sound);
        options.UsernameOn = Flag(values, "UsernameOn", options.UsernameOn);
        options.DisableAuto = Flag(values, "DisableAuto", options.DisableAuto);
        options.MuteGlobal = Flag(values, "MuteGlobal", options.MuteGlobal);
        options.MusicVolume = Math.Clamp(Number(values, "MusicVol", options.MusicVolume), 0, 100);
        options.SoundVolume = Math.Clamp(Number(values, "SoundVol", options.SoundVolume), 0, 100);
        options.Resolution = Math.Clamp(Number(values, "Resolution", options.Resolution), 0, MaxResolution);
        return options;
    }

    /// <summary>VB6 <c>SaveOptions</c>; false when the file can't be written.</summary>
    public bool TrySave(string path)
    {
        try
        {
            Save(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>VB6 <c>SaveOptions</c>: updates this record's keys in the <c>[Options]</c> section, keeping every other line.</summary>
    public void Save(string path)
    {
        var lines = ClientPlatform.Files.Exists(path) ? ClientPlatform.ReadAllLines(path).ToList() : [];
        foreach (var (key, value) in Values())
        {
            SetValue(lines, "Options", key, value);
        }

        ClientPlatform.WriteAllLines(path, lines);
    }

    /// <summary>The keys and values VB6 <c>SaveOptions</c> wrote (it wrote numbers with <c>Str$</c>; plain numbers here).</summary>
    private IEnumerable<(string Key, string Value)> Values()
    {
        yield return ("Music", Bit(Music));
        yield return ("Sound", Bit(Sound));
        yield return ("UsernameOn", Bit(UsernameOn));
        yield return ("DisableAuto", Bit(DisableAuto));
        yield return ("MusicVol", MusicVolume.ToString(CultureInfo.InvariantCulture));
        yield return ("SoundVol", SoundVolume.ToString(CultureInfo.InvariantCulture));
        yield return ("MuteGlobal", Bit(MuteGlobal));
        yield return ("Resolution", Resolution.ToString(CultureInfo.InvariantCulture));

        static string Bit(bool value) => value ? "1" : "0";
    }

    private static bool Flag(Dictionary<string, string> values, string key, bool fallback) =>
        values.TryGetValue(key, out var text) && int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)
            ? n != 0
            : fallback;

    private static int Number(Dictionary<string, string> values, string key, int fallback) =>
        values.TryGetValue(key, out var text) && int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)
            ? n
            : fallback;

    /// <summary>VB6 <c>GetVar</c> (GetPrivateProfileString) for one section: keys are case-insensitive.</summary>
    private static Dictionary<string, string> ReadSection(IEnumerable<string> lines, string section)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var inSection = false;
        foreach (var raw in lines)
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

    /// <summary>VB6 <c>PutVar</c> (WritePrivateProfileString): replaces the key in its section, or adds it (and the section).</summary>
    private static void SetValue(List<string> lines, string section, string key, string value)
    {
        var sectionStart = -1;
        var sectionEnd = lines.Count;
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i].Trim();
            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                if (sectionStart >= 0)
                {
                    sectionEnd = i;
                    break;
                }

                if (string.Equals(line[1..^1].Trim(), section, StringComparison.OrdinalIgnoreCase))
                {
                    sectionStart = i;
                }

                continue;
            }

            var equals = line.IndexOf('=');
            if (sectionStart >= 0 && equals > 0 && string.Equals(line[..equals].Trim(), key, StringComparison.OrdinalIgnoreCase))
            {
                lines[i] = $"{key}={value}";
                return;
            }
        }

        if (sectionStart < 0)
        {
            lines.Add($"[{section}]");
            lines.Add($"{key}={value}");
            return;
        }

        // After the section's last key (before any blank lines that end it).
        var insertAt = sectionEnd;
        while (insertAt - 1 > sectionStart && lines[insertAt - 1].Trim().Length == 0)
        {
            insertAt--;
        }

        lines.Insert(insertAt, $"{key}={value}");
    }
}
