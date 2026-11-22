namespace Orake.GameServer;

/// <summary>
/// Bound from the <c>GameServer</c> section of appsettings.json (or env vars / command line).
/// Replaces the VB6 <c>network.ini</c> and the static parts of <c>options.ini</c>.
/// </summary>
public sealed class GameServerOptions
{
    public const string SectionName = "GameServer";

    /// <summary>This server's number in the network (VB6 <c>Options.ServerNum</c>).</summary>
    public byte ServerNumber { get; set; } = 1;

    /// <summary>
    /// The address to listen on: "0.0.0.0" (every network interface, the default, needed for players on other machines)
    /// or e.g. "127.0.0.1" for this machine only (tests and local development; Windows doesn't ask for a firewall rule).
    /// </summary>
    public string ListenAddress { get; set; } = "0.0.0.0";

    /// <summary>TCP port game clients connect to (VB6 <c>ServerPort</c>).</summary>
    public int Port { get; set; } = 8090;

    public int MaxPlayers { get; set; } = Common.Game.GameConstants.MaxPlayers;

    /// <summary>Data folder; relative paths are resolved against the executable's folder.</summary>
    public string DataDirectory { get; set; } = "data";

    public MainServerLinkOptions MainServer { get; set; } = new();

    /// <summary>The WebSocket endpoint for browser clients (off unless enabled in appsettings.json).</summary>
    public WebSocketEndpointOptions WebSocket { get; set; } = new();

    public bool PvP { get; set; }

    /// <summary>While on, only <see cref="MaintenanceAllowedIps"/> may connect.</summary>
    public bool MaintenanceMode { get; set; }

    public string[] MaintenanceAllowedIps { get; set; } = [];

    public string Website { get; set; } = "http://www.Orake.Weebly.com/";

    public string Welcome { get; set; } = "Welcome to Orake.";

    public string StorageProvider { get; set; } = "LegacyFiles";

    /// <summary>Who checks passwords: <c>LegacyFiles</c> (password in the account file, as in VB6).</summary>
    public string AuthProvider { get; set; } = "LegacyFiles";

    /// <summary>
    /// Clients must report exactly this version (VB6 compared against its own App.Major/Minor/Revision).
    /// Below 2.1.0 the server leaves out packets that older clients don't know (MenuWornEquipment).
    /// </summary>
    public string RequiredClientVersion { get; set; } = "2.1.0";

    public string GetDataDirectoryPath() => Path.GetFullPath(DataDirectory, AppContext.BaseDirectory);
}

public sealed class MainServerLinkOptions
{
    public string Host { get; set; } = "localhost";

    public int Port { get; set; } = 7090;

    /// <summary>Delay before reconnecting after the link drops.</summary>
    public TimeSpan ReconnectDelay { get; set; } = TimeSpan.FromSeconds(5);

    public TimeSpan PingInterval { get; set; } = TimeSpan.FromSeconds(30);
}

public sealed class WebSocketEndpointOptions
{
    public bool Enabled { get; set; }

    /// <summary>HTTP port for the WebSocket endpoint; 0 picks a free one.</summary>
    public int Port { get; set; } = 8467;

    /// <summary>URL path clients connect to, e.g. <c>ws://host:8467/game</c>.</summary>
    public string Path { get; set; } = "/game";
}
