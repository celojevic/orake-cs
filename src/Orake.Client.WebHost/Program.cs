using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;

// Serves the browser client (Orake.Client.Web) and a game's "Data Files" folder under /data, with the list of its
// files at /data/files.txt. The art isn't part of the app, so it comes from a local folder:
//   dotnet run --project src/Orake.Client.WebHost -- --data "<game folder>\Data Files" --urls http://localhost:5747
var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseStaticWebAssets(); // the client's files from its build output (dotnet run), not only when published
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

var app = builder.Build();
app.UseBlazorFrameworkFiles();
app.UseStaticFiles();
app.MapGet("/data/files.txt", () => Results.Text(manifest));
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
