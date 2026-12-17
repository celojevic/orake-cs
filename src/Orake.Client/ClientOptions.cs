namespace Orake.Client;

/// <summary>
/// Start-up settings, from the command line:
/// <c>--data &lt;Data Files folder&gt; --host 127.0.0.1 --port 8090 [--ws ws://127.0.0.1:8467/game | --playerio] --login name --password pass --character 1
/// --screenshot out.png --screenshot-after 3 --width 800 --height 600 --open-window inventory,character:2</c>.
/// </summary>
public sealed class ClientOptions
{
    /// <summary>The VB6 client's <c>Data Files</c> folder (graphics, sound, music, maps).</summary>
    public string DataDirectory { get; set; } = Path.Combine(AppContext.BaseDirectory, "Data Files");

    /// <summary>The game server (VB6 <c>GAME_IP1</c>/<c>PORT1</c>).</summary>
    public string Host { get; set; } = "localhost";

    public int Port { get; set; } = 8090;

    /// <summary>Connect to the game server's WebSocket endpoint at this URL instead of <see cref="Host"/>:<see cref="Port"/> (always set in the browser).</summary>
    public Uri? WebSocketUrl { get; set; }

    /// <summary>
    /// Play on the Player.IO world (<c>--playerio</c>) instead of <see cref="Host"/>:<see cref="Port"/>; the front end
    /// sets <see cref="Connector"/> for it.
    /// </summary>
    public bool PlayerIO { get; set; }

    /// <summary>Opens the connection to the game server when set (Player.IO); otherwise TCP or WebSocket is used.</summary>
    public Func<CancellationToken, Task<Orake.Common.Networking.IPacketTransport>>? Connector { get; set; }

    /// <summary>Log in with these right away (for testing).</summary>
    public string? Login { get; set; }

    public string? Password { get; set; }

    /// <summary>With an automatic login, enter the world with this character slot.</summary>
    public int? Character { get; set; }

    /// <summary>Save a screenshot here and exit (for testing without looking at the window).</summary>
    public string? Screenshot { get; set; }

    /// <summary>Seconds to wait before the screenshot (counted from entering the game when logging in automatically).</summary>
    public double ScreenshotAfter { get; set; } = 2;

    /// <summary>The logical screen size (VB6 default 800x600).</summary>
    public int Width { get; set; } = 800;

    public int Height { get; set; } = 600;

    /// <summary>
    /// <c>--width</c> or <c>--height</c> was given; otherwise the size saved by the options window
    /// (<see cref="Ui.GameOptions.Resolution"/>) is used.
    /// </summary>
    public bool SizeGiven { get; set; }

    /// <summary>
    /// Windows to open on entering the game, for screenshots (comma separated window names, a ":n" suffix turns a
    /// window's pages n times; see <see cref="Ui.Hud.OpenWindowByName"/>).
    /// </summary>
    public string? OpenWindows { get; set; }

    /// <summary>
    /// Keep the mouse at this window position instead of the real one (<c>--hover 400,300</c>), so screenshots can
    /// show hover-only things such as tooltips.
    /// </summary>
    public Microsoft.Xna.Framework.Point? Hover { get; set; }

    /// <summary>A script of mouse and keyboard input to play from entering the game (<c>--input file</c>, see <see cref="Input.InputScript"/>).</summary>
    public string? InputScript { get; set; }

    /// <summary>
    /// Run as the DevSuite (<c>--devsuite</c>, VB6 <c>DevSuite.exe</c>): the game with the Editors, Miscellaneous and
    /// Client tools menus. It runs at 1280x720 unless a size is given, as the editor forms are up to 1129x705.
    /// </summary>
    public bool DevSuite { get; set; }

    /// <summary>No sound or music at all (<c>--mute</c>), for automated test runs.</summary>
    public bool Mute { get; set; }

    /// <summary>Log the frame rate and frame time every 2 seconds (<c>--perf</c>).</summary>
    public bool Perf { get; set; }

    /// <summary>Log where the draw calls go every 5 seconds (<c>--profile-draws</c>; see <see cref="Graphics.DrawProfiler"/>).</summary>
    public bool ProfileDraws { get; set; }

    /// <summary>Don't wait for the display's refresh (<c>--no-vsync</c>), to see how fast the client can go.</summary>
    public bool NoVsync { get; set; }

    /// <param name="ignoreUnknown">
    /// Skip options this client doesn't know, with their value: for the browser client, whose options come from the
    /// page's query string, where the host may add its own (itch.io adds <c>?v=</c>).
    /// </param>
    public static ClientOptions Parse(string[] args, bool ignoreUnknown = false)
    {
        var options = new ClientOptions();
        for (var i = 0; i < args.Length; i++)
        {
            string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{args[i]} needs a value.");
            switch (args[i].ToLowerInvariant())
            {
                case "--data": options.DataDirectory = Next(); break;
                case "--host": options.Host = Next(); break;
                case "--port": options.Port = int.Parse(Next()); break;
                case "--ws": options.WebSocketUrl = new Uri(Next()); break;
                case "--playerio": options.PlayerIO = true; break;
                case "--login": options.Login = Next(); break;
                case "--password": options.Password = Next(); break;
                case "--character": options.Character = int.Parse(Next()); break;
                case "--screenshot": options.Screenshot = Next(); break;
                case "--screenshot-after": options.ScreenshotAfter = double.Parse(Next(), System.Globalization.CultureInfo.InvariantCulture); break;
                case "--width": options.Width = int.Parse(Next()); options.SizeGiven = true; break;
                case "--height": options.Height = int.Parse(Next()); options.SizeGiven = true; break;
                case "--open-window": options.OpenWindows = Next(); break;
                case "--perf": options.Perf = true; break;
                case "--profile-draws": options.ProfileDraws = true; break;
                case "--mute": options.Mute = true; break;
                case "--devsuite": options.DevSuite = true; break;
                case "--no-vsync": options.NoVsync = true; break;
                case "--input": options.InputScript = Next(); break;
                case "--hover":
                    var xy = Next().Split(',');
                    options.Hover = new Microsoft.Xna.Framework.Point(int.Parse(xy[0]), int.Parse(xy[1]));
                    break;
                default:
                    if (!ignoreUnknown)
                    {
                        throw new ArgumentException($"Unknown option {args[i]}.");
                    }

                    if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
                    {
                        i++;
                    }

                    break;
            }
        }

        if (options.DevSuite && !options.SizeGiven)
        {
            (options.Width, options.Height, options.SizeGiven) = (1280, 720, true);
        }

        return options;
    }
}
