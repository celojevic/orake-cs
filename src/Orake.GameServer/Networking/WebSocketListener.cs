using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Orake.Common.Networking;

namespace Orake.GameServer.Networking;

/// <summary>
/// Accepts browser clients over WebSocket (browsers can't open raw TCP sockets). Each connection is handed to
/// <see cref="ClientListener"/>, so it gets the same connect rules, packet limits and handlers as a TCP client;
/// the packets themselves are the same bytes (see <see cref="WebSocketTransport"/>).
/// </summary>
/// <remarks>
/// Plain <c>ws://</c> only. A page served over HTTPS must use <c>wss://</c>, which means putting a reverse proxy
/// (Caddy, nginx) in front of this port. Behind a proxy, every client appears to come from the proxy's address.
/// </remarks>
public sealed class WebSocketListener : BackgroundService
{
    private readonly WebSocketEndpointOptions _options;
    private readonly string _listenAddress;
    private readonly GameLoop _loop;
    private readonly ClientListener _clients;
    private readonly ILogger<WebSocketListener> _logger;
    private readonly TaskCompletionSource<int> _listening = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public WebSocketListener(
        IOptions<GameServerOptions> options,
        GameLoop loop,
        ClientListener clients,
        ILogger<WebSocketListener> logger)
    {
        _options = options.Value.WebSocket;
        _listenAddress = options.Value.ListenAddress;
        _loop = loop;
        _clients = clients;
        _logger = logger;
    }

    /// <summary>The port actually listened on (useful when the configured port is 0).</summary>
    public Task<int> ListeningPort => _listening.Task;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled)
        {
            _listening.TrySetCanceled(CancellationToken.None);
            return;
        }

        await _loop.Started.WaitAsync(stoppingToken);

        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory });
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(kestrel => kestrel.Listen(IPAddress.Parse(_listenAddress), _options.Port));
        await using var app = builder.Build();
        app.UseWebSockets(new Microsoft.AspNetCore.Builder.WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(30) });
        app.Map(_options.Path, context => HandleAsync(context, stoppingToken));

        try
        {
            await app.StartAsync(stoppingToken);
        }
        catch (Exception ex)
        {
            _listening.TrySetException(ex);
            throw;
        }

        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        var port = new Uri(address).Port;
        _listening.TrySetResult(port);
        _logger.LogInformation("Listening for browser clients on ws://{Address}:{Port}{Path}", _listenAddress, port, _options.Path);

        try
        {
            await Task.Delay(Timeout.Infinite, stoppingToken);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await app.StopAsync(timeout.Token);
        }
    }

    private async Task HandleAsync(HttpContext context, CancellationToken stoppingToken)
    {
        if (!context.WebSockets.IsWebSocketRequest)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        var socket = await context.WebSockets.AcceptWebSocketAsync();
        var ip = context.Connection.RemoteIpAddress is { IsIPv4MappedToIPv6: true } mapped
            ? mapped.MapToIPv4()
            : context.Connection.RemoteIpAddress;
        var ipText = ip?.ToString() ?? "unknown";
        var transport = new WebSocketTransport(socket, $"{ipText}:{context.Connection.RemotePort} (ws)", ipText);
        _clients.Accept(transport, stoppingToken);

        // Kestrel owns the socket only while this request runs, so stay here until the connection is closed.
        await transport.Completion;
    }
}
