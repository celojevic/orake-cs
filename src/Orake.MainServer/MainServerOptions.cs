namespace Orake.MainServer;

/// <summary>Bound from the <c>MainServer</c> section of appsettings.json (or env vars / command line).</summary>
public sealed class MainServerOptions
{
    public const string SectionName = "MainServer";

    /// <summary>
    /// The address to listen on: "0.0.0.0" (every network interface, the default, needed for players on other machines)
    /// or e.g. "127.0.0.1" for this machine only (tests and local development; Windows doesn't ask for a firewall rule).
    /// </summary>
    public string ListenAddress { get; set; } = "0.0.0.0";

    /// <summary>TCP port game servers connect to.</summary>
    public int Port { get; set; } = 7090;

    /// <summary>Number of game server connection slots.</summary>
    public int MaxGameServers { get; set; } = 4;

    /// <summary>Number of tracked online-player slots shared by all game servers.</summary>
    public int MaxPlayers { get; set; } = 320;

    /// <summary>How often each game server is asked to confirm its online players.</summary>
    public TimeSpan OnlineCheckInterval { get; set; } = TimeSpan.FromSeconds(15);

    /// <summary>Data folder; relative paths are resolved against the executable's folder.</summary>
    public string DataDirectory { get; set; } = "data";

    public StorageOptions Storage { get; set; } = new();

    public string GetDataDirectoryPath() =>
        Path.GetFullPath(DataDirectory, AppContext.BaseDirectory);
}

public sealed class StorageOptions
{
    /// <summary><c>LegacyFiles</c> (VB6-compatible .dat files) or <c>InMemory</c>.</summary>
    public string Provider { get; set; } = StorageProviders.LegacyFiles;

    public int RedeemCodeCapacity { get; set; } = 3000;
}

public static class StorageProviders
{
    public const string LegacyFiles = "LegacyFiles";
    public const string InMemory = "InMemory";
}
