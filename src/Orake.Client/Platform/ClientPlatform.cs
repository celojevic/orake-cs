using System.Diagnostics;
using System.Text;

namespace Orake.Client.Platform;

/// <summary>
/// Where the client reads its game files (art, sounds, cached maps and content) and writes its settings. The desktop
/// uses the disk; the browser can't, so its host supplies its own (files fetched from the web server, writes kept in
/// browser storage). Paths are the same strings either way, built from <see cref="ClientOptions.DataDirectory"/>.
/// </summary>
public interface IClientFiles
{
    bool Exists(string path);

    /// <summary>The whole file; throws <see cref="IOException"/> (or a subclass) when it can't be read.</summary>
    byte[] ReadAllBytes(string path);

    /// <summary>Creates or replaces the file, creating its folder if needed.</summary>
    void WriteAllBytes(string path, byte[] bytes);

    /// <summary>A URI that <c>Song.FromUri</c> can stream from.</summary>
    Uri MediaUri(string path);

    /// <summary>
    /// Whether <see cref="ReadAllBytes"/> can return the file without waiting on the network. The browser downloads a
    /// game file on first use, and a read then would hold up the frame; see <see cref="Fetch"/>.
    /// </summary>
    bool IsReady(string path) => true;

    /// <summary>The names of the files in a folder (not its subfolders), sorted (VB6 <c>Dir</c>, for the editors' lists).</summary>
    IReadOnlyList<string> List(string directory) => [];

    /// <summary>Starts downloading the file in the background, if it isn't ready; <see cref="IsReady"/> says when it is.</summary>
    void Fetch(string path)
    {
    }
}

/// <summary>The files on disk.</summary>
public sealed class DiskFiles : IClientFiles
{
    public bool Exists(string path) => File.Exists(path);

    public byte[] ReadAllBytes(string path) => File.ReadAllBytes(path);

    public void WriteAllBytes(string path, byte[] bytes)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllBytes(path, bytes);
    }

    public Uri MediaUri(string path) => new(Path.GetFullPath(path));

    public IReadOnlyList<string> List(string directory) =>
        Directory.Exists(directory)
            ? Directory.GetFiles(directory).Select(Path.GetFileName).OfType<string>().Order(StringComparer.OrdinalIgnoreCase).ToList()
            : [];
}

/// <summary>The services that differ between the desktop and the browser. A host replaces them before the game starts.</summary>
public static class ClientPlatform
{
    public static IClientFiles Files { get; set; } = new DiskFiles();

    /// <summary>Opens a web page (VB6 <c>ShellExecute</c>).</summary>
    public static Action<string> OpenUrl { get; set; } = url => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });

    /// <summary>Lines of a text file, like <see cref="File.ReadAllLines(string)"/> (UTF-8, or the encoding its BOM names).</summary>
    public static string[] ReadAllLines(string path)
    {
        using var reader = new StreamReader(new MemoryStream(Files.ReadAllBytes(path)), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var lines = new List<string>();
        while (reader.ReadLine() is { } line)
        {
            lines.Add(line);
        }

        return [.. lines];
    }

    /// <summary>Like <see cref="File.WriteAllLines(string, IEnumerable{string})"/>: UTF-8 without a BOM.</summary>
    public static void WriteAllLines(string path, IEnumerable<string> lines)
    {
        var text = new StringBuilder();
        foreach (var line in lines)
        {
            text.Append(line).Append(Environment.NewLine);
        }

        Files.WriteAllBytes(path, new UTF8Encoding(false).GetBytes(text.ToString()));
    }
}
