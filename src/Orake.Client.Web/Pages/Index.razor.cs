using System.IO.Compression;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using Orake.Client.Platform;
using Orake.Client.Ui;

namespace Orake.Client.Web.Pages;

/// <summary>
/// Runs the game in the page's canvas. The page loads the list of game files first, then the browser's animation
/// frames drive the game loop (<see cref="TickDotNet"/>, KNI's Blazor pattern).
/// <para>
/// Options come from the query string, named like the desktop command line without the dashes:
/// <c>?login=name&amp;password=pass&amp;character=1&amp;ws=ws://host:8467/game</c>. Without <c>ws</c>, the client
/// connects to port 8467 on the host that served the page. The page can set options of its own the same way, in its
/// <c>orake-options</c> meta tag (the itch.io package sets <c>playerio</c>).
/// </para>
/// </summary>
public partial class Index
{
    /// <summary>Where the game files appear in the client's paths; a host serves them under <c>data/</c>.</summary>
    private const string DataDirectory = "/data";

    private ClientOptions? _options;
    private OrakeGame? _game;
    private string? _error;

    [Inject]
    private IJSRuntime Js { get; set; } = null!;

    [Inject]
    private HttpClient Http { get; set; } = null!;

    [Inject]
    private NavigationManager Navigation { get; set; } = null!;

    protected override async Task OnInitializedAsync()
    {
        try
        {
            var js = (IJSInProcessRuntime)Js;
            var defaults = QueryArguments(js.Invoke<string>("orakeDefaultOptions"));
            var options = ClientOptions.Parse([.. defaults, .. QueryArguments(new Uri(Navigation.Uri).Query)], ignoreUnknown: true);
            options.DataDirectory = DataDirectory;

            // The game files come from the host that served the page, or with ?playerio from Player.IO's GameFS.
            Func<string, Uri> dataUrl;
            if (options.PlayerIO)
            {
                await PlayerIOConnector.LoginAsync(Js);
                var playerIO = new PlayerIOConnector(js);
                options.Connector = playerIO.ConnectAsync;
                dataUrl = playerIO.DataUrl;
            }
            else
            {
                var data = new Uri(new Uri(Navigation.BaseUri), "data/");
                dataUrl = relative => new Uri(data, string.Join('/', relative.Split('/').Select(Uri.EscapeDataString)));
                options.WebSocketUrl ??= DefaultWebSocketUrl(new Uri(Navigation.BaseUri));
            }

            var manifest = await Http.GetStringAsync(dataUrl("files.txt"));
            var files = new WebFiles(js, dataUrl, DataDirectory, manifest);
            using (var zip = new ZipArchive(new MemoryStream(await Http.GetByteArrayAsync(dataUrl("preload.zip")))))
            {
                foreach (var entry in zip.Entries)
                {
                    using var stream = entry.Open();
                    var bytes = new byte[entry.Length];
                    stream.ReadExactly(bytes);
                    files.Preload(entry.FullName, bytes);
                }
            }

            ClientPlatform.Files = files;
            ClientPlatform.OpenUrl = url => js.InvokeVoid("open", url, "_blank");
            if (!options.SizeGiven)
            {
                (options.Width, options.Height) = GameOptions.ResolutionSize(GameOptions.LoadOrCreate(GameOptions.DefaultPath).Resolution);
            }

            _options = options;
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidDataException or ArgumentException or FormatException or JSException)
        {
            _error = $"Could not start the game: {ex.Message}";
        }
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender)
        {
            await Js.InvokeVoidAsync("initRenderJS", DotNetObjectReference.Create(this));
        }
    }

    [JSInvokable]
    public void TickDotNet()
    {
        if (_options is null)
        {
            return;
        }

        if (_game is null)
        {
            _game = new OrakeGame(_options);
            _game.Run();
            StateHasChanged(); // hides "Loading..."

            // KNI fits the canvas to the window only when the window resizes; it may have (e.g. gone fullscreen)
            // while the game was loading.
            ((IJSInProcessRuntime)Js).InvokeVoid("orakeFitCanvas");
        }

        _game.Tick();
    }

    /// <summary><c>?login=a&amp;character=1</c> as <c>--login a --character 1</c>.</summary>
    private static string[] QueryArguments(string query)
    {
        var args = new List<string>();
        foreach (var pair in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var equals = pair.IndexOf('=');
            var key = Uri.UnescapeDataString(equals < 0 ? pair : pair[..equals]);
            args.Add("--" + key);
            if (equals >= 0)
            {
                args.Add(Uri.UnescapeDataString(pair[(equals + 1)..].Replace('+', ' ')));
            }
        }

        return [.. args];
    }

    private static Uri DefaultWebSocketUrl(Uri page) =>
        new($"{(page.Scheme == "https" ? "wss" : "ws")}://{page.Host}:8467/game");
}
