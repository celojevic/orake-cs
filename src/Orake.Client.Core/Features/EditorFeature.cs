using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Persistence;
using Orake.Common.Protocol;
using Orake.Common.Text;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.Core.Features;

/// <summary>The DevSuite's editors, in the order of its Editors menu.</summary>
public enum EditorKind
{
    Map,
    Item,
    Npc,
    Resource,
    Shop,
    Spell,
    Quest,
    Animation,
    Event,
    Recipe,
    News,
    Pet,
}

/// <summary>
/// The DevSuite's editor packets (VB6 DevSuite <c>modHandleData</c> <c>Handle*Editor</c>, <c>HandleEditMap</c>,
/// <c>Events_HandleEventEditor</c>, and the <c>SendRequestEdit*</c>/<c>SendSave*</c> senders in <c>modClientTCP</c>,
/// <c>modCrafting</c>, <c>modPets</c>, <c>modQuests</c> and <c>modEvents</c>). The game client never had them.
/// </summary>
public sealed class EditorFeature(GameClient client) : ClientFeature(client)
{
    private static readonly (EditorKind Kind, ClientPacket Request, ServerPacket Opened)[] Editors =
    [
        (EditorKind.Map, ClientPacket.RequestEditMap, ServerPacket.EditMap),
        (EditorKind.Item, ClientPacket.RequestEditItem, ServerPacket.ItemEditor),
        (EditorKind.Npc, ClientPacket.RequestEditNpc, ServerPacket.NpcEditor),
        (EditorKind.Resource, ClientPacket.RequestEditResource, ServerPacket.ResourceEditor),
        (EditorKind.Shop, ClientPacket.RequestEditShop, ServerPacket.ShopEditor),
        (EditorKind.Spell, ClientPacket.RequestEditSpell, ServerPacket.SpellEditor),
        (EditorKind.Quest, ClientPacket.RequestEditQuest, ServerPacket.QuestEditor),
        (EditorKind.Animation, ClientPacket.RequestEditAnimation, ServerPacket.AnimationEditor),
        (EditorKind.Event, ClientPacket.RequestEditEvents, ServerPacket.EventEditor),
        (EditorKind.Recipe, ClientPacket.RequestEditRecipe, ServerPacket.RecipeEditor),
        (EditorKind.News, ClientPacket.RequestEditNews, ServerPacket.NewsEditor),
        (EditorKind.Pet, ClientPacket.RequestEditPet, ServerPacket.PetEditor),
    ];

    /// <summary>The server allowed an editor; show it.</summary>
    public event Action<EditorKind>? EditorOpened;

    public override void Register()
    {
        foreach (var (kind, _, opened) in Editors)
        {
            Handle(opened, _ => EditorOpened?.Invoke(kind));
        }
    }

    /// <summary>VB6 <c>SendRequestEdit*</c>: asks to open an editor (the server checks the access level).</summary>
    public void SendRequestEdit(EditorKind kind) => Send(Packet(Array.Find(Editors, e => e.Kind == kind).Request, 4));

    /// <summary>
    /// VB6 <c>*EditorOk</c>: the revision a save carries. The editor bumps the content kind's revision once per OK,
    /// wrapping to 1 at the Integer limit, and every save of that OK carries the new value.
    /// </summary>
    public short BumpRevision(DataRevision kind)
    {
        var revisions = State.DataRevisions;
        revisions[(int)kind] = revisions[(int)kind] >= short.MaxValue ? (short)1 : (short)(revisions[(int)kind] + 1);
        return revisions[(int)kind];
    }

    /// <summary>
    /// VB6 <c>SendSaveItem</c> and the other saves: index, the kind's revision, then the record's memory (recipes
    /// field by field: their name has no fixed length).
    /// </summary>
    public void SendSave(DataRevision kind, int index)
    {
        if (kind == DataRevision.Recipe)
        {
            SendSaveRecipe(index);
            return;
        }

        var (id, record) = kind switch
        {
            DataRevision.Item => (ClientPacket.SaveItem, (IVb6Record)State.Items.Definitions[index]),
            DataRevision.Npc => (ClientPacket.SaveNpc, State.Npcs[index]),
            DataRevision.Shop => (ClientPacket.SaveShop, State.Items.Shops[index]),
            DataRevision.Spell => (ClientPacket.SaveSpell, State.Spells[index]),
            DataRevision.Resource => (ClientPacket.SaveResource, State.Resources[index]),
            DataRevision.Animation => (ClientPacket.SaveAnimation, State.Animations[index]),
            DataRevision.Quest => (ClientPacket.SaveQuest, State.Quests.Definitions[index] ?? new QuestDefinition()),
            DataRevision.Pet => (ClientPacket.SavePet, State.Pets[index]),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
        };

        var data = Vb6MemoryWriter.Write(record);
        var p = Packet(id, data.Length + 16);
        p.WriteInt32(index);
        p.WriteInt16(State.DataRevisions[(int)kind]);
        p.WriteBytes(data);
        Send(p);
    }

    /// <summary>VB6 <c>SendSaveRecipe</c>.</summary>
    private void SendSaveRecipe(int index)
    {
        var r = State.Items.Recipes[index];
        var p = Packet(ClientPacket.SaveRecipe, 128);
        p.WriteInt32(index);
        p.WriteInt16(State.DataRevisions[(int)DataRevision.Recipe]);
        p.WriteString(r.Name);
        p.WriteInt32(r.Type);
        p.WriteInt32(r.ItemId);
        p.WriteInt32(r.ItemCount);
        p.WriteByte(r.TileRecipe);
        p.WriteInt32(r.SecondItem);
        p.WriteInt32(r.ResultItem);
        p.WriteInt32(r.ResultCount);
        p.WriteInt32(r.ToolRequired);
        p.WriteInt32(r.Exp);
        p.WriteInt32(r.LevelReq);
        Send(p);
    }

    /// <summary>
    /// VB6 <c>MapEditorCancel</c>: asks for the map again (<c>CNeedMap</c> 1), which undoes the edits made to
    /// <see cref="Core.State.ClientState.Map"/> in place.
    /// </summary>
    public void SendCancelMap()
    {
        var p = Packet(ClientPacket.NeedMap, 8);
        p.WriteByte(1);
        Send(p);
        State.GettingMap = true;
    }

    /// <summary>
    /// VB6 <c>SendMap</c>: saves the map we stand on (<see cref="Core.State.ClientState.Map"/>). The server warps
    /// everyone on the map in place, so the saved map comes back with the next revision.
    /// </summary>
    public void SendMap()
    {
        var map = State.Map;
        State.CanMove = false;
        var p = Packet(ClientPacket.MapData, 64 * 1024);
        p.WriteString(VbString.Trim(map.Name));
        p.WriteString(VbString.Trim(map.Music));
        p.WriteString(VbString.Trim(map.Bgs));
        p.WriteByte(map.Moral);
        p.WriteInt32(map.Up);
        p.WriteInt32(map.Down);
        p.WriteInt32(map.Left);
        p.WriteInt32(map.Right);
        p.WriteInt32(map.BootMap);
        p.WriteByte(map.BootX);
        p.WriteByte(map.BootY);
        p.WriteInt32(map.Weather);
        p.WriteInt32(map.WeatherIntensity);
        p.WriteInt32(map.Fog);
        p.WriteInt32(map.FogSpeed);
        p.WriteInt32(map.FogOpacity);
        p.WriteInt32(map.Red);
        p.WriteInt32(map.Green);
        p.WriteInt32(map.Blue);
        p.WriteInt32(map.Alpha);
        p.WriteByte(map.MaxX);
        p.WriteByte(map.MaxY);

        for (var x = 0; x <= map.MaxX; x++)
        {
            for (var y = 0; y <= map.MaxY; y++)
            {
                var tile = map.Tiles[x, y];
                for (var layer = 1; layer <= MapLayerCount; layer++)
                {
                    p.WriteInt32(tile.Layers[layer].X);
                    p.WriteInt32(tile.Layers[layer].Y);
                    p.WriteInt32(tile.Layers[layer].Tileset);
                }

                for (var layer = 1; layer <= MapLayerCount; layer++)
                {
                    p.WriteInt32(tile.Autotile[layer]);
                }

                p.WriteByte(tile.Type);
                p.WriteInt32(tile.Data1);
                p.WriteInt32(tile.Data2);
                p.WriteInt32(tile.Data3);
                p.WriteString(tile.Data4);
                p.WriteByte(tile.DirBlock);
            }
        }

        for (var i = 1; i <= MaxMapNpcs; i++)
        {
            p.WriteInt32(map.Npcs[i]);
            p.WriteInt32(map.NpcSpawnType[i]);
        }

        p.WriteByte(map.IsMember);
        p.WriteByte(map.Panorama);
        p.WriteByte(map.DayNight);
        p.WriteByte(map.LoseItems);
        p.WriteByte(map.Minimap);
        p.WriteByte(map.FreePvp);
        Send(p);
    }

    /// <summary>VB6 <c>Events_SendSaveEvent</c>: <see cref="Core.State.EventState.Definitions"/>[<paramref name="eventNum"/>].</summary>
    public void SendSaveEvent(int eventNum)
    {
        if (eventNum < 1 || eventNum > MaxEvents)
        {
            return;
        }

        var e = State.Events.Definitions[eventNum] ?? new EventDefinition();
        var p = Packet(ClientPacket.SaveEventData, 1024);
        p.WriteInt32(eventNum);
        p.WriteString(e.Name);
        p.WriteByte(e.CheckSwitch);
        p.WriteByte(e.CheckVariable);
        p.WriteByte(e.CheckHasItem);
        p.WriteInt32(e.SwitchIndex);
        p.WriteByte(e.SwitchCompare);
        p.WriteInt32(e.VariableIndex);
        p.WriteByte(e.VariableCompare);
        p.WriteInt32(e.VariableCondition);
        p.WriteInt32(e.HasItemIndex);

        if (e.HasSubEvents)
        {
            p.WriteInt32(e.SubEvents.Length - 1);
            for (var i = 1; i < e.SubEvents.Length; i++)
            {
                var sub = e.SubEvents[i];
                p.WriteInt32(sub.Type);
                WriteOneBased(p, sub.Text, p.WriteString);
                WriteOneBased(p, sub.Data, p.WriteInt32);
            }
        }
        else
        {
            p.WriteInt32(0);
        }

        p.WriteByte(e.Trigger);
        p.WriteByte(e.WalkThrough);
        p.WriteByte(e.Animated);
        for (var g = 0; g <= 2; g++)
        {
            p.WriteInt32(e.Graphic[g]);
        }

        Send(p);
    }

    /// <summary>A VB6 array with entries from 1 (UBound, then the entries); 0 when it has none (VB6 <c>.HasText</c>/<c>.HasData</c>).</summary>
    private static void WriteOneBased<T>(PacketWriter p, T[] values, Action<T> write)
    {
        if (values.Length <= 1)
        {
            p.WriteInt32(0);
            return;
        }

        p.WriteInt32(values.Length - 1);
        for (var i = 1; i < values.Length; i++)
        {
            write(values[i]);
        }
    }

    /// <summary>VB6 <c>SendEditNews</c>.</summary>
    public void SendEditNews(string text)
    {
        var p = Packet(ClientPacket.EditNews, text.Length + 16);
        p.WriteString(text);
        Send(p);
    }

    /// <summary>VB6 <c>SendDevSuite</c>: the DevSuite announces itself at login; the server alerts non-staff.</summary>
    public void SendDevSuite()
    {
        var p = Packet(ClientPacket.DevSuite, 8);
        p.WriteByte(1);
        Send(p);
    }
}
