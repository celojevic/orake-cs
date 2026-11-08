using Orake.Common.Game;

namespace Orake.Common.Storage;

/// <summary>Where each kind of game content is stored. Implemented per storage backend.</summary>
public interface IGameContentStores
{
    IContentStore<ItemDefinition> Items { get; }
    IContentStore<NpcDefinition> Npcs { get; }
    IContentStore<MapDefinition> Maps { get; }
    IContentStore<ShopDefinition> Shops { get; }
    IContentStore<SpellDefinition> Spells { get; }
    IContentStore<ResourceDefinition> Resources { get; }
    IContentStore<AnimationDefinition> Animations { get; }
    IContentStore<QuestDefinition> Quests { get; }
    IContentStore<RecipeDefinition> Recipes { get; }
    IContentStore<PetDefinition> Pets { get; }
    IContentStore<EventDefinition> Events { get; }

    /// <summary>1-based.</summary>
    Task<PlayerClass[]> LoadClassesAsync(CancellationToken cancellationToken = default);

    /// <summary>Names of event switches (1-based).</summary>
    Task<string[]> LoadSwitchNamesAsync(CancellationToken cancellationToken = default);

    /// <summary>Names of event variables (1-based).</summary>
    Task<string[]> LoadVariableNamesAsync(CancellationToken cancellationToken = default);

    /// <summary>Content revision numbers, indexed by <see cref="DataRevision"/> (1-based).</summary>
    Task<short[]> LoadDataRevisionsAsync(CancellationToken cancellationToken = default);

    Task SaveDataRevisionsAsync(short[] revisions, CancellationToken cancellationToken = default);
}
