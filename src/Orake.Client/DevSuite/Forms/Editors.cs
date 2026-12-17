using Orake.Client.Core.Features;

namespace Orake.Client.DevSuite.Forms;

/// <summary>The editor forms the server opens (VB6 DevSuite <c>Handle*Editor</c>).</summary>
public static class Editors
{
    public static void Register(DevSuiteHost host)
    {
        host.RegisterEditor(EditorKind.Shop, () => new ShopEditorForm(host));
    }
}
