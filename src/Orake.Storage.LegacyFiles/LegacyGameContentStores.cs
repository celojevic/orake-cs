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

    public async Task<PlayerClass[]> LoadClassesAsync(CancellationToken cancellationToken = default) =>
        PlayerClass.LoadAll(await _layout.ReadIniAsync(_layout.Combine("classes.ini"), cancellationToken));

    public Task<string[]> LoadSwitchNamesAsync(CancellationToken cancellationToken = default) =>
        LoadNamesAsync("switches.ini", "Switches", "Switch", MaxEventSwitches, cancellationToken);

    public Task<string[]> LoadVariableNamesAsync(CancellationToken cancellationToken = default) =>
        LoadNamesAsync("variables.ini", "Variables", "Variable", MaxEventVariables, cancellationToken);

    private static (DataRevision Kind, string Key)[] RevisionKeys =>
    [
        (DataRevision.Item, "Item"), (DataRevision.Npc, "Npc"), (DataRevision.Shop, "Shop"),
        (DataRevision.Spell, "Spell"), (DataRevision.Resource, "Resource"), (DataRevision.Animation, "Animation"),
        (DataRevision.Quest, "Quest"), (DataRevision.Recipe, "Recipe"), (DataRevision.Pet, "Pet"),
    ];

    /// <summary><c>data_revision.ini</c>; a missing file means every revision is 1 (as VB6 created it).</summary>
    public async Task<short[]> LoadDataRevisionsAsync(CancellationToken cancellationToken = default)
    {
        var path = _layout.Combine("data_revision.ini");
        var revisions = new short[RevisionKeys.Length + 1];
        var exists = _layout.Files.Exists(path);
        var ini = await _layout.ReadIniAsync(path, cancellationToken);
        foreach (var (kind, key) in RevisionKeys)
        {
            revisions[(int)kind] = exists ? (short)VbConvert.ValInt(ini.Get("Revision", key)) : (short)1;
        }

        return revisions;
    }

    public async Task SaveDataRevisionsAsync(short[] revisions, CancellationToken cancellationToken = default)
    {
        var path = _layout.Combine("data_revision.ini");
        var ini = await _layout.ReadIniAsync(path, cancellationToken);
        foreach (var (kind, key) in RevisionKeys)
        {
            ini.Set("Revision", key, revisions[(int)kind].ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        await _layout.WriteIniAsync(path, ini, cancellationToken);
    }

    private async Task<string[]> LoadNamesAsync(string file, string section, string keyPrefix, int count, CancellationToken cancellationToken)
    {
        var ini = await _layout.ReadIniAsync(_layout.Combine(file), cancellationToken);
        var names = new string[count + 1];
        names[0] = string.Empty;
        for (var i = 1; i <= count; i++)
        {
            names[i] = ini.Get(section, $"{keyPrefix}{i}Name");
        }

        return names;
    }

    private LegacyFileContentStore<T> Store<T>(int capacity, string folder, string filePrefix) where T : class, IVb6Record, new() =>
        new(_layout.Files, capacity, index => _layout.Combine(folder, $"{filePrefix}{index}.dat"));
}
