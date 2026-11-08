using Microsoft.Extensions.Logging;
using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Persistence;
using Orake.Common.Protocol;
using Orake.Common.Storage;
using Orake.Common.Text;
using Orake.GameServer.Content;
using Orake.GameServer.Networking;
using Orake.GameServer.World;

namespace Orake.GameServer.Features;

/// <summary>
/// The DevSuite content editors (VB6 HandleRequestEdit* / HandleSave* for items, NPCs, shops, spells, resources,
/// animations, quests, recipes and pets; HandleRequestEditNews / HandleEditNews) and the class choice
/// (HandleNewClass / SendNewClass).
/// <para>
/// A save replaces the entry in memory, takes the content revision the editor sends, broadcasts the entry to
/// everyone in game (VB6 SendUpdate*ToAll) and writes it to the store. VB6 refreshed nothing else after a save
/// (map NPCs and resource nodes read the definitions live), so neither does this.
/// </para>
/// </summary>
public sealed class ContentEditorFeature : IGameFeature
{
    private readonly ClientSessions _sessions;
    private readonly GameContent _content;
    private readonly GameWorld _world;
    private readonly GamePackets _packets;
    private readonly IGameContentStores _stores;
    private readonly INewsStore _news;
    private readonly ILogger _adminLog;
    private readonly ILogger<ContentEditorFeature> _logger;

    public ContentEditorFeature(
        ClientSessions sessions,
        GameContent content,
        GameWorld world,
        GamePackets packets,
        IGameContentStores stores,
        INewsStore news,
        ILoggerFactory loggers,
        ILogger<ContentEditorFeature> logger)
    {
        _sessions = sessions;
        _content = content;
        _world = world;
        _packets = packets;
        _stores = stores;
        _news = news;
        _adminLog = loggers.CreateLogger("Orake.AdminLog");
        _logger = logger;
    }

    public void Register(ClientPacketRouter router)
    {
        RegisterEditor(router, ClientPacket.RequestEditItem, ServerPacket.ItemEditor, "edit item");
        RegisterEditor(router, ClientPacket.RequestEditNpc, ServerPacket.NpcEditor, "edit npc");
        RegisterEditor(router, ClientPacket.RequestEditShop, ServerPacket.ShopEditor, "edit shop");
        RegisterEditor(router, ClientPacket.RequestEditSpell, ServerPacket.SpellEditor, "edit spells");
        RegisterEditor(router, ClientPacket.RequestEditResource, ServerPacket.ResourceEditor, "edit resources");
        RegisterEditor(router, ClientPacket.RequestEditAnimation, ServerPacket.AnimationEditor, "edit animation");
        RegisterEditor(router, ClientPacket.RequestEditQuest, ServerPacket.QuestEditor, "edit quest");
        RegisterEditor(router, ClientPacket.RequestEditNews, ServerPacket.NewsEditor, "edit news");
        RegisterEditor(router, ClientPacket.RequestEditRecipe, ServerPacket.RecipeEditor, null);
        RegisterEditor(router, ClientPacket.RequestEditPet, ServerPacket.PetEditor, null);

        router.Register(ClientPacket.SaveItem, (s, r) => SaveRecord(s, r, _content.Items, GameConstants.MaxItems, DataRevision.Item, ServerPacket.UpdateItem, _stores.Items, "saved item #{0}."));
        router.Register(ClientPacket.SaveNpc, (s, r) => SaveRecord(s, r, _content.Npcs, GameConstants.MaxNpcs, DataRevision.Npc, ServerPacket.UpdateNpc, _stores.Npcs, "saved Npc #{0}."));
        router.Register(ClientPacket.SaveShop, (s, r) => SaveRecord(s, r, _content.Shops, GameConstants.MaxShops, DataRevision.Shop, ServerPacket.UpdateShop, _stores.Shops, "saving shop #{0}."));
        router.Register(ClientPacket.SaveSpell, (s, r) => SaveRecord(s, r, _content.Spells, GameConstants.MaxSpells, DataRevision.Spell, ServerPacket.UpdateSpell, _stores.Spells, "saved Spell #{0}."));
        router.Register(ClientPacket.SaveResource, (s, r) => SaveRecord(s, r, _content.Resources, GameConstants.MaxResources, DataRevision.Resource, ServerPacket.UpdateResource, _stores.Resources, "saved Resource #{0}."));
        router.Register(ClientPacket.SaveAnimation, (s, r) => SaveRecord(s, r, _content.Animations, GameConstants.MaxAnimations, DataRevision.Animation, ServerPacket.UpdateAnimation, _stores.Animations, "saved Animation #{0}."));
        router.Register(ClientPacket.SaveQuest, (s, r) => SaveRecord(s, r, _content.Quests, GameConstants.MaxQuests, DataRevision.Quest, ServerPacket.UpdateQuest, _stores.Quests, "saved Quest #{0}."));
        router.Register(ClientPacket.SavePet, (s, r) => SaveRecord(s, r, _content.Pets, GameConstants.MaxPets, DataRevision.Pet, ServerPacket.UpdatePet, _stores.Pets, "saved Pet #{0}."));
        router.Register(ClientPacket.SaveRecipe, HandleSaveRecipe);
        router.Register(ClientPacket.EditNews, HandleEditNews);
        router.Register(ClientPacket.NewClass, HandleNewClass);
    }

    /// <summary>
    /// VB6 SendNewClass: lets the player pick a class (the client offers three per base class). VB6 never called
    /// it; it is kept so the choice can be offered again, and it is the only way to make NewClass valid.
    /// </summary>
    public void OfferNewClass(ClientSession session, byte baseClass)
    {
        session.OfferedNewClass = baseClass;
        var p = ClientSessions.Packet(ServerPacket.NewClass, 5);
        p.WriteByte(baseClass);
        ClientSessions.SendTo(session, p);
    }

    private static bool IsDeveloper(ClientSession session) => session.Access >= (byte)AccessLevel.Developer;

    /// <summary>VB6 HandleRequestEdit*: developers get the editor window (and most requests are logged).</summary>
    private void RegisterEditor(ClientPacketRouter router, ClientPacket request, ServerPacket editor, string? log) =>
        router.Register(request, (session, _) =>
        {
            if (!IsDeveloper(session))
            {
                return;
            }

            ClientSessions.SendTo(session, ClientSessions.Packet(editor, 4));
            if (log is not null)
            {
                AdminLog($"{session.Name} {log}");
            }
        });

    /// <summary>
    /// VB6 HandleSave{Item,Npc,Shop,Spell,Resource,Animation,Quest} and HandleSavePet: index, the editor's
    /// revision (Integer), then the record as raw VB6 memory.
    /// </summary>
    private void SaveRecord<T>(
        ClientSession session,
        PacketReader reader,
        T[] records,
        int max,
        DataRevision kind,
        ServerPacket update,
        IContentStore<T> store,
        string log)
        where T : class, IVb6Record, new()
    {
        if (!IsDeveloper(session))
        {
            return;
        }

        var index = reader.ReadInt32();
        var revision = reader.ReadInt16();
        var data = new byte[Vb6MemoryWriter.SizeOf(new T())];
        for (var i = 0; i < data.Length; i++)
        {
            data[i] = reader.ReadByte();
        }

        // VB6 accepted index 0 (the unused entry; it wrote e.g. item0.dat) and short packets.
        if (reader.HasFailed || index < 1 || index > max || index >= records.Length)
        {
            return;
        }

        var record = Vb6MemoryReader.Read<T>(data);
        SetRevision(kind, revision);
        records[index] = record;
        _sessions.SendToAll(GamePackets.RecordPacket(update, index, record));
        _ = PersistAsync(() => store.SaveAsync(index, record), $"{typeof(T).Name} {index}");
        AdminLog($"{session.Name} {string.Format(System.Globalization.CultureInfo.InvariantCulture, log, index)}");
    }

    /// <summary>VB6 HandleSaveRecipe: recipes are sent field by field (the record has a variable-length name).</summary>
    private void HandleSaveRecipe(ClientSession session, PacketReader reader)
    {
        if (!IsDeveloper(session))
        {
            return;
        }

        var index = reader.ReadInt32();
        var revision = reader.ReadInt16();
        var name = reader.ReadString();
        var type = reader.ReadInt32();
        var recipe = new RecipeDefinition
        {
            Name = name,
            ItemId = reader.ReadInt32(),
            ItemCount = reader.ReadInt32(),
            TileRecipe = reader.ReadByte(),
            SecondItem = reader.ReadInt32(),
            ResultItem = reader.ReadInt32(),
            ResultCount = reader.ReadInt32(),
            ToolRequired = reader.ReadInt32(),
            Exp = reader.ReadInt32(),
            LevelReq = reader.ReadInt32(),
        };

        // The type is a Byte: VB6 raised an overflow for larger values after it had already changed the name.
        if (reader.HasFailed || index < 1 || index > GameConstants.MaxRecipes || index >= _content.Recipes.Length || type is < 0 or > byte.MaxValue)
        {
            return;
        }

        recipe.Type = (byte)type;
        SetRevision(DataRevision.Recipe, revision);
        _content.Recipes[index] = recipe;
        foreach (var player in _sessions.Playing.ToList())
        {
            _packets.Recipe(player, index);
        }

        _ = PersistAsync(() => _stores.Recipes.SaveAsync(index, recipe), $"recipe {index}");
        AdminLog($"{session.Name} saved Recipe #{index}.");
    }

    /// <summary>
    /// VB6 HandleEditNews: replaces news.txt. (VB6 checked no access at all, so any player could rewrite it.)
    /// </summary>
    private void HandleEditNews(ClientSession session, PacketReader reader)
    {
        var text = reader.ReadString();
        if (reader.HasFailed || !IsDeveloper(session))
        {
            return;
        }

        _ = PersistAsync(() => _news.SaveAsync(VbString.Trim(text)), "the news");
    }

    /// <summary>
    /// VB6 HandleNewClass: the player takes the chosen class, gains its start spells (where there is room) and
    /// adds its stats to their own. VB6 accepted it at any time, so a player could pick classes over and over to
    /// stack stats; it now needs an open offer from <see cref="OfferNewClass"/>. VB6 also gave the spells to the
    /// player in the slot numbered like the spell's position in the class list, not to the sender.
    /// </summary>
    private void HandleNewClass(ClientSession session, PacketReader reader)
    {
        var classNum = reader.ReadByte();
        if (reader.HasFailed || session.Character is not { } character || session.OfferedNewClass == 0)
        {
            return;
        }

        if (classNum < 1 || classNum > GameConstants.MaxClasses || classNum >= _content.Classes.Length)
        {
            return;
        }

        session.OfferedNewClass = 0;
        var playerClass = _content.Classes[classNum];
        for (var i = 1; i <= playerClass.StartSpellCount; i++)
        {
            var spell = playerClass.StartSpells[i];
            if (spell <= 0 || spell >= _content.Spells.Length || VbString.TrimToNull(_content.Spells[spell].Name).Length == 0)
            {
                continue;
            }

            var slot = Array.IndexOf(character.Spells, 0, 1);
            if (slot > 0 && !character.Spells.Skip(1).Contains(spell))
            {
                character.Spells[slot] = spell;
            }
        }

        for (var stat = 1; stat <= GameConstants.StatCount; stat++)
        {
            character.Stats[stat] += playerClass.Stats[stat];
        }

        character.Class = classNum;
        _packets.PlayerSpells(session);
        _sessions.SendToMap(session.Map, _packets.PlayerData(session));
    }

    /// <summary>
    /// Takes the editor's revision like VB6 (0 or less becomes 1) and saves it. (VB6 never wrote the revisions
    /// back to data_revision.ini, so after a restart clients kept their cached copy of the old content.)
    /// </summary>
    private void SetRevision(DataRevision kind, short revision)
    {
        _world.DataRevisions[(int)kind] = revision <= 0 ? (short)1 : revision;
        var snapshot = _world.DataRevisions.ToArray();
        _ = PersistAsync(() => _stores.SaveDataRevisionsAsync(snapshot), "the data revisions");
    }

    private async Task PersistAsync(Func<Task> save, string what)
    {
        try
        {
            await save();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to save {What}", what);
        }
    }

    private void AdminLog(string message) => _adminLog.LogInformation("{Message}", message);
}
