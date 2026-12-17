using Microsoft.JSInterop;
using Orake.Client.Platform;

namespace Orake.Client.Web;

/// <summary>
/// The client's files in the browser.
/// <list type="bullet">
/// <item>Game files (paths under the data directory) are downloaded on first use. Art and sounds ask first
/// (<see cref="IsReady"/>) and download in the background (<see cref="Fetch"/>), so the game doesn't stop while they
/// come; anything read before it's ready is fetched with a synchronous request, since the game reads files in the
/// middle of a frame. Which files exist comes from their list (<c>files.txt</c>), so checking costs no request. Names match without regard to case,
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
    private readonly Func<string, Uri> _dataUrl;
    private readonly string _dataPrefix;
    private readonly Dictionary<string, string> _served = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, byte[]?> _written = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, byte[]> _preloaded = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, byte[]> _fetched = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _fetching = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _failed = new(StringComparer.OrdinalIgnoreCase);
    private readonly DotNetObjectReference<WebFiles> _self;

    /// <param name="dataUrl">Where a game file is downloaded from, by its path relative to the data directory.</param>
    /// <param name="manifest">The game files, one path per line, relative to the data directory.</param>
    public WebFiles(IJSInProcessRuntime js, Func<string, Uri> dataUrl, string dataDirectory, string manifest)
    {
        _js = js;
        _dataUrl = dataUrl;
        _self = DotNetObjectReference.Create(this);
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

    public IReadOnlyList<string> List(string directory)
    {
        var prefix = Normalize(directory).TrimEnd('/') + "/";
        if (!prefix.StartsWith(_dataPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return [];
        }

        var relative = prefix[_dataPrefix.Length..];
        return _served.Keys
            .Where(k => k.StartsWith(relative, StringComparison.OrdinalIgnoreCase) && k.IndexOf('/', relative.Length) < 0)
            .Select(k => k[relative.Length..])
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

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

        if (_fetched.Remove(served, out bytes))
        {
            return bytes; // the caller keeps what it makes of it (a texture, a sound)
        }

        return _js.Invoke<byte[]?>("orakeFiles.read", _dataUrl(served).ToString())
            ?? throw new IOException($"Could not download {served}.");
    }

    /// <summary>
    /// Not ready only while a game file that exists hasn't been downloaded. A missing file is "ready" (reading it fails at
    /// once), and so is one whose download failed (reading it tries again).
    /// </summary>
    public bool IsReady(string path)
    {
        var key = Normalize(path);
        return Written(key) is not null
            || ServedPath(key) is not { } served
            || _preloaded.ContainsKey(served)
            || _fetched.ContainsKey(served)
            || _failed.Contains(served);
    }

    public void Fetch(string path)
    {
        if (ServedPath(Normalize(path)) is { } served && !_fetched.ContainsKey(served) && _fetching.Add(served))
        {
            _js.InvokeVoid("orakeFiles.fetch", _dataUrl(served).ToString(), served, _self);
        }
    }

    /// <summary>A background download finished; <paramref name="bytes"/> is null when it failed (a read then tries again).</summary>
    [JSInvokable]
    public void Fetched(string served, byte[]? bytes)
    {
        _fetching.Remove(served);
        if (bytes is not null)
        {
            _fetched[served] = bytes;
        }
        else
        {
            _failed.Add(served);
        }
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
        ServedPath(Normalize(path)) is { } served ? _dataUrl(served) : throw new FileNotFoundException($"No such file: {path}", path);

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
