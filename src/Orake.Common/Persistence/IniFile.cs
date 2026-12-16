using System.Globalization;
using Orake.Common.Text;

namespace Orake.Common.Persistence;

/// <summary>
/// Reads and writes Windows-style .ini files compatibly with the VB6 <c>GetVar</c>/<c>PutVar</c> helpers
/// (GetPrivateProfileString / WritePrivateProfileString). Section and key names are case-insensitive.
/// </summary>
public sealed class IniFile
{
    private readonly List<Section> _sections = [];

    public static IniFile Load(string path) =>
        File.Exists(path) ? Parse(File.ReadAllText(path, VbString.Ansi)) : new IniFile();

    public static IniFile Parse(string text)
    {
        var ini = new IniFile();
        Section? current = null;
        foreach (var rawLine in text.Split('\n'))
        {
            var line = rawLine.TrimEnd('\r');
            var trimmed = line.Trim();
            if (trimmed.StartsWith('[') && trimmed.EndsWith(']'))
            {
                current = ini.GetOrAddSection(trimmed[1..^1].Trim());
                continue;
            }

            var equals = line.IndexOf('=');
            if (current is null || equals < 0 || trimmed.StartsWith(';'))
            {
                continue;
            }

            current.Set(line[..equals].Trim(), line[(equals + 1)..]);
        }

        return ini;
    }

    /// <summary>Returns the value, or an empty string if missing (like <c>GetVar</c>).</summary>
    public string Get(string section, string key)
    {
        var value = FindSection(section)?.Get(key);
        if (value is null)
        {
            return string.Empty;
        }

        value = value.Trim();
        if (value.Length >= 2 && (value[0] == '"' || value[0] == '\'') && value[^1] == value[0])
        {
            value = value[1..^1];
        }

        return value;
    }

    public void Set(string section, string key, string value) => GetOrAddSection(section).Set(key, value);

    public IEnumerable<string> GetKeys(string section) => FindSection(section)?.Keys ?? [];

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path, ToText(), VbString.Ansi);
    }

    /// <summary>The file's text, as <see cref="Save"/> writes it (CRLF line ends).</summary>
    public string ToText()
    {
        var text = new System.Text.StringBuilder();
        foreach (var section in _sections)
        {
            text.Append('[').Append(section.Name).Append("]\r\n");
            foreach (var (key, value) in section.Entries)
            {
                text.Append(key).Append('=').Append(value).Append("\r\n");
            }
        }

        return text.ToString();
    }

    /// <summary>Updates a single key in a file on disk, keeping everything else (like <c>PutVar</c>).</summary>
    public static void Write(string path, string section, string key, string value)
    {
        var ini = Load(path);
        ini.Set(section, key, value);
        ini.Save(path);
    }

    private Section? FindSection(string name) =>
        _sections.Find(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));

    private Section GetOrAddSection(string name)
    {
        var section = FindSection(name);
        if (section is null)
        {
            section = new Section(name);
            _sections.Add(section);
        }

        return section;
    }

    private sealed class Section(string name)
    {
        private readonly List<KeyValuePair<string, string>> _entries = [];

        public string Name { get; } = name;

        public IEnumerable<KeyValuePair<string, string>> Entries => _entries;

        public IEnumerable<string> Keys => _entries.Select(e => e.Key);

        public string? Get(string key)
        {
            var index = IndexOf(key);
            return index >= 0 ? _entries[index].Value : null;
        }

        public void Set(string key, string value)
        {
            var index = IndexOf(key);
            if (index >= 0)
            {
                _entries[index] = new(_entries[index].Key, value);
            }
            else
            {
                _entries.Add(new(key, value));
            }
        }

        private int IndexOf(string key) =>
            _entries.FindIndex(e => string.Equals(e.Key, key, StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>VB6 numeric conversions used when reading text data.</summary>
public static class VbConvert
{
    /// <summary>
    /// VB6 <c>Val</c>: parses the longest leading number (ignoring spaces), returning 0 if there is none.
    /// </summary>
    public static double Val(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return 0;
        }

        var compact = text.Replace(" ", string.Empty).Replace("\t", string.Empty);
        var end = 0;
        if (end < compact.Length && (compact[end] == '-' || compact[end] == '+'))
        {
            end++;
        }

        var sawDigit = false;
        var sawDot = false;
        while (end < compact.Length && (compact[end] is >= '0' and <= '9' || (compact[end] == '.' && !sawDot)))
        {
            sawDot |= compact[end] == '.';
            sawDigit |= compact[end] is >= '0' and <= '9';
            end++;
        }

        return sawDigit && double.TryParse(compact[..end], NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            ? value
            : 0;
    }

    /// <summary><c>Val</c> converted to a VB6 Long the way assignment does (banker's rounding, saturated).</summary>
    public static int ValInt(string? text) => (int)Math.Clamp(Math.Round(Val(text), MidpointRounding.ToEven), int.MinValue, int.MaxValue);

    public static byte ValByte(string? text) => (byte)Math.Clamp(ValInt(text), 0, 255);
}
