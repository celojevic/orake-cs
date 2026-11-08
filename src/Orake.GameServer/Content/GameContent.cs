using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Orake.Common.Game;
using Orake.Common.Storage;

namespace Orake.GameServer.Content;

/// <summary>All game content (items, NPCs, maps...). Arrays are 1-based. Filled once at startup.</summary>
public sealed class GameContent
{
    public ItemDefinition[] Items { get; private set; } = [];
    public NpcDefinition[] Npcs { get; private set; } = [];
    public MapDefinition[] Maps { get; private set; } = [];
    public ShopDefinition[] Shops { get; private set; } = [];
    public SpellDefinition[] Spells { get; private set; } = [];
    public ResourceDefinition[] Resources { get; private set; } = [];
    public AnimationDefinition[] Animations { get; private set; } = [];
    public QuestDefinition[] Quests { get; private set; } = [];
    public RecipeDefinition[] Recipes { get; private set; } = [];
    public PetDefinition[] Pets { get; private set; } = [];
    public EventDefinition[] Events { get; private set; } = [];
    public PlayerClass[] Classes { get; private set; } = [];
    public string[] SwitchNames { get; private set; } = [];
    public string[] VariableNames { get; private set; } = [];

    public async Task LoadAsync(IGameContentStores stores, CancellationToken cancellationToken)
    {
        var items = stores.Items.LoadAllAsync(cancellationToken);
        var npcs = stores.Npcs.LoadAllAsync(cancellationToken);
        var maps = stores.Maps.LoadAllAsync(cancellationToken);
        var shops = stores.Shops.LoadAllAsync(cancellationToken);
        var spells = stores.Spells.LoadAllAsync(cancellationToken);
        var resources = stores.Resources.LoadAllAsync(cancellationToken);
        var animations = stores.Animations.LoadAllAsync(cancellationToken);
        var quests = stores.Quests.LoadAllAsync(cancellationToken);
        var recipes = stores.Recipes.LoadAllAsync(cancellationToken);
        var pets = stores.Pets.LoadAllAsync(cancellationToken);
        var events = stores.Events.LoadAllAsync(cancellationToken);

        Items = await items;
        Npcs = await npcs;
        Maps = await maps;
        Shops = await shops;
        Spells = await spells;
        Resources = await resources;
        Animations = await animations;
        Quests = await quests;
        Recipes = await recipes;
        Pets = await pets;
        Events = await events;
        Classes = await stores.LoadClassesAsync(cancellationToken);
        SwitchNames = await stores.LoadSwitchNamesAsync(cancellationToken);
        VariableNames = await stores.LoadVariableNamesAsync(cancellationToken);
    }

    public string Summary() =>
        $"{Count(Items, i => i.Name)} items, {Count(Npcs, n => n.Name)} NPCs, {Count(Maps, m => m.Name)} maps, " +
        $"{Count(Spells, s => s.Name)} spells, {Count(Shops, s => s.Name)} shops, {Count(Quests, q => q.Name)} quests, " +
        $"{Classes.Count(c => c.Name.Length > 0)} classes";

    private static int Count<T>(T[] entries, Func<T, string> name) =>
        entries.Skip(1).Count(e => name(e).Trim(' ', '\0').Length > 0);
}

/// <summary>Loads content before anything else starts (hosted services start in registration order).</summary>
public sealed class GameContentLoader : IHostedService
{
    private readonly GameContent _content;
    private readonly IGameContentStores _stores;
    private readonly ILogger<GameContentLoader> _logger;

    public GameContentLoader(GameContent content, IGameContentStores stores, ILogger<GameContentLoader> logger)
    {
        _content = content;
        _stores = stores;
        _logger = logger;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var started = Environment.TickCount64;
        await _content.LoadAsync(_stores, cancellationToken);
        _logger.LogInformation("Loaded game content in {Elapsed} ms: {Summary}", Environment.TickCount64 - started, _content.Summary());
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
