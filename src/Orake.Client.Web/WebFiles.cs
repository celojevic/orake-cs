using Microsoft.JSInterop;
using Orake.Client.Platform;

namespace Orake.Client.Web;

/// <summary>
/// The client's files in the browser.
/// <list type="bullet">
/// <item>Game files (paths under the data directory) are fetched from the web server when first read, with a
/// synchronous request, since the game reads files in the middle of a frame. Which files exist comes from the list
/// the server provides (<c>data/files.txt</c>), so checking costs no request. Names match without regard to case,
/// as on Windows, where the game was made.</item>
/// <item>Files the client writes under the data directory (downloaded maps and content, data revisions) are kept in
/// memory for the session.</item>
/// <item>Other files (options and key bindings) are kept in the browser's local storage, so they last.</item>
/// </list>
/// </summary>
public sealed class WebFiles : IClientFiles
{
    private const string StoragePrefix = "orake:";

    private readonly IJSInProcessRuntime _js;
    private readonly Uri _baseUri;
    private readonly string _dataPrefix;
    private readonly Dictionary<string, string> _served = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, byte[]?> _written = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, byte[]> _preloaded = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="manifest">The served files, one path per line, relative to the data directory.</param>
    public WebFiles(IJSInProcessRuntime js, Uri baseUri, string dataDirectory, string manifest)
    {
        _js = js;
        _baseUri = baseUri;
        _dataPrefix = Normalize(dataDirectory).TrimEnd('/') + "/";
        foreach (var line in manifest.Split('\n'))
        {
            var relative = line.Trim().Replace('\\', '/');
            if (relative.Length > 0)
            {
                _served[relative] = relative;
            }
        }
    }

    /// <summary>
    /// Files fetched ahead of time (the host's <c>data/preload.zip</c>: the content cache the client reads all at once
    /// on start-up, which would otherwise be thousands of requests), keyed by path relative to the data directory.
    /// </summary>
    public void Preload(string relativePath, byte[] bytes) => _preloaded[relativePath.Replace('\\', '/')] = bytes;

    public bool Exists(string path)
    {
        var key = Normalize(path);
        if (Written(key) is not null)
        {
            return true;
        }

        return ServedPath(key) is not null;
    }

    public byte[] ReadAllBytes(string path)
    {
        var key = Normalize(path);
        if (Written(key) is { } bytes)
        {
            return bytes;
        }

        var served = ServedPath(key) ?? throw new FileNotFoundException($"No such file: {path}", path);
        if (_preloaded.TryGetValue(served, out bytes))
        {
            return bytes;
        }

        return _js.Invoke<byte[]?>("orakeFiles.read", Url(served).ToString())
            ?? throw new IOException($"Could not download {served}.");
    }

    public void WriteAllBytes(string path, byte[] bytes)
    {
        var key = Normalize(path);
        _written[key] = bytes;
        if (!key.StartsWith(_dataPrefix, StringComparison.OrdinalIgnoreCase))
        {
            _js.InvokeVoid("orakeFiles.store", StoragePrefix + key.ToLowerInvariant(), Convert.ToBase64String(bytes));
        }
    }

    public Uri MediaUri(string path) =>
        ServedPath(Normalize(path)) is { } served ? Url(served) : throw new FileNotFoundException($"No such file: {path}", path);

    /// <summary>A file written this session, or (outside the data directory) one saved in local storage earlier.</summary>
    private byte[]? Written(string key)
    {
        if (_written.TryGetValue(key, out var bytes))
        {
            return bytes;
        }

        if (!key.StartsWith(_dataPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var stored = _js.Invoke<string?>("orakeFiles.load", StoragePrefix + key.ToLowerInvariant());
            bytes = stored is null ? null : Convert.FromBase64String(stored);
            _written[key] = bytes;
        }

        return bytes;
    }

    /// <summary>The served file's path relative to the data directory, spelled as the server has it.</summary>
    private string? ServedPath(string key) =>
        key.StartsWith(_dataPrefix, StringComparison.OrdinalIgnoreCase) && _served.TryGetValue(key[_dataPrefix.Length..], out var served)
            ? served
            : null;

    private Uri Url(string served) =>
        new(_baseUri, "data/" + string.Join('/', served.Split('/').Select(Uri.EscapeDataString)));

    /// <summary>One spelling per path: forward slashes, no "." or empty segments.</summary>
    private static string Normalize(string path)
    {
        var parts = new List<string>();
        foreach (var part in path.Replace('\\', '/').Split('/'))
        {
            if (part.Length == 0 || part == ".")
            {
                continue;
            }

            if (part == ".." && parts.Count > 0)
            {
                parts.RemoveAt(parts.Count - 1);
                continue;
            }

            parts.Add(part);
        }

        return "/" + string.Join('/', parts);
    }
}
