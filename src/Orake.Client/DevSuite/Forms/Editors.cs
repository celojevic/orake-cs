using Orake.Client.Core.Features;

namespace Orake.Client.DevSuite.Forms;

/// <summary>The editor forms the server opens (VB6 DevSuite <c>Handle*Editor</c>).</summary>
public static class Editors
{
    public static void Register(DevSuiteHost host)
    {
        host.RegisterEditor(EditorKind.Shop, () => new ShopEditorForm(host));
        host.RegisterEditor(EditorKind.News, () => new NewsEditorForm(host));
        host.RegisterEditor(EditorKind.Animation, () => new AnimationEditorForm(host));
        host.RegisterEditor(EditorKind.Resource, () => new ResourceEditorForm(host));
        host.RegisterEditor(EditorKind.Recipe, () => new RecipeEditorForm(host));
        host.RegisterEditor(EditorKind.Pet, () => new PetEditorForm(host));
        host.RegisterEditor(EditorKind.Spell, () => new SpellEditorForm(host));
        host.RegisterEditor(EditorKind.Npc, () => new NpcEditorForm(host));
        host.RegisterEditor(EditorKind.Item, () => new ItemEditorForm(host));
        host.RegisterEditor(EditorKind.Quest, () => new QuestEditorForm(host));
        host.RegisterEditor(EditorKind.Map, () => new MapEditorForm(host));
        host.RegisterEditor(EditorKind.Event, () => new EventEditorForm(host));
    }
}
