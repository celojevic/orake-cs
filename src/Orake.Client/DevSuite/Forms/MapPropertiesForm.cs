using static Orake.Common.Game.GameConstants;

namespace Orake.Client.DevSuite.Forms;

/// <summary>
/// VB6 <c>frmMapProperties</c> with <c>MapEditorProperties</c> (modGameEditors): the map's settings, edited in place
/// on <see cref="Core.State.ClientState.Map"/> when Ok is pressed (the NPC slots and member flag at once, as in VB6).
/// </summary>
public sealed partial class MapPropertiesForm : VbForm
{
    private bool _loading;

    public MapPropertiesForm(DevSuiteHost host)
        : base(host, FormCaption, FormWidth, FormHeight)
    {
        InitializeComponent();
        _cmdOk.Click += Ok;
        _cmdCancel.Click += Hide;
        _cmdPlay.Click += () =>
        {
            Context.Sound.StopMusic();
            Context.Sound.PlayMusic(_lstMusic.Text);
        };
        _cmdStop.Click += () => Context.Sound.StopMusic();
        _chkMember.Click += () =>
        {
            if (!_loading)
            {
                State.Map.IsMember = (byte)_chkMember.Value;
            }
        };
        _chkDoNotAutoSpawn.Click += () =>
        {
            if (!_loading && _lstNpcs.ListIndex > -1)
            {
                State.Map.NpcSpawnType[_lstNpcs.ListIndex + 1] = _chkDoNotAutoSpawn.Value;
            }
        };
        _lstNpcs.Click += NpcSlotClicked;
        _cmbNpc.Click += NpcChosen;
        _scrlA.Change += () => _lblA.Caption = "Opacity: " + _scrlA.Value;
        _scrlR.Change += () => _lblR.Caption = "Red: " + _scrlR.Value;
        _scrlG.Change += () => _lblG.Caption = "Green: " + _scrlG.Value;
        _scrlB.Change += () => _lblB.Caption = "Blue: " + _scrlB.Value;
        _scrlFog.Change += () => _lblFog.Caption = _scrlFog.Value == 0 ? "None." : "Fog: " + _scrlFog.Value;
        _scrlFogOpacity.Change += () => _lblFogOpacity.Caption = "Fog Opacity: " + _scrlFogOpacity.Value;
        _scrlFogSpeed.Change += () => _lblFogSpeed.Caption = "Fog Speed: " + _scrlFogSpeed.Value;
        _scrlWeatherIntensity.Change += () => _lblWeatherIntensity.Caption = "Intensity: " + _scrlWeatherIntensity.Value;
    }

    /// <summary>VB6 <c>MapEditorProperties</c>.</summary>
    public void Open()
    {
        _loading = true;
        var map = State.Map;
        _lstMusic.Clear();
        _lstMusic.AddItem("None.");
        foreach (var file in EditorArt.Music(Context))
        {
            _lstMusic.AddItem(file);
        }

        _cmbSound.Clear();
        _cmbSound.AddItem("None.");
        foreach (var file in EditorArt.Sounds(Context))
        {
            _cmbSound.AddItem(file);
        }

        _txtName.Text = Vb.Trim(map.Name);
        _lstMusic.ListIndex = Math.Max(0, _lstMusic.Items.LastIndexOf(Vb.Trim(map.Music)));
        _cmbSound.ListIndex = Math.Max(0, _cmbSound.Items.LastIndexOf(Vb.Trim(map.Bgs)));
        _txtUp.Text = map.Up.ToString();
        _txtDown.Text = map.Down.ToString();
        _txtLeft.Text = map.Left.ToString();
        _txtRight.Text = map.Right.ToString();
        _cmbMoral.ListIndex = map.Moral;
        _txtBootMap.Text = map.BootMap.ToString();
        _txtBootX.Text = map.BootX.ToString();
        _txtBootY.Text = map.BootY.ToString();
        _cmbWeather.ListIndex = map.Weather;
        _scrlWeatherIntensity.Value = map.WeatherIntensity;
        _scrlFog.Value = map.Fog;
        _scrlFogSpeed.Value = map.FogSpeed;
        _scrlFogOpacity.Value = map.FogOpacity;
        _scrlR.Value = map.Red;
        _scrlG.Value = map.Green;
        _scrlB.Value = map.Blue;
        _scrlA.Value = map.Alpha;
        _cmbNpc.Clear();
        _cmbNpc.AddItem("No NPC");
        for (var n = 1; n <= MaxNpcs; n++)
        {
            _cmbNpc.AddItem(n + ": " + Vb.Trim(State.Npcs[n].Name));
        }

        FillNpcSlots(0);
        _lblMap.Caption = "Current map: " + (State.Me?.Map ?? 0);
        _txtMaxX.Text = map.MaxX.ToString();
        _txtMaxY.Text = map.MaxY.ToString();
        _chkMember.Value = map.IsMember;
        _cmbPanorama.ListIndex = map.Panorama;
        _cmbDayNight.ListIndex = map.DayNight;
        _chkLoseItems.Value = map.LoseItems;
        _chkMinimap.Value = map.Minimap;
        _chkFreePvP.Value = map.FreePvp;
        _loading = false;
        NpcSlotClicked();
        Show();
    }

    private void FillNpcSlots(int index)
    {
        _lstNpcs.Clear();
        for (var x = 1; x <= MaxMapNpcs; x++)
        {
            var npc = State.Map.Npcs[x];
            _lstNpcs.AddItem(x + ": " + (npc is > 0 and <= MaxNpcs ? Vb.Trim(State.Npcs[npc].Name) : "No NPC"));
        }

        _lstNpcs.ListIndex = index;
    }

    /// <summary>VB6 <c>lstNpcs_Click</c>: the chosen slot's NPC and spawn flag.</summary>
    private void NpcSlotClicked()
    {
        if (_loading || _cmbNpc.ListCount == 0 || _lstNpcs.ListIndex < 0)
        {
            return;
        }

        _loading = true;
        var slot = _lstNpcs.ListIndex + 1;
        _cmbNpc.ListIndex = State.Map.Npcs[slot];
        _chkDoNotAutoSpawn.Value = State.Map.NpcSpawnType[slot] != 0 ? 1 : 0;
        _loading = false;
    }

    /// <summary>VB6 <c>cmbNpc_Click</c>: every selected slot gets the chosen NPC.</summary>
    private void NpcChosen()
    {
        if (_loading || _lstNpcs.ListCount == 0 || _cmbNpc.ListIndex < 0)
        {
            return;
        }

        var npc = _cmbNpc.ListIndex; // "No NPC" first, then NPC n at row n
        for (var x = 1; x <= MaxMapNpcs; x++)
        {
            if (_lstNpcs.Selected(x - 1))
            {
                State.Map.Npcs[x] = npc;
            }
        }

        // VB6 refilled the list and reselected the focused row only.
        var index = _lstNpcs.ListIndex;
        _loading = true;
        FillNpcSlots(index);
        _loading = false;
    }

    /// <summary>VB6 <c>cmdOk_Click</c>.</summary>
    private void Ok()
    {
        var map = State.Map;
        if (!Vb.IsNumeric(_txtMaxX.Text)) _txtMaxX.Text = map.MaxX.ToString();
        if (Vb.Val(_txtMaxX.Text) < MaxMapX) _txtMaxX.Text = MaxMapX.ToString();
        if (Vb.Val(_txtMaxX.Text) > byte.MaxValue) _txtMaxX.Text = byte.MaxValue.ToString();
        if (!Vb.IsNumeric(_txtMaxY.Text)) _txtMaxY.Text = map.MaxY.ToString();
        if (Vb.Val(_txtMaxY.Text) < MaxMapY) _txtMaxY.Text = MaxMapY.ToString();
        if (Vb.Val(_txtMaxY.Text) > byte.MaxValue) _txtMaxY.Text = byte.MaxValue.ToString();

        map.Name = Vb.Trim(_txtName.Text);
        map.Music = _lstMusic.ListIndex >= 0 ? _lstMusic.Text : string.Empty;
        map.Bgs = _cmbSound.ListIndex >= 0 ? _cmbSound.Text : string.Empty;
        map.Up = Vb.Long(_txtUp.Text);
        map.Down = Vb.Long(_txtDown.Text);
        map.Left = Vb.Long(_txtLeft.Text);
        map.Right = Vb.Long(_txtRight.Text);
        map.Moral = (byte)Math.Max(0, _cmbMoral.ListIndex);
        map.BootMap = Vb.Long(_txtBootMap.Text);
        map.BootX = Vb.Byte(Vb.Val(_txtBootX.Text));
        map.BootY = Vb.Byte(Vb.Val(_txtBootY.Text));
        map.Weather = Math.Max(0, _cmbWeather.ListIndex);
        map.WeatherIntensity = _scrlWeatherIntensity.Value;
        map.Fog = _scrlFog.Value;
        map.FogSpeed = _scrlFogSpeed.Value;
        map.FogOpacity = _scrlFogOpacity.Value;
        map.Red = _scrlR.Value;
        map.Green = _scrlG.Value;
        map.Blue = _scrlB.Value;
        map.Alpha = _scrlA.Value;
        map.Panorama = (byte)Math.Max(0, _cmbPanorama.ListIndex);
        map.DayNight = (byte)Math.Max(0, _cmbDayNight.ListIndex);
        map.LoseItems = (byte)_chkLoseItems.Value;
        map.Minimap = (byte)_chkMinimap.Value;
        map.FreePvp = (byte)_chkFreePvP.Value;

        // The tiles that still fit are kept; new ones are empty.
        var maxX = (byte)Vb.Val(_txtMaxX.Text);
        var maxY = (byte)Vb.Val(_txtMaxY.Text);
        var tiles = new Common.Game.MapTile[maxX + 1, maxY + 1];
        for (var x = 0; x <= maxX; x++)
        {
            for (var y = 0; y <= maxY; y++)
            {
                tiles[x, y] = x <= map.MaxX && y <= map.MaxY ? map.Tiles[x, y] : new Common.Game.MapTile();
            }
        }

        map.MaxX = maxX;
        map.MaxY = maxY;
        map.Tiles = tiles;
        Context.Map?.OnMapLoaded(); // VB6 initAutotiles
        Hide();
    }
}
