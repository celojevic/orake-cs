using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Orake.Common.Auth;
using Orake.Common.Storage;
using Orake.GameServer.Content;
using Orake.GameServer.Features;
using Orake.GameServer.Networking;
using Orake.GameServer.World;
using Orake.Storage.LegacyFiles;

namespace Orake.GameServer;

public static class GameServerSetup
{
    /// <summary>
    /// Registers the game server. Hosted services start in this order: content, world, loop, feature handlers,
    /// client listener, main server link.
    /// </summary>
    public static IServiceCollection AddGameServer(this IServiceCollection services)
    {
        services.AddStorage();
        services.AddAuthentication();

        services.AddSingleton<GameContent>();
        services.AddSingleton<PendingSaves>();
        services.AddHostedService<PendingSavesDrain>(); // first, so it stops last
        services.AddHostedService<GameContentLoader>();
        services.AddSingleton<GameWorld>();
        services.AddHostedService<GameWorldLoader>();

        services.AddSingleton<GameLoop>();
        services.AddHostedService(sp => sp.GetRequiredService<GameLoop>());

        services.AddSingleton(sp => new ClientSessions(sp.GetRequiredService<IOptions<GameServerOptions>>().Value.MaxPlayers));
        services.AddSingleton<ClientPacketRouter>();
        services.AddSingleton<ClientListener>();
        services.AddSingleton<MainServerLink>();

        services.AddSingleton<PlayerStats>();
        services.AddSingleton<GamePackets>();
        services.AddSingleton<PlayerPersistence>();
        services.AddSingleton<Inventory>();
        services.AddTicker<MapItemService>();
        services.AddTicker<Progression>();
        services.AddSingleton<NpcService>();
        services.AddSingleton<Combat>();
        services.AddTicker<SpellService>();
        services.AddTicker<NpcAi>();
        services.AddTicker<PlayerTimers>();
        services.AddTicker<WorldClock>();

        // Game systems. Each registers its packet handlers at startup.
        services.AddFeature<WorldFeature>();
        services.AddFeature<AccountFeature>();
        services.AddFeature<ChatFeature>();
        services.AddFeature<ItemFeature>();
        services.AddFeature<CombatFeature>();
        services.AddFeature<SpellFeature>();
        services.AddFeature<ShopFeature>();
        services.AddFeature<BankFeature>();
        services.AddSingleton<PartyService>();
        services.AddSingleton<TradeService>();
        services.AddFeature<TradePartyFeature>();
        services.AddFeature<CustomScriptFeature>();
        services.AddSingleton<QuestService>();
        services.AddSingleton<EventService>();
        services.AddFeature<QuestFeature>();
        services.AddFeature<EventFeature>();
        services.AddTicker<PetService>();
        services.AddFeature<PetFeature>();
        services.AddFeature<CraftingFeature>();
        services.AddSingleton<GuildService>();
        services.AddTicker<MarketService>();
        services.AddFeature<GuildFeature>();
        services.AddFeature<SocialFeature>();
        services.AddFeature<MarketFeature>();
        services.AddFeature<GroupWarpFeature>();
        services.AddTicker<DeathmatchService>();
        services.AddTicker<PoisonWarsService>();
        services.AddTicker<AutoSaveService>();
        services.AddSingleton<InstancedMapService>();
        services.AddSingleton<HighscoreService>();
        services.AddFeature<MinigamesFeature>();
        services.AddFeature<MiscFeature>();
        services.AddTicker<WarnBotService>();
        services.AddFeature<AdminFeature>();
        services.AddFeature<ContentEditorFeature>();
        services.AddFeature<MapEventEditorFeature>();
        services.AddSingleton<Operator.LogSwitches>();
        services.ConfigureOptions<Operator.LogSwitchFilters>();
        services.AddTicker<Operator.ShutdownCountdown>();
        services.AddTicker<Operator.LoopStats>();
        services.AddFeature<Operator.OperatorFeature>();
        services.AddSingleton<Operator.ServerCommands>();
        services.AddHostedService<FeatureRegistrar>();

        services.AddHostedService(sp => sp.GetRequiredService<ClientListener>());
        services.AddSingleton<WebSocketListener>();
        services.AddHostedService(sp => sp.GetRequiredService<WebSocketListener>());
        services.AddHostedService(sp => sp.GetRequiredService<MainServerLink>());
        return services;
    }

    private static void AddFeature<T>(this IServiceCollection services) where T : class, IGameFeature
    {
        services.AddSingleton<T>();
        services.AddSingleton<IGameFeature>(sp => sp.GetRequiredService<T>());
    }

    /// <summary>A service with periodic logic run by the game loop.</summary>
    private static void AddTicker<T>(this IServiceCollection services) where T : class, IGameTicker
    {
        services.AddSingleton<T>();
        services.AddSingleton<IGameTicker>(sp => sp.GetRequiredService<T>());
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
        services.AddSingleton<CharacterNameHolds>();
        services.AddSingleton<IGuildStore, LegacyFileGuildStore>();
        services.AddSingleton<ISecurityList, LegacySecurityList>();
        services.AddSingleton<IMuteList, LegacyMuteList>();
        services.AddSingleton<IBanList, LegacyBanList>();
        services.AddSingleton<IMarketStore, LegacyMarketStore>();
        services.AddSingleton<IBossKillCounter, LegacyBossKillCounter>();
        services.AddSingleton<IGameContentStores, LegacyGameContentStores>();
        services.AddSingleton<IEventNameStore, LegacyEventNameStore>();
        services.AddSingleton<IHighscoreStore, LegacyHighscoreStore>();
        services.AddSingleton<ISavedPositionStore, LegacySavedPositionStore>();
        services.AddSingleton<IPlayerReportStore, LegacyPlayerReportStore>();
        services.AddSingleton<INewsStore, LegacyNewsStore>();
        services.AddSingleton<IBlockedIpList, LegacyBlockedIpList>();
    }

    /// <summary>
    /// The authenticator is chosen by <c>GameServer:AuthProvider</c>, independently of storage (e.g. PlayFab login
    /// with accounts still on disk). To add one, implement <see cref="IAuthenticator"/> and add a case here.
    /// </summary>
    private static void AddAuthentication(this IServiceCollection services)
    {
        services.AddSingleton<IAuthenticator>(sp =>
        {
            var options = sp.GetRequiredService<IOptions<GameServerOptions>>().Value;
            return options.AuthProvider switch
            {
                "LegacyFiles" => new LegacyAuthenticator(sp.GetRequiredService<IAccountStore>()),
                var unknown => throw new InvalidOperationException($"Unknown auth provider '{unknown}'."),
            };
        });
    }
}
