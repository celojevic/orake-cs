using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Orake.Common.Storage;
using Orake.GameServer.Content;
using Orake.GameServer.Networking;
using Orake.Storage.LegacyFiles;

namespace Orake.GameServer;

public static class GameServerSetup
{
    /// <summary>Registers the game server. Hosted services start in this order: content, loop, clients, main link.</summary>
    public static IServiceCollection AddGameServer(this IServiceCollection services)
    {
        services.AddStorage();

        services.AddSingleton<GameContent>();
        services.AddHostedService<GameContentLoader>();

        services.AddSingleton<GameLoop>();
        services.AddHostedService(sp => sp.GetRequiredService<GameLoop>());

        services.AddSingleton(sp => new ClientSessions(sp.GetRequiredService<IOptions<GameServerOptions>>().Value.MaxPlayers));
        services.AddSingleton<ClientPacketRouter>();
        services.AddSingleton<ClientListener>();
        services.AddHostedService(sp => sp.GetRequiredService<ClientListener>());

        services.AddSingleton<MainServerLink>();
        services.AddHostedService(sp => sp.GetRequiredService<MainServerLink>());
        return services;
    }

    /// <summary>
    /// Storage is chosen by <c>GameServer:StorageProvider</c>. To add a backend (e.g. PlayFab), implement the
    /// interfaces in <c>Orake.Common.Storage</c> in its own project and add a case here.
    /// </summary>
    private static void AddStorage(this IServiceCollection services)
    {
        services.AddSingleton(sp =>
        {
            var options = sp.GetRequiredService<IOptions<GameServerOptions>>().Value;
            return options.StorageProvider switch
            {
                "LegacyFiles" => new LegacyFileLayout(options.GetDataDirectoryPath()),
                var unknown => throw new InvalidOperationException($"Unknown storage provider '{unknown}'."),
            };
        });
        services.AddSingleton<IAccountStore, LegacyFileAccountStore>();
        services.AddSingleton<ICharacterNameRegistry, LegacyCharacterNameRegistry>();
        services.AddSingleton<IGuildStore, LegacyFileGuildStore>();
        services.AddSingleton<ISecurityList, LegacySecurityList>();
        services.AddSingleton<IGameContentStores, LegacyGameContentStores>();
    }
}
