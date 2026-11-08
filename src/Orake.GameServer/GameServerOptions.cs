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

    /// <summary>TCP port game clients connect to (VB6 <c>ServerPort</c>).</summary>
    public int Port { get; set; } = 8090;

    public int MaxPlayers { get; set; } = Common.Game.GameConstants.MaxPlayers;

    /// <summary>Data folder; relative paths are resolved against the executable's folder.</summary>
    public string DataDirectory { get; set; } = "data";

    public MainServerLinkOptions MainServer { get; set; } = new();

    public bool PvP { get; set; }

    /// <summary>While on, only <see cref="MaintenanceAllowedIps"/> may connect.</summary>
    public bool MaintenanceMode { get; set; }

    public string[] MaintenanceAllowedIps { get; set; } = [];

    public string Website { get; set; } = "http://www.Orake.Weebly.com/";

    public string Welcome { get; set; } = "Welcome to Orake.";

    public string StorageProvider { get; set; } = "LegacyFiles";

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
