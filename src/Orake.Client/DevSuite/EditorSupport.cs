using System.Globalization;
using Orake.Client.Core;
using Orake.Common.Game;
using Orake.Common.Persistence;
using Orake.Common.Text;

namespace Orake.Client.DevSuite;

/// <summary>
/// The records an editor has touched (VB6 <c>Item_Changed()</c> ...): saved together on OK (VB6 <c>*EditorOk</c>:
/// one revision bump, then every changed record), or put back on Cancel. VB6 cleared the arrays and asked the server
/// for everything again; the records are restored from a copy taken when first touched instead, which gives the same.
/// </summary>
public sealed class ChangedRecords<T>(DataRevision kind, Func<int, T> record, int max) where T : class, IVb6Record
{
    private readonly SortedDictionary<int, byte[]> _originals = new();

    public DataRevision Kind { get; } = kind;

    public bool IsChanged(int index) => _originals.ContainsKey(index);

    public IEnumerable<int> Changed => _originals.Keys;

    /// <summary>VB6 <c>X_Changed(EditorIndex) = True</c>.</summary>
    public void Mark(int index)
    {
        if (index >= 1 && index <= max && !_originals.ContainsKey(index))
        {
            _originals[index] = Vb6Binary.Write(record(index));
        }
    }

    /// <summary>VB6 <c>*EditorOk</c>: bumps the revision and sends every changed record.</summary>
    public void Save(GameClient client)
    {
        client.Editors.BumpRevision(Kind);
        foreach (var index in _originals.Keys)
        {
            client.Editors.SendSave(Kind, index);
        }

        _originals.Clear();
    }

    /// <summary>VB6 <c>*EditorCancel</c>: every touched record goes back to what it was.</summary>
    public void Cancel()
    {
        foreach (var (index, data) in _originals)
        {
            Vb6Binary.Read(data, record(index));
        }

        _originals.Clear();
    }
}

/// <summary>VB6 runtime functions the form code uses.</summary>
public static class Vb
{
    /// <summary>VB6 <c>Val</c>: the number at the start of the text (spaces ignored), 0 when there is none.</summary>
    public static double Val(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return 0;
        }

        var s = text.Replace(" ", string.Empty).Replace("\t", string.Empty);
        if (s.StartsWith("&H", StringComparison.OrdinalIgnoreCase))
        {
            var hex = new string(s[2..].TakeWhile(Uri.IsHexDigit).ToArray());
            return hex.Length == 0 ? 0 : long.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        }

        var end = 0;
        var seenDigit = false;
        var seenDot = false;
        if (end < s.Length && (s[end] == '-' || s[end] == '+'))
        {
            end++;
        }

        while (end < s.Length && (char.IsAsciiDigit(s[end]) || (s[end] == '.' && !seenDot)))
        {
            seenDot |= s[end] == '.';
            seenDigit |= char.IsAsciiDigit(s[end]);
            end++;
        }

        return seenDigit && double.TryParse(s[..end], NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;
    }

    /// <summary>VB6 <c>CLng(Val(text))</c> as the form code assigned it to a Long (rounded half to even; clamped).</summary>
    public static int Long(string? text) => (int)Math.Clamp(Math.Round(Val(text), MidpointRounding.ToEven), int.MinValue, int.MaxValue);

    /// <summary>A Byte field set from a number (VB6 raised an overflow outside 0-255; the value is clamped).</summary>
    public static byte Byte(double value) => (byte)Math.Clamp(Math.Round(value, MidpointRounding.ToEven), 0, 255);

    public static bool IsNumeric(string? text) =>
        !string.IsNullOrWhiteSpace(text) && double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out _);

    /// <summary>VB6 <c>Trim$</c> of a fixed-length string field (the padding goes).</summary>
    public static string Trim(string? text) => VbString.Trim(text ?? string.Empty);

    public static string Str(long value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// VB6 <c>txtSearch_Change</c> in the editors: selects the first "n: name" entry whose name starts with the text
    /// (case-insensitive).
    /// </summary>
    public static void Search(VbListBox list, string text)
    {
        for (var i = 0; i < list.ListCount; i++)
        {
            var find = (Str(i + 1) + ": " + text).Trim();
            var entry = list.Items[i].Trim();
            if (entry.Length >= find.Length && entry[..find.Length].Equals(find, StringComparison.OrdinalIgnoreCase))
            {
                list.ListIndex = i;
                return;
            }
        }
    }

    /// <summary>VB6 <c>lstIndex.RemoveItem n - 1: lstIndex.AddItem n &amp; ": " &amp; name, n - 1</c> keeping the selection.</summary>
    public static void Rename(VbListBox list, int index, string name)
    {
        if (index < 1 || index > list.ListCount)
        {
            return;
        }

        list.SetItem(index - 1, Str(index) + ": " + name);
    }
}
