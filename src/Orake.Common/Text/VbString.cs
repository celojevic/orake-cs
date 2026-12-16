using System.Text;

namespace Orake.Common.Text;

/// <summary>
/// Reproduces the VB6 string semantics the original protocol and data files depend on.
/// </summary>
public static class VbString
{
    /// <summary>
    /// VB6 converted strings with StrConv (system ANSI code page). Latin-1 maps every byte 0-255
    /// to a char and back unchanged, so relayed data survives a round trip byte-for-byte.
    /// </summary>
#if NETFRAMEWORK
    public static Encoding Ansi => Encoding.GetEncoding(28591);
#else
    public static Encoding Ansi => Encoding.Latin1;
#endif

    /// <summary>A freshly declared VB6 <c>String * N</c>: N null characters.</summary>
    public static string NewFixed(int length) => new('\0', length);

    /// <summary>Assigning to a VB6 <c>String * N</c>: truncates, or pads with spaces.</summary>
    public static string ToFixed(string? value, int length)
    {
        value ??= string.Empty;
        return value.Length >= length ? value[..length] : value.PadRight(length);
    }

    /// <summary>VB6 <c>Trim$</c>: strips spaces only (not tabs or nulls).</summary>
    public static string Trim(string? value) => (value ?? string.Empty).Trim(' ');

    /// <summary>The original <c>TrimToNull</c>: <c>Trim$</c>, then cut at the first null character.</summary>
    public static string TrimToNull(string? value)
    {
        var trimmed = Trim(value);
        var nullIndex = trimmed.IndexOf('\0');
        return nullIndex >= 0 ? trimmed[..nullIndex] : trimmed;
    }
}
