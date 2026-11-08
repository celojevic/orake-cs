using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Orake.GameServer;

var builder = Host.CreateApplicationBuilder(args);

builder.Services
    .AddOptions<GameServerOptions>()
    .Bind(builder.Configuration.GetSection(GameServerOptions.SectionName))
    .Validate(o => o.Port is >= 0 and <= 65535, "Port must be 0-65535.")
    .Validate(o => o.MaxPlayers is >= 1 and <= Orake.Common.Game.GameConstants.MaxPlayers, "MaxPlayers must be 1-95.")
    .Validate(o => o.ServerNumber >= 1, "ServerNumber must be at least 1.")
    .ValidateOnStart();

builder.Services.AddGameServer();
builder.Services.AddHostedService<GameServerConsole>();

await builder.Build().RunAsync();
