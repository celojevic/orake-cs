using static Orake.Common.Game.GameConstants;
using Orake.Common.Game;
using Orake.Common.Persistence;
using Orake.Common.Storage;

namespace Orake.Storage.LegacyFiles;

/// <summary>
/// Game content in the VB6 data folder layout (<c>items/Item1.dat</c>, <c>maps/map1.dat</c>, <c>classes.ini</c>...).
/// File names follow the VB6 load routines; Windows paths are case-insensitive, so existing folders work as-is.
/// </summary>
public sealed class LegacyGameContentStores : IGameContentStores
{
    private readonly LegacyFileLayout _layout;

    public LegacyGameContentStores(LegacyFileLayout layout)
    {
        _layout = layout;
        Items = Store<ItemDefinition>(MaxItems, "Items", "Item");
        Npcs = Store<NpcDefinition>(MaxNpcs, "npcs", "npc");
        Maps = Store<MapDefinition>(MaxMaps, "maps", "map");
        Shops = Store<ShopDefinition>(MaxShops, "shops", "shop");
        Spells = Store<SpellDefinition>(MaxSpells, "spells", "spells");
        Resources = Store<ResourceDefinition>(MaxResources, "resources", "resource");
        Animations = Store<AnimationDefinition>(MaxAnimations, "animations", "animation");
        Quests = Store<QuestDefinition>(MaxQuests, "quests", "quest");
        Recipes = Store<RecipeDefinition>(MaxRecipes, "Recipes", "recipe");
        Pets = Store<PetDefinition>(MaxPets, "pets", "pet");
        Events = Store<EventDefinition>(MaxEvents, "events", "event");
    }

    public IContentStore<ItemDefinition> Items { get; }
    public IContentStore<NpcDefinition> Npcs { get; }
    public IContentStore<MapDefinition> Maps { get; }
    public IContentStore<ShopDefinition> Shops { get; }
    public IContentStore<SpellDefinition> Spells { get; }
    public IContentStore<ResourceDefinition> Resources { get; }
    public IContentStore<AnimationDefinition> Animations { get; }
    public IContentStore<QuestDefinition> Quests { get; }
    public IContentStore<RecipeDefinition> Recipes { get; }
    public IContentStore<PetDefinition> Pets { get; }
    public IContentStore<EventDefinition> Events { get; }

    public Task<PlayerClass[]> LoadClassesAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(PlayerClass.LoadAll(IniFile.Load(_layout.Combine("classes.ini"))));

    public Task<string[]> LoadSwitchNamesAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(LoadNames("switches.ini", "Switches", "Switch", MaxEventSwitches));

    public Task<string[]> LoadVariableNamesAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(LoadNames("variables.ini", "Variables", "Variable", MaxEventVariables));

    private string[] LoadNames(string file, string section, string keyPrefix, int count)
    {
        var ini = IniFile.Load(_layout.Combine(file));
        var names = new string[count + 1];
        names[0] = string.Empty;
        for (var i = 1; i <= count; i++)
        {
            names[i] = ini.Get(section, $"{keyPrefix}{i}Name");
        }

        return names;
    }

    private LegacyFileContentStore<T> Store<T>(int capacity, string folder, string filePrefix) where T : class, IVb6Record, new() =>
        new(capacity, index => _layout.Combine(folder, $"{filePrefix}{index}.dat"));
}
