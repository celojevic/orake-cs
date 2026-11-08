using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Orake.Common.Storage;
using Orake.MainServer;
using Orake.MainServer.Admin;
using Orake.Storage.LegacyFiles;

var builder = Host.CreateApplicationBuilder(args);

builder.Services
    .AddOptions<MainServerOptions>()
    .Bind(builder.Configuration.GetSection(MainServerOptions.SectionName))
    .Validate(o => o.Port is >= 0 and <= 65535, "Port must be 0-65535.")
    .Validate(o => o.MaxGameServers is >= 1 and <= short.MaxValue, "MaxGameServers must be at least 1.")
    .Validate(o => o.MaxPlayers >= 1, "MaxPlayers must be at least 1.")
    .Validate(o => o.OnlineCheckInterval > TimeSpan.Zero, "OnlineCheckInterval must be positive.")
    .ValidateOnStart();

// Storage is chosen by configuration (MainServer:Storage:Provider). To add a backend such as PlayFab,
// implement IRedeemCodeStore and add a case here.
builder.Services.AddSingleton<IRedeemCodeStore>(services =>
{
    var options = services.GetRequiredService<IOptions<MainServerOptions>>().Value;
    var capacity = options.Storage.RedeemCodeCapacity;
    return options.Storage.Provider switch
    {
        StorageProviders.LegacyFiles => new LegacyFileRedeemCodeStore(options.GetDataDirectoryPath(), capacity),
        StorageProviders.InMemory => new InMemoryRedeemCodeStore(capacity),
        var unknown => throw new InvalidOperationException($"Unknown storage provider '{unknown}'."),
    };
});

builder.Services.AddSingleton<MainServerHub>();
builder.Services.AddHostedService(services => services.GetRequiredService<MainServerHub>());
builder.Services.AddHostedService<AdminConsole>();

await builder.Build().RunAsync();
