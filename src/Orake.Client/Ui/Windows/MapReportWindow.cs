using System.Globalization;
using Orake.Common.Game;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.Ui.Windows;

/// <summary>
/// The map list for staff (VB6 <c>frmMapReport</c>, filled by <c>HandleMapReport</c> through
/// <see cref="Core.Features.AdminFeature.MapReportOpened"/>): "n: name" per map, a search box, and warping to the
/// selected map ([Warp to] or a double click).
/// </summary>
public sealed class MapReportWindow : FormWindow
{
    private readonly FormListBox _maps;

    public MapReportWindow(Hud hud) : base(hud, GuiWindowId.MapReport, "Map Report")
    {
        Label("Maps list", 8, 8).FrameSize = new Microsoft.Xna.Framework.Point(293, 329);
        var search = TextBox(16, 32, 277, 18, 40);
        _maps = ListBox(16, 56, 277, 272);
        search.Changed += () => _maps.Select(AdminPanelRules.FindMap(_maps.Items, search.Text));
        _maps.DoubleClicked += Warp;
        Button("Warp to", 8, 344, 79, 25, Warp);
        Button("Close", 224, 344, 79, 25, Close);
        Client.Admin.MapReportOpened += Open;
    }

    /// <summary>VB6 <c>HandleMapReport</c>: one line per map, then <c>frmMapReport.Show</c>.</summary>
    public void Open()
    {
        _maps.Clear();
        var report = State.Admin.MapReport;
        for (var map = 1; map <= MaxMaps && map < report.Length; map++)
        {
            _maps.Items.Add(map.ToString(CultureInfo.InvariantCulture) + ": " + report[map]);
        }

        Hud.SetVisible(GuiWindowId.MapReport, true);
    }

    /// <summary>VB6 <c>cmdWarp_Click</c>/<c>lstMaps_DblClick</c>: <c>WarpTo ListIndex + 1</c> (staff only). Nothing happens with no map selected (VB6 sent map 0).</summary>
    private void Warp()
    {
        if (State.Me is { } me && me.Access >= (byte)AccessLevel.Monitor && _maps.SelectedIndex >= 0)
        {
            Client.Admin.SendWarpTo(_maps.SelectedIndex + 1);
        }
    }
}
