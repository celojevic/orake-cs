using System.Globalization;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Orake.Common.Game;
using Orake.GameServer.Networking;
using Orake.GameServer.World;

namespace Orake.GameServer.Operator;

/// <summary>
/// The VB6 "Shut Down" button (<c>isShuttingDown</c> + <c>HandleShutdown</c>, run once per second): warns players,
/// refuses logins, kicks everyone 5 seconds before the end, then saves and stops the server (<c>DestroyServer</c>).
/// </summary>
public sealed class ShutdownCountdown : IGameTicker
{
    /// <summary>VB6 always counted down from 30 seconds.</summary>
    public const int DefaultSeconds = 30;

    private const int KickAtSeconds = 5;

    private readonly GameWorld _world;
    private readonly GamePackets _packets;
    private readonly ClientSessions _sessions;
    private readonly ClientListener _clients;
    private readonly AutoSaveService _autoSave;
    private readonly MarketService _market;
    private readonly IHostApplicationLifetime _lifetime;
    private readonly ILogger<ShutdownCountdown> _logger;
    private int _countdown = DefaultSeconds;
    private long _nextSecond;
    private bool _stopping;

    public ShutdownCountdown(
        GameWorld world,
        GamePackets packets,
        ClientSessions sessions,
        ClientListener clients,
        AutoSaveService autoSave,
        MarketService market,
        IHostApplicationLifetime lifetime,
        ILogger<ShutdownCountdown> logger)
    {
        _world = world;
        _packets = packets;
        _sessions = sessions;
        _clients = clients;
        _autoSave = autoSave;
        _market = market;
        _lifetime = lifetime;
        _logger = logger;
    }

    /// <summary>Seconds until the server stops, or 0 when no shutdown is running.</summary>
    public int SecondsLeft { get; private set; }

    public bool IsRunning => _world.IsShuttingDown;

    /// <summary>Starts the countdown; the first warning goes out on the next tick.</summary>
    public void Start(int seconds = DefaultSeconds)
    {
        _countdown = seconds;
        SecondsLeft = seconds;
        _nextSecond = 0;
        _world.IsShuttingDown = true;
    }

    /// <summary>
    /// VB6 left its seconds counter where it was, so a later shutdown resumed from there without the first warning;
    /// the countdown starts over now.
    /// </summary>
    public void Cancel()
    {
        _world.IsShuttingDown = false;
        SecondsLeft = 0;
        _packets.GlobalMsg("Server shutdown canceled.", ChatColor.BrightBlue);
    }

    public void Tick(long now)
    {
        if (!_world.IsShuttingDown || _stopping || now < _nextSecond)
        {
            return;
        }

        _nextSecond = now + 1000;
        HandleShutdown();
    }

    private void HandleShutdown()
    {
        if (SecondsLeft <= 0)
        {
            _countdown = DefaultSeconds;
            SecondsLeft = DefaultSeconds;
        }

        var seconds = SecondsLeft;
        if (seconds == _countdown)
        {
            var warning = $"Attention, the server will shutdown and restart in {seconds} seconds! Please log out now!";
            _logger.LogInformation("{Warning}", warning);
            _packets.GlobalMsg(warning, ChatColor.BrightBlue);
        }
        else if (seconds is 25 or 20 or 15 or 10 or 5)
        {
            var color = seconds switch
            {
                10 => ChatColor.Yellow,
                5 => ChatColor.BrightRed,
                _ => ChatColor.BrightBlue,
            };
            _packets.GlobalMsg($"Time remaining for shutdown and restart: {seconds} seconds.", color);
        }

        // VB6 kicked at 5 seconds; a shorter countdown kicks on its first second.
        if (seconds == Math.Min(KickAtSeconds, _countdown))
        {
            MassKick();
        }

        SecondsLeft--;
        if (SecondsLeft <= 0)
        {
            _packets.GlobalMsg($"{DateTime.Now.ToString("h:mm:ss tt", CultureInfo.InvariantCulture)} Server Shutdown.", ChatColor.BrightRed);
            DestroyServer();
        }
    }

    /// <summary>VB6 <c>MassKick</c>.</summary>
    private void MassKick()
    {
        foreach (var session in _sessions.All.ToList())
        {
            _clients.AlertMsg(session, "The server has shut down!");
        }
    }

    /// <summary>VB6 <c>DestroyServer</c>: saves the market and everyone still online, then stops.</summary>
    private void DestroyServer()
    {
        _stopping = true;
        _logger.LogInformation("Shutting down");
        _market.Save();
        _autoSave.SaveAll();
        _lifetime.StopApplication();
    }
}
