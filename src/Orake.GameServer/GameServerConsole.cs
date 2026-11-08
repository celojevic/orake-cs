using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Orake.GameServer.Content;
using Orake.GameServer.Networking;

namespace Orake.GameServer;

/// <summary>Operator commands typed into the server console.</summary>
public sealed class GameServerConsole : BackgroundService
{
    private readonly GameLoop _loop;
    private readonly ClientSessions _sessions;
    private readonly ClientPacketRouter _router;
    private readonly MainServerLink _mainServer;
    private readonly GameContent _content;
    private readonly IHostApplicationLifetime _lifetime;
    private readonly GameServerOptions _options;

    public GameServerConsole(
        GameLoop loop,
        ClientSessions sessions,
        ClientPacketRouter router,
        MainServerLink mainServer,
        GameContent content,
        IHostApplicationLifetime lifetime,
        IOptions<GameServerOptions> options)
    {
        _loop = loop;
        _sessions = sessions;
        _router = router;
        _mainServer = mainServer;
        _content = content;
        _lifetime = lifetime;
        _options = options.Value;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        Console.WriteLine("Type 'help' for commands.");
        while (!stoppingToken.IsCancellationRequested)
        {
            var line = await Task.Run(Console.ReadLine, stoppingToken).WaitAsync(stoppingToken);
            if (line is null)
            {
                return;
            }

            switch (line.TrimStart('﻿').Trim().ToLowerInvariant())
            {
                case "":
                    break;
                case "status":
                    var status = await _loop.InvokeAsync(() =>
                        $"  Server #{_options.ServerNumber}: {_sessions.Count} connected, {_sessions.Playing.Count()} playing\n" +
                        $"  Main server: {(_mainServer.IsConnected ? $"connected (slot {_mainServer.ServerIndex}, ping {_mainServer.LastPingMs} ms)" : "not connected")}, " +
                        $"{_mainServer.Online.Count(p => !p.IsEmpty)} online network-wide\n" +
                        $"  Content: {_content.Summary()}\n" +
                        $"  Client packets ported: {_router.Handled.Count} of {Enum.GetValues<Orake.Common.Protocol.ClientPacket>().Length}");
                    Console.WriteLine(status);
                    break;
                case "quit":
                case "exit":
                    _lifetime.StopApplication();
                    break;
                default:
                    Console.WriteLine("  Commands: status, quit");
                    break;
            }
        }
    }
}
