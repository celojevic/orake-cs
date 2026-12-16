using System.IO.Compression;

namespace Orake.Client.WebHost;

/// <summary>
/// What the browser client is given of a game's "Data Files" folder: the list of its files (<c>files.txt</c>) and the
/// small files the client reads all at start-up in one zip (<c>preload.zip</c>).
/// </summary>
public static class DataFiles
{
    /// <summary>
    /// The folder's files, relative and with forward slashes. Never the player's own settings and logs (config.ini
    /// keeps the saved login and password). For publishing, also not the music: it is .wav, which the browser client
    /// can't play, and most of the folder's size.
    /// </summary>
    public static List<string> List(string folder, bool publishing) => Directory
        .EnumerateFiles(folder, "*", SearchOption.AllDirectories)
        .Select(file => Path.GetRelativePath(folder, file).Replace('\\', '/'))
        .Where(relative => !IsPrivate(relative) && !(publishing && IsUnplayableMusic(relative)))
        .Order(StringComparer.OrdinalIgnoreCase)
        .ToList();

    /// <summary>The client reads every cached item, NPC, quest... record when it starts: thousands of files of a few KB each.</summary>
    public static bool IsPreloaded(string relative) =>
        relative.StartsWith("cache/", StringComparison.OrdinalIgnoreCase)
        || (!relative.Contains('/') && relative.EndsWith(".ini", StringComparison.OrdinalIgnoreCase));

    public static byte[] Preload(string folder, IEnumerable<string> files)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var relative in files.Where(IsPreloaded))
            {
                zip.CreateEntryFromFile(Path.Combine(folder, relative), relative, CompressionLevel.Optimal);
            }
        }

        return buffer.ToArray();
    }

    /// <summary>
    /// Writes files.txt and preload.zip to <paramref name="output"/>, with upload.txt: the files to publish beside
    /// them (the ones not in the zip).
    /// </summary>
    public static void Export(string folder, string output)
    {
        var files = List(folder, publishing: true);
        Directory.CreateDirectory(output);
        File.WriteAllText(Path.Combine(output, "files.txt"), string.Join('\n', files));
        File.WriteAllBytes(Path.Combine(output, "preload.zip"), Preload(folder, files));
        File.WriteAllText(Path.Combine(output, "upload.txt"), string.Join('\n', files.Where(file => !IsPreloaded(file))));
    }

    private static bool IsPrivate(string relative) =>
        relative.Equals("config.ini", StringComparison.OrdinalIgnoreCase)
        || relative.Equals("keybinds.ini", StringComparison.OrdinalIgnoreCase)
        || relative.StartsWith("logs/", StringComparison.OrdinalIgnoreCase)
        || relative.EndsWith(".vdf", StringComparison.OrdinalIgnoreCase);

    private static bool IsUnplayableMusic(string relative) =>
        relative.StartsWith("music/", StringComparison.OrdinalIgnoreCase)
        && relative.EndsWith(".wav", StringComparison.OrdinalIgnoreCase);
}
