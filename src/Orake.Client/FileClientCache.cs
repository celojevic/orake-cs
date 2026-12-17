using System.Globalization;
using Orake.Client.Core.State;
using Orake.Common.Game;
using Orake.Common.Persistence;
using Orake.Common.Text;
using Orake.Client.Platform;

namespace Orake.Client;

/// <summary>
/// The client's disk cache, laid out like the VB6 client's (<c>modDatabase</c>) so an existing <c>Data Files</c> folder
/// keeps working and vice versa:
/// <list type="bullet">
/// <item>maps: <c>maps\mapN.map</c>, written field by field as VB6 <c>SaveMap</c>/<c>LoadMap</c> did (the same format as
/// <see cref="MapDefinition"/>'s <see cref="Vb6Binary"/> layout);</item>
/// <item>data revisions: <c>data_revision.ini</c>, section <c>[Revision]</c>, keys Item, Npc, Shop, Spell, Resource,
/// Animation, Quest, Recipe, Pet (VB6 <c>LoadDataRevision</c>/<c>SaveDataRevision</c>);</item>
/// <item>content records: <c>cache\items\itemN.dat</c>, <c>cache\npcs\npcN.dat</c>, ... (VB6 <c>SaveItem</c>,
/// <c>SaveNpc</c>, ...). VB6 wrote them with <c>Put</c> (the file layout), while the core hands over the raw memory
/// layout the server sent, so each record is converted between the two on the way in and out.</item>
/// </list>
/// Unreadable files count as missing (VB6 used <c>On Error Resume Next</c>).
/// </summary>
public sealed class FileClientCache : IClientCache, IClientContentCache
{
    private static readonly Dictionary<DataRevision, string> RevisionKeys = new()
    {
        [DataRevision.Item] = "Item",
        [DataRevision.Npc] = "Npc",
        [DataRevision.Shop] = "Shop",
        [DataRevision.Spell] = "Spell",
        [DataRevision.Resource] = "Resource",
        [DataRevision.Animation] = "Animation",
        [DataRevision.Quest] = "Quest",
        [DataRevision.Recipe] = "Recipe",
        [DataRevision.Pet] = "Pet",
    };

    private static readonly Dictionary<DataRevision, ContentKind> Kinds = new()
    {
        [DataRevision.Item] = ContentKind.Of<ItemDefinition>("items", "item"),
        [DataRevision.Npc] = ContentKind.Of<NpcDefinition>("npcs", "npc"),
        [DataRevision.Shop] = ContentKind.Of<ShopDefinition>("shops", "shop"),
        [DataRevision.Spell] = ContentKind.Of<SpellDefinition>("spells", "spell"),
        [DataRevision.Resource] = ContentKind.Of<ResourceDefinition>("resources", "resource"),
        [DataRevision.Animation] = ContentKind.Of<AnimationDefinition>("animations", "animation"),
        [DataRevision.Quest] = ContentKind.Of<QuestDefinition>("quests", "quest"),
        [DataRevision.Recipe] = ContentKind.FileLayout("recipes", "recipe"),
        [DataRevision.Pet] = ContentKind.Of<PetDefinition>("pets", "pet"),
    };

    private readonly string _dataDirectory;
    private readonly Action<string> _log;

    /// <param name="dataDirectory">The client's <c>Data Files</c> folder.</param>
    public FileClientCache(string dataDirectory, Action<string>? log = null)
    {
        _dataDirectory = dataDirectory;
        _log = log ?? (_ => { });
    }

    /// <summary>VB6 <c>App.Path & MAP_PATH & "map" & MapNum & MAP_EXT</c>.</summary>
    public string MapPath(int mapNumber) => Path.Combine(_dataDirectory, "maps", $"map{mapNumber}.map");

    public string RevisionPath => Path.Combine(_dataDirectory, "data_revision.ini");

    public string ContentPath(DataRevision kind, int index)
    {
        var info = Kinds[kind];
        return Path.Combine(_dataDirectory, "cache", info.Folder, $"{info.Prefix}{index}.dat");
    }

    /// <summary>VB6 <c>LoadMap</c>.</summary>
    public bool TryLoadMap(int mapNumber, out MapDefinition map)
    {
        map = null!;
        var path = MapPath(mapNumber);
        if (!ClientPlatform.Files.Exists(path))
        {
            return false;
        }

        try
        {
            map = Vb6Binary.Read<MapDefinition>(ClientPlatform.Files.ReadAllBytes(path));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or IndexOutOfRangeException or EndOfStreamException)
        {
            _log($"Ignoring unreadable cached map {mapNumber}: {ex.Message}");
            return false;
        }
    }

    /// <summary>VB6 <c>SaveMap</c>.</summary>
    public void SaveMap(int mapNumber, MapDefinition map) => Write(MapPath(mapNumber), Vb6Binary.Write(map));

    /// <summary>VB6 <c>LoadDataRevision</c>: a missing file means everything must be downloaded (-1).</summary>
    public short[] LoadDataRevisions()
    {
        var revisions = ClientState.NewDataRevisions();
        if (!ClientPlatform.Files.Exists(RevisionPath))
        {
            return revisions;
        }

        try
        {
            var ini = IniFile.Parse(VbString.Ansi.GetString(ClientPlatform.Files.ReadAllBytes(RevisionPath)));
            foreach (var (kind, key) in RevisionKeys)
            {
                revisions[(int)kind] = (short)Math.Clamp(VbConvert.ValInt(ini.Get("Revision", key)), short.MinValue, short.MaxValue);
            }
        }
        catch (IOException ex)
        {
            _log($"Could not read {RevisionPath}: {ex.Message}");
        }

        return revisions;
    }

    /// <summary>VB6 <c>SaveDataRevision</c> (VB6 <c>Str()</c> put a space before positive numbers; <c>Val</c> reads both).</summary>
    public void SaveDataRevisions(short[] revisions)
    {
        try
        {
            var ini = ClientPlatform.Files.Exists(RevisionPath) ? IniFile.Parse(VbString.Ansi.GetString(ClientPlatform.Files.ReadAllBytes(RevisionPath))) : new IniFile();
            foreach (var (kind, key) in RevisionKeys)
            {
                var value = (int)kind < revisions.Length ? revisions[(int)kind] : (short)-1;
                ini.Set("Revision", key, value.ToString(CultureInfo.InvariantCulture));
            }

            ClientPlatform.Files.WriteAllBytes(RevisionPath, VbString.Ansi.GetBytes(ini.ToText()));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log($"Could not save {RevisionPath}: {ex.Message}");
        }
    }

    /// <summary>VB6 <c>LoadItems</c>, <c>LoadNpcs</c>, ... for one record, converted to the memory layout.</summary>
    public bool TryLoadContent(DataRevision kind, int index, out byte[] data)
    {
        data = [];
        if (!Kinds.TryGetValue(kind, out var info))
        {
            return false;
        }

        var path = ContentPath(kind, index);
        if (!ClientPlatform.Files.Exists(path))
        {
            return false;
        }

        try
        {
            data = info.FileToMemory(ClientPlatform.Files.ReadAllBytes(path));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or IndexOutOfRangeException or EndOfStreamException)
        {
            _log($"Ignoring unreadable cached {kind} {index}: {ex.Message}");
            return false;
        }
    }

    /// <summary>VB6 <c>SaveItem</c>, <c>SaveNpc</c>, ...: the record in the VB6 file layout.</summary>
    public void SaveContent(DataRevision kind, int index, byte[] data)
    {
        if (!Kinds.TryGetValue(kind, out var info))
        {
            return;
        }

        byte[] file;
        try
        {
            file = info.MemoryToFile(data);
        }
        catch (InvalidDataException ex)
        {
            _log($"Not caching {kind} {index}: {ex.Message}");
            return;
        }

        Write(ContentPath(kind, index), file);
    }

    private void Write(string path, byte[] bytes)
    {
        try
        {
            ClientPlatform.Files.WriteAllBytes(path, bytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log($"Could not save {path}: {ex.Message}");
        }
    }

    /// <summary>A content kind's folder, file prefix and record layout conversions.</summary>
    private sealed record ContentKind(string Folder, string Prefix, Func<byte[], byte[]> MemoryToFile, Func<byte[], byte[]> FileToMemory)
    {
        public static ContentKind Of<T>(string folder, string prefix) where T : IVb6Record, new() =>
            new(folder, prefix,
                memory => Vb6Binary.Write(Vb6MemoryReader.Read<T>(memory)),
                file => Vb6MemoryWriter.Write(Vb6Binary.Read<T>(file)));

        /// <summary>A kind the core hands over in the file layout already (recipes, which have no raw memory form).</summary>
        public static ContentKind FileLayout(string folder, string prefix) => new(folder, prefix, data => data, file => file);
    }
}
