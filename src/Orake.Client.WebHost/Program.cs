using System.IO.Compression;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;

// Serves the browser client (Orake.Client.Web) and a game's "Data Files" folder under /data, with the list of its
// files at /data/files.txt and the small files the client reads all at start-up (the content cache and .ini files) in
// one zip at /data/preload.zip. The art isn't part of the app, so it comes from a local folder:
//   dotnet run --project src/Orake.Client.WebHost -- --data "<game folder>\Data Files" --urls http://localhost:5747
// With --app "<folder>", the client is served from that folder instead of the build output: the wwwroot of
// `dotnet publish src/Orake.Client.Web -c Release`, which is compiled ahead of time and several times faster.
var appFolder = Array.IndexOf(args, "--app") is var appIndex and >= 0 && appIndex + 1 < args.Length ? FindFolder(args[appIndex + 1]) : null;
var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = args, WebRootPath = appFolder });
if (appFolder is null)
{
    builder.WebHost.UseStaticWebAssets(); // the client's files from its build output (dotnet run)
}
else if (!File.Exists(Path.Combine(appFolder, "index.html")))
{
    Console.Error.WriteLine($"--app: no index.html in {appFolder} (pass the published wwwroot folder).");
    return 2;
}

var data = builder.Configuration["data"];
if (string.IsNullOrWhiteSpace(data) || !Directory.Exists(data))
{
    Console.Error.WriteLine("Pass the game's Data Files folder with --data \"<folder>\".");
    return 2;
}

data = Path.GetFullPath(data);
var manifest = string.Join('\n', Directory
    .EnumerateFiles(data, "*", SearchOption.AllDirectories)
    .Select(file => Path.GetRelativePath(data, file).Replace('\\', '/'))
    .Order(StringComparer.OrdinalIgnoreCase));

// The client reads every cached item, NPC, quest... record when it starts: thousands of files of a few KB each.
var preload = new Lazy<byte[]>(() =>
{
    using var buffer = new MemoryStream();
    using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
    {
        foreach (var relative in manifest.Split('\n'))
        {
            if (relative.StartsWith("cache/", StringComparison.OrdinalIgnoreCase) || (!relative.Contains('/') && relative.EndsWith(".ini", StringComparison.OrdinalIgnoreCase)))
            {
                zip.CreateEntryFromFile(Path.Combine(data, relative), relative, CompressionLevel.Fastest);
            }
        }
    }

    return buffer.ToArray();
});

var app = builder.Build();
app.UseBlazorFrameworkFiles();
app.UseStaticFiles();
app.MapGet("/data/files.txt", () => Results.Text(manifest));
app.MapGet("/data/preload.zip", () => Results.Bytes(preload.Value, "application/zip"));
var types = new FileExtensionContentTypeProvider();
types.Mappings[".ogg"] = "audio/ogg";
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(data),
    RequestPath = "/data",
    ContentTypeProvider = types,
    ServeUnknownFileTypes = true,
    DefaultContentType = "application/octet-stream",
});
app.MapFallbackToFile("index.html");
app.Logger.LogInformation("Serving {Count} game files from {Folder}", manifest.Count(c => c == '\n') + 1, data);
app.Run();
return 0;

// `dotnet run --project` starts in the project's folder, so a relative path given from the repository root (the
// README's out/web/wwwroot) is also looked for in the folders above.
static string FindFolder(string path)
{
    if (Path.IsPathRooted(path))
    {
        return path;
    }

    for (var folder = new DirectoryInfo(Environment.CurrentDirectory); folder is not null; folder = folder.Parent)
    {
        var candidate = Path.Combine(folder.FullName, path);
        if (File.Exists(Path.Combine(candidate, "index.html")))
        {
            return candidate;
        }
    }

    return Path.GetFullPath(path);
}
