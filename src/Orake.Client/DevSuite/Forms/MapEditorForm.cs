using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Orake.Client.Core.State;
using Orake.Client.Graphics;
using Orake.Common.Game;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.DevSuite.Forms;

/// <summary>
/// VB6 <c>frmEditor_Map</c> with the <c>MapEditor*</c> routines (modGameEditors): edits the map we stand on in place,
/// then Send saves it and Cancel asks the server for it again. The marks drawn over the world are VB6
/// <c>DrawTileOutline</c>, <c>DrawDirection</c> and <c>DrawMapAttributes</c>.
/// </summary>
public sealed partial class MapEditorForm : VbForm, IEditorForm
{
    /// <summary>VB6 Form_Load made the form 7425 twips wide and moved the attribute dialogs over the tools.</summary>
    private const int VisibleWidth = 487, DialogShift = 488;

    private const int InstancedMapMask = 1 << 24;

    private static readonly (int X, int Y)[] DirArrows = [(0, 0), (12, 0), (12, 23), (0, 12), (23, 12)];

    private static readonly string[] AutotileNames =
    [
        "Normal", "Autotile (VX)", "Fake (VX)", "Animated (VX)", "Cliff (VX)", "Waterfall (VX)", "Autotile (XP)", "Fake (XP)",
        "Animated (XP)", "Cliff (XP)", "Waterfall (XP)",
    ];

    private static readonly string[] SkillNames =
    [
        "", "Attack", "Archery", "Endurance", "Sorcery", "Woodcutting", "Mining", "Fishing", "Crafting", "Alchemy", "Cooking",
        "Smithing", "Gathering", "Kills", "Dungeon", "Slayer",
    ];

    // The values the attribute dialogs leave for painting (VB6 globals).
    private int _editorTileX, _editorTileY, _editorTileWidth = 1, _editorTileHeight = 1;
    private int _warpMap, _warpX, _warpY, _itemNum, _itemValue, _keyNum, _keyTake, _keyOpenX, _keyOpenY, _resourceNum;
    private int _spawnNpcNum, _spawnNpcDir, _shop, _healType, _healAmount, _slideDir, _craftType, _eventIndex;
    private int _scriptNum, _scriptData2, _scriptData3, _skillDoorSkill, _skillDoorLevel;
    private string _scriptString = string.Empty, _sound = string.Empty;

    private int _curX, _curY, _painting;
    private (int X, int Y) _lastPainted = (-1, -1);
    private bool _autotilesDirty, _savedHideGui, _leavePending;
    private MapPropertiesForm? _properties;

    public MapEditorForm(DevSuiteHost host)
        : base(host, FormCaption, VisibleWidth, FormHeight)
    {
        InitializeComponent();

        // VB6 Form_Load moved picAttributes to (8, 8). The CTF dialog stayed past the form's edge, out of reach; here it opens too.
        Shift(_picAttributes, -DialogShift);
        Shift(_fraCTF, -DialogShift);
        _picAttributes.Paint = (r, pic) => r.Fill(pic, VbControl.Face);
        _scrlSkillDoorSkillReq.Max = StatCount;

        _cmdSend.Click += Send;
        _cmdCancel.Click += Cancel;
        _cmdProperties.Click += () =>
        {
            if (_properties is null)
            {
                _properties = new MapPropertiesForm(Host);
                Host.Register(_properties);
            }

            _properties.Open();
        };
        _cmdFill.Click += FillLayer;
        _cmdClear.Click += ClearLayer;
        _cmdClear2.Click += ClearAttribs;
        _cmdRoof.Click += () => Host.Hud.World.Threshold = !Host.Hud.World.Threshold;
        _cmdRandomTile.Click += RandomTiles;
        _optLayers.Click += ShowTools;
        _optAttribs.Click += ShowTools;
        _optBlock.Click += ShowTools;

        _picBack.Paint = DrawTileset;
        _picBack.MouseDown += (button, x, y) =>
        {
            if (button == 1)
            {
                // VB6 MapEditorChooseTile.
                _editorTileWidth = 1;
                _editorTileHeight = 1;
                _editorTileX = (x + (_scrlPictureX.Value * 32)) / 32;
                _editorTileY = (y + (_scrlPictureY.Value * 32)) / 32;
            }
        };
        _picBack.MouseMove += (buttons, x, y) =>
        {
            if ((buttons & 1) != 0)
            {
                Drag(x + (_scrlPictureX.Value * 32), y + (_scrlPictureY.Value * 32));
            }
        };
        _scrlTileSet.Change += TilesetChanged;
        _scrlPictureX.Change += TileScroll;
        _scrlPictureY.Change += TileScroll;
        _scrlAutotile.Change += () =>
        {
            var v = _scrlAutotile.Value;
            if (v >= 0 && v < AutotileNames.Length)
            {
                _lblAutotile.Caption = AutotileNames[v];
            }
        };
        _scrlFrequency.Change += () => _lblFrequency.Caption = "Freq.: " + _scrlFrequency.Value;

        WireAttributeDialogs();

        // VB6 HandleMapData/HandleCheckForMap: a new map closes the editor, unsaved.
        Client.World.MapChanging += () =>
        {
            if (Visible)
            {
                Hide();
            }
        };
    }

    private MapDefinition Map => State.Map;

    private int CurrentLayer
    {
        get
        {
            for (var i = 1; i < _optLayer.Length; i++)
            {
                if (_optLayer[i] is { Value: true })
                {
                    return i;
                }
            }

            return 0;
        }
    }

    private bool InBounds => _curX >= 0 && _curY >= 0 && _curX <= Map.MaxX && _curY <= Map.MaxY;

    private void Shift(VbControl root, int dx)
    {
        foreach (var c in Controls)
        {
            for (var p = c; p is not null; p = p.Parent)
            {
                if (p == root)
                {
                    c.Left += dx;
                    break;
                }
            }
        }
    }

    /// <summary>VB6 <c>HandleEditMap</c> / <c>MapEditorInit</c>.</summary>
    public void Open()
    {
        if (!Visible)
        {
            _savedHideGui = Host.Hud.HideGui;
        }

        Context.InMapEditor = true;
        Host.Hud.HideGui = true; // VB6 drew no game GUI in the map editor
        Show();
        _scrlTileSet.Max = Math.Max(1, R.Textures.Count(TextureSet.Tileset));
        if (_scrlTileSet.Value == 1)
        {
            TilesetChanged();
        }
        else
        {
            _scrlTileSet.Value = 1;
        }

        _cmbShop.Clear();
        _cmbShop.AddItem("None");
        for (var i = 1; i <= MaxShops; i++)
        {
            _cmbShop.AddItem(i + ": " + Vb.Trim(State.Items.Shops[i].Name));
        }

        _cmbShop.ListIndex = 0;
        _cmbSoundEffect.Clear();
        foreach (var file in EditorArt.Sounds(Context))
        {
            _cmbSoundEffect.AddItem(file);
        }

        ShowTools();
    }

    protected override void OnCloseBox() => Cancel();

    protected override void OnHidden()
    {
        base.OnHidden();
        if (Context.InMapEditor)
        {
            Context.InMapEditor = false;
            Host.Hud.HideGui = _savedHideGui;
        }

        ClearAttributeDialogue();
        _fraCTF.Visible = false;
        _properties?.Hide();
        _painting = 0;
        _leavePending = false;
    }

    /// <summary>VB6 <c>optLayers_Click</c>/<c>optAttribs_Click</c>: the layer tools or the attribute list.</summary>
    private void ShowTools()
    {
        _fraLayers.Visible = !_optAttribs.Value;
        _fraAttribs.Visible = _optAttribs.Value;
    }

    /// <summary>VB6 <c>MapEditorSend</c>.</summary>
    private void Send()
    {
        Client.Editors.SendMap();
        Hide();
    }

    /// <summary>VB6 <c>MapEditorCancel</c>: the server sends the map again, which undoes the edits.</summary>
    private void Cancel()
    {
        Client.Editors.SendCancelMap();
        Hide();
    }

    /// <summary>
    /// VB6 <c>MapEditorLeaveMap</c>: walking off the map asks whether to save first; <paramref name="go"/> then
    /// changes map. False when the editor is closed (nothing to ask).
    /// </summary>
    public bool LeavingMap(Action go)
    {
        if (!Visible)
        {
            return false;
        }

        if (!_leavePending)
        {
            _leavePending = true;
            MsgBoxYesNo("Save changes to current map?", () =>
            {
                Send();
                go();
            }, () =>
            {
                Cancel();
                go();
            });
        }

        return true;
    }

    // ---- Tileset picker ----

    /// <summary>VB6 <c>scrlTileSet_Change</c>.</summary>
    private void TilesetChanged()
    {
        _fraTileSet.Caption = "Tileset: " + _scrlTileSet.Value;
        var (w, h) = EditorArt.Size(R, TextureSet.Tileset, _scrlTileSet.Value);
        _scrlPictureY.Max = Math.Max(0, (h / 32) - (_picBack.Height / 32));
        _scrlPictureX.Max = Math.Max(0, (w / 32) - (_picBack.Width / 32));
        TileScroll();
        _editorTileX = 0;
        _editorTileY = 0;
        _editorTileWidth = 1;
        _editorTileHeight = 1;
    }

    /// <summary>VB6 <c>MapEditorTileScroll</c>.</summary>
    private void TileScroll()
    {
        var (w, h) = EditorArt.Size(R, TextureSet.Tileset, _scrlTileSet.Value);
        _scrlPictureX.Enabled = w >= _picBack.Width;
        _scrlPictureY.Enabled = h >= _picBack.Height;
    }

    /// <summary>VB6 <c>MapEditorDrag</c>: dragging right or down widens the selection.</summary>
    private void Drag(int x, int y)
    {
        var (w, h) = EditorArt.Size(R, TextureSet.Tileset, _scrlTileSet.Value);
        x = Math.Clamp((x / 32) + 1, 0, w / 32);
        y = Math.Clamp((y / 32) + 1, 0, h / 32);
        if (x > _editorTileX)
        {
            _editorTileWidth = x - _editorTileX;
        }

        if (y > _editorTileY)
        {
            _editorTileHeight = y - _editorTileY;
        }
    }

    /// <summary>VB6 <c>EditorMap_DrawTileset</c>: the tileset from the scroll position, and the selection box.</summary>
    private void DrawTileset(Renderer r, Rectangle pic)
    {
        r.Fill(pic, Color.Black);
        var tileset = _scrlTileSet.Value;
        var (w, h) = EditorArt.Size(r, TextureSet.Tileset, tileset);
        if (w == 0)
        {
            return;
        }

        var sx = _scrlPictureX.Value * 32;
        var sy = _scrlPictureY.Value * 32;
        EditorArt.Draw(r, pic, TextureSet.Tileset, tileset, sx, sy, w - sx, h - sy);
        ApplyAutotileShape();
        var box = new Rectangle(pic.X + (_editorTileX * 32) - sx, pic.Y + (_editorTileY * 32) - sy, _editorTileWidth * 32, _editorTileHeight * 32);
        DrawSelectionBox(r, Rectangle.Intersect(box, pic));
    }

    /// <summary>VB6 selected an autotile's whole shape.</summary>
    private void ApplyAutotileShape()
    {
        (int W, int H)? shape = _scrlAutotile.Value switch
        {
            1 => (2, 3),
            2 => (1, 1),
            3 => (6, 3),
            4 => (2, 2),
            5 => (2, 3),
            _ => null,
        };
        if (shape is { } s)
        {
            (_editorTileWidth, _editorTileHeight) = s;
        }
    }

    /// <summary>VB6 <c>DrawSelectionBox</c>: the edges of <c>select.png</c> stretched round the rectangle.</summary>
    private static void DrawSelectionBox(Renderer r, Rectangle box)
    {
        if (box.Width <= 6 || box.Height <= 6)
        {
            return;
        }

        const MiscTexture t = MiscTexture.Selection;
        int x = box.X, y = box.Y, w = box.Width, h = box.Height;
        r.RenderTexture(t, x, y, 1, 1, 2, 2, 2, 2);
        r.RenderTexture(t, x + 2, y, 3, 1, w - 4, 2, 26, 2);
        r.RenderTexture(t, x + w - 2, y, 29, 1, 2, 2, 2, 2);
        r.RenderTexture(t, x, y + 2, 1, 3, 2, h - 4, 2, 26);
        r.RenderTexture(t, x + w - 2, y + 2, 29, 3, 2, h - 4, 2, 26);
        r.RenderTexture(t, x, y + h - 2, 1, 29, 2, 2, 2, 2);
        r.RenderTexture(t, x + w - 2, y + h - 2, 29, 29, 2, 2, 2, 2);
        r.RenderTexture(t, x + 2, y + h - 2, 3, 29, w - 4, 2, 26, 2);
    }

    // ---- Editing the map ----

    public void AfterFormsUpdate(double elapsedMs)
    {
        if (!Visible)
        {
            return;
        }

        var input = Context.Input;
        (_curX, _curY) = Context.Camera.ToTile(input.Mouse.X, input.Mouse.Y);
        var overWorld = !Host.IsOverUi(input.Mouse);
        if (_painting != 0)
        {
            input.MouseHandled = true;
            if (!(_painting == 1 ? input.LeftDown : input.RightDown))
            {
                _painting = 0;
            }
            else if ((_curX, _curY) != _lastPainted)
            {
                MouseDown(_painting, movedMouse: true);
            }
        }
        else if (overWorld && !input.MouseHandled && (input.LeftClicked || input.RightClicked))
        {
            _painting = input.LeftClicked ? 1 : 2;
            input.MouseHandled = true;
            MouseDown(_painting, movedMouse: false);
        }

        // VB6: T over the map picks the hovered tile's graphic on the chosen layer.
        if (overWorld && !input.KeyboardCaptured && input.Pressed(Keys.T))
        {
            EyeDropper();
        }

        if (_autotilesDirty)
        {
            _autotilesDirty = false;
            Context.Map?.OnMapLoaded();
        }
    }

    /// <summary>VB6 <c>MapEditorMouseDown</c>.</summary>
    private void MouseDown(int button, bool movedMouse)
    {
        _lastPainted = (_curX, _curY);
        if (!InBounds)
        {
            return;
        }

        var layer = CurrentLayer;
        var tile = Map.Tiles[_curX, _curY];
        if (button == 1)
        {
            if (_optLayers.Value)
            {
                if ((_editorTileWidth == 1 && _editorTileHeight == 1) || _scrlAutotile.Value != 0)
                {
                    SetTile(_curX, _curY, layer, multitile: false, _scrlAutotile.Value);
                }
                else
                {
                    SetTile(_curX, _curY, layer, multitile: true, 0);
                }
            }
            else if (_optAttribs.Value)
            {
                SetAttribute(tile);
            }
            else if (_optBlock.Value)
            {
                if (movedMouse)
                {
                    return;
                }

                // VB6 took the point within the tile from the screen position; the camera's offset is allowed for here.
                var mouse = Context.Input.Mouse;
                var x = mouse.X - Context.Camera.ToScreenX(_curX * 32);
                var y = mouse.Y - Context.Camera.ToScreenY(_curY * 32);
                for (var i = 1; i <= 4; i++)
                {
                    if (x >= DirArrows[i].X && x <= DirArrows[i].X + 8 && y >= DirArrows[i].Y && y <= DirArrows[i].Y + 8)
                    {
                        tile.DirBlock ^= (byte)(1 << i);
                        return;
                    }
                }
            }
        }
        else if (button == 2)
        {
            if (_optLayers.Value && layer > 0)
            {
                tile.Layers[layer] = default;
                tile.Autotile[layer] = 0;
                _autotilesDirty = true;
            }
            else if (_optAttribs.Value)
            {
                tile.Type = 0;
                tile.Data1 = tile.Data2 = tile.Data3 = 0;
            }
        }

        CacheResources();
    }

    /// <summary>VB6 <c>MapEditorSetTile</c>.</summary>
    private void SetTile(int x, int y, int layer, bool multitile, int autotile)
    {
        if (layer == 0)
        {
            return;
        }

        if (!multitile)
        {
            var tile = Map.Tiles[x, y];
            tile.Layers[layer] = new TileLayer { X = _editorTileX, Y = _editorTileY, Tileset = _scrlTileSet.Value };
            tile.Autotile[layer] = (byte)autotile;
        }
        else
        {
            for (var dy = 0; dy < _editorTileHeight; dy++)
            {
                for (var dx = 0; dx < _editorTileWidth; dx++)
                {
                    var tx = x + dx;
                    var ty = y + dy;
                    if (tx >= 0 && tx <= Map.MaxX && ty >= 0 && ty <= Map.MaxY)
                    {
                        var tile = Map.Tiles[tx, ty];
                        tile.Layers[layer] = new TileLayer { X = _editorTileX + dx, Y = _editorTileY + dy, Tileset = _scrlTileSet.Value };
                        tile.Autotile[layer] = 0;
                    }
                }
            }
        }

        _autotilesDirty = true;
    }

    /// <summary>The attribute part of VB6 <c>MapEditorMouseDown</c>: the chosen attribute with its dialog's values.</summary>
    private void SetAttribute(MapTile tile)
    {
        void Put(TileType type, int d1, int d2, int d3, string? d4)
        {
            tile.Type = (byte)type;
            tile.Data1 = d1;
            tile.Data2 = d2;
            tile.Data3 = d3;
            if (d4 is not null)
            {
                tile.Data4 = d4;
            }
        }

        if (_optBlocked.Value) tile.Type = (byte)TileType.Blocked;
        else if (_optWarp.Value) Put(TileType.Warp, _warpMap, _warpX, _warpY, string.Empty);
        else if (_optItem.Value) Put(TileType.Item, _itemNum, _itemValue, 0, string.Empty);
        else if (_optCTFRED.Value) Put(TileType.CtfRed, _itemNum, _itemValue, 0, "0");
        else if (_optCTFBlue.Value) Put(TileType.CtfBlue, _itemNum, _itemValue, 0, "0");
        else if (_optNpcAvoid.Value) Put(TileType.NpcAvoid, 0, 0, 0, string.Empty);
        else if (_optKey.Value) Put(TileType.Key, _keyNum, _keyTake, 0, string.Empty);
        else if (_optKeyOpen.Value) Put(TileType.KeyOpen, _keyOpenX, _keyOpenY, 0, string.Empty);
        else if (_optResource.Value) Put(TileType.Resource, _resourceNum, 0, 0, string.Empty);
        else if (_optDoor.Value) Put(TileType.Door, _warpMap, _warpX, _warpY, string.Empty);
        else if (_optNpcSpawn.Value) Put(TileType.NpcSpawn, _spawnNpcNum, _spawnNpcDir, 0, string.Empty);
        else if (_optShop.Value) Put(TileType.Shop, _shop, 0, 0, string.Empty);
        else if (_optBank.Value) Put(TileType.Bank, 0, 0, 0, string.Empty);
        else if (_optBankMember.Value) Put(TileType.BankMember, 0, 0, 0, string.Empty);
        else if (_optHeal.Value) Put(TileType.Heal, _healType, _healAmount, 0, string.Empty);
        else if (_optTrap.Value) Put(TileType.Trap, _healAmount, 0, 0, string.Empty);
        else if (_optSlide.Value) Put(TileType.Slide, _slideDir, 0, 0, string.Empty);
        else if (_optArena.Value) Put(TileType.Arena, _warpMap, _warpX, _warpY, null);

        // VB6 wrote the chosen sound into Data4 and then overwrote it with 0, so a sound tile never had a sound; it is kept.
        else if (_optSound.Value) Put(TileType.Sound, 0, 0, 0, _sound);
        else if (_optCraft.Value) Put(TileType.Craft, _craftType, 0, 0, "0");
        else if (_optEvent.Value) Put(TileType.Event, _eventIndex, 0, 0, "0");
        else if (_optThreshold.Value) Put(TileType.Threshold, 0, 0, 0, "0");
        else if (_optScripted.Value) Put(TileType.Scripted, _scriptNum, _scriptData2, _scriptData3, _scriptString);
        else if (_optSkillDoor.Value) Put(TileType.SkillDoor, _skillDoorSkill, _skillDoorLevel, 0, string.Empty);
        else if (_optGWarp.Value) Put(TileType.GuildWarp, _warpMap, _warpX, _warpY, string.Empty);
        else if (_optGCWarp.Value) Put(TileType.GuildCreateWarp, _warpMap, _warpX, _warpY, string.Empty);
        else if (_optMarket.Value) Put(TileType.Market, 0, 0, 0, string.Empty);
    }

    /// <summary>VB6 <c>CacheResources</c>: the resource nodes of the edited map.</summary>
    private void CacheResources()
    {
        var nodes = new List<MapResourceNode> { new() };
        for (var x = 0; x <= Map.MaxX; x++)
        {
            for (var y = 0; y <= Map.MaxY; y++)
            {
                if (Map.Tiles[x, y].Type == (byte)TileType.Resource)
                {
                    nodes.Add(new MapResourceNode { X = x, Y = y });
                }
            }
        }

        var found = nodes.Count - 1;
        if (found == 0)
        {
            nodes.Add(new MapResourceNode());
        }

        var resources = State.MapResources;
        resources.Nodes = nodes.ToArray();
        resources.Count = found;
        resources.Initialized = found > 0;
    }

    /// <summary>VB6 T key: the tile under the mouse on the chosen layer becomes the selection.</summary>
    private void EyeDropper()
    {
        var layer = CurrentLayer;
        if (!InBounds || layer == 0)
        {
            return;
        }

        var picked = Map.Tiles[_curX, _curY].Layers[layer];
        if (picked.Tileset > 0)
        {
            _scrlTileSet.Value = Math.Min(picked.Tileset, _scrlTileSet.Max);
            _editorTileX = picked.X;
            _editorTileY = picked.Y;
        }
        else
        {
            Client.Chat.AddText("There is nothing in this layer.", ChatColor.BrightRed);
        }
    }

    /// <summary>VB6 <c>MapEditorClearLayer</c>.</summary>
    private void ClearLayer()
    {
        var layer = CurrentLayer;
        if (layer == 0)
        {
            return;
        }

        MsgBoxYesNo("Are you sure you wish to clear this layer?", () =>
        {
            foreach (var tile in Map.Tiles)
            {
                tile.Layers[layer] = default;
            }

            _autotilesDirty = true;
        });
    }

    /// <summary>VB6 <c>MapEditorFillLayer</c>.</summary>
    private void FillLayer()
    {
        var layer = CurrentLayer;
        if (layer == 0)
        {
            return;
        }

        MsgBoxYesNo("Are you sure you wish to fill this layer?", () =>
        {
            foreach (var tile in Map.Tiles)
            {
                tile.Layers[layer] = new TileLayer { X = _editorTileX, Y = _editorTileY, Tileset = _scrlTileSet.Value };
                tile.Autotile[layer] = (byte)_scrlAutotile.Value;
            }

            _autotilesDirty = true;
        });
    }

    /// <summary>VB6 <c>MapEditorClearAttribs</c>.</summary>
    private void ClearAttribs() =>
        MsgBoxYesNo("Are you sure you wish to clear the attributes on this map?", () =>
        {
            foreach (var tile in Map.Tiles)
            {
                tile.Type = 0;
            }

            CacheResources();
        });

    /// <summary>VB6 <c>cmdRandomTile_Click</c> / <c>MapEditorPlaceRandomTile</c>.</summary>
    private void RandomTiles()
    {
        if (!_optLayers.Value)
        {
            return;
        }

        var layer = CurrentLayer;
        for (var x = 0; x <= Map.MaxX; x++)
        {
            for (var y = 0; y <= Map.MaxY; y++)
            {
                if (Random.Shared.Next(1, _scrlFrequency.Value + 1) >= Random.Shared.Next(1, 101))
                {
                    var multi = !(_editorTileWidth == 1 && _editorTileHeight == 1) && _scrlAutotile.Value == 0;
                    SetTile(x, y, layer, multi, multi ? 0 : _scrlAutotile.Value);
                }
            }
        }
    }

    // ---- Marks over the world ----

    public void DrawOverWorld(Renderer r)
    {
        if (!Visible)
        {
            return;
        }

        var camera = Context.Camera;
        for (var x = Math.Max(0, camera.ViewLeft); x <= Math.Min(Map.MaxX, camera.ViewRight); x++)
        {
            for (var y = Math.Max(0, camera.ViewTop); y <= Math.Min(Map.MaxY, camera.ViewBottom); y++)
            {
                if (_optBlock.Value)
                {
                    DrawDirection(r, x, y);
                }
                else if (_optAttribs.Value)
                {
                    DrawAttribute(r, x, y);
                }
            }
        }

        if (!_optBlock.Value && InBounds)
        {
            r.RenderTexture(MiscTexture.Selection, camera.ToScreenX(_curX * 32), camera.ToScreenY(_curY * 32), 0, 0, 32, 32, 32, 32);
        }

        // VB6: hold Alt to see each layer's tileset under the mouse.
        var input = Context.Input;
        if (InBounds && (input.Down(Keys.LeftAlt) || input.Down(Keys.RightAlt)))
        {
            var dy = 0;
            for (var i = 1; i <= MapLayerCount; i++)
            {
                dy += 16;
                r.RenderText($"Layer {i}: {Map.Tiles[_curX, _curY].Layers[i].Tileset}", input.Mouse.X, input.Mouse.Y + dy, VbColors.White);
            }
        }
    }

    /// <summary>VB6 <c>DrawDirection</c>.</summary>
    private void DrawDirection(Renderer r, int x, int y)
    {
        var sx = Context.Camera.ToScreenX(x * 32);
        var sy = Context.Camera.ToScreenY(y * 32);
        r.RenderTexture(MiscTexture.Direction, sx, sy, 0, 24, 32, 32, 32, 32);
        var block = Map.Tiles[x, y].DirBlock;
        for (var i = 1; i <= 4; i++)
        {
            var top = (block & (1 << i)) == 0 ? 8 : 16;
            r.RenderTexture(MiscTexture.Direction, sx + DirArrows[i].X, sy + DirArrows[i].Y, (i - 1) * 8, top, 8, 8, 8, 8);
        }
    }

    /// <summary>VB6 <c>DrawMapAttributes</c>.</summary>
    private void DrawAttribute(Renderer r, int x, int y)
    {
        var tile = Map.Tiles[x, y];
        var tx = Context.Camera.ToScreenX(x * 32) + 12;
        var ty = Context.Camera.ToScreenY(y * 32) + 9;
        void Text(string text, int colour, int dx = 0, int dy = 0) => r.RenderText(text, tx + dx, ty + dy, colour);
        void WithNumber(string first, int colour)
        {
            Text(first, colour, -8, -8);
            Text(tile.Data1.ToString(), colour, -8, 6);
        }

        var where = $"{tile.Data1},{tile.Data2},{tile.Data3}";
        switch ((TileType)tile.Type)
        {
            case TileType.Blocked: Text("B", VbColors.BrightRed); break;
            case TileType.Warp: Text("W", VbColors.BrightBlue); Text(where, VbColors.BrightBlue, -28, 14); break;
            case TileType.Item: WithNumber("I", VbColors.White); break;
            case TileType.NpcAvoid: Text("N", VbColors.White); break;
            case TileType.Key: Text("K", VbColors.White); break;
            case TileType.KeyOpen: Text("O", VbColors.White); break;
            case TileType.Resource: Text("R", VbColors.Green); break;
            case TileType.Door: Text("D", VbColors.Brown); break;
            case TileType.NpcSpawn: WithNumber("NPC", VbColors.Yellow); break;
            case TileType.Shop: WithNumber("SH", VbColors.BrightBlue); break;
            case TileType.Bank: Text("B", VbColors.Blue); break;
            case TileType.BankMember: Text("Bm", VbColors.Blue); break;
            case TileType.Heal: Text("H", VbColors.BrightGreen); break;
            case TileType.Trap: Text("T", VbColors.BrightRed); break;
            case TileType.Slide: Text("S", VbColors.BrightCyan); break;
            case TileType.Sound: Text("S", VbColors.Orange); break;
            case TileType.Craft: Text("C", VbColors.BrightGreen); break;
            case TileType.Event: WithNumber("Ev", VbColors.BrightBlue); break;
            case TileType.Arena: Text("A", VbColors.Black); Text(where, VbColors.Black, -28, 14); break;
            case TileType.Threshold: Text("TH", VbColors.BrightCyan); break;
            case TileType.CtfRed: Text("CTF-R", VbColors.Red); break;
            case TileType.CtfBlue: Text("CTF-B", VbColors.Blue); break;
            case TileType.Scripted: Text("ST", VbColors.Yellow); break;
            case TileType.SkillDoor: Text("SD", VbColors.Blue); break;
            case TileType.GuildWarp: Text("GW", VbColors.BrightCyan); Text(where, VbColors.BrightCyan, -28, 14); break;
            case TileType.GuildCreateWarp: Text("GCW", VbColors.BrightCyan); Text(where, VbColors.BrightCyan, -28, 14); break;
            case TileType.Market: Text("M", VbColors.BrightCyan); break;
        }
    }

    // ---- Attribute dialogs ----

    /// <summary>VB6 <c>ClearAttributeDialogue</c>, for every dialog (VB6 missed some, which stayed open under the next).</summary>
    private void ClearAttributeDialogue()
    {
        foreach (var c in Controls)
        {
            if (c.Parent == _picAttributes)
            {
                c.Visible = false;
            }
        }

        _picAttributes.Visible = false;
    }

    private void OpenDialog(VbControl dialog)
    {
        ClearAttributeDialogue();
        _picAttributes.Visible = true;
        dialog.Visible = true;
    }

    private void CloseDialog(VbControl dialog)
    {
        _picAttributes.Visible = false;
        dialog.Visible = false;
    }

    /// <summary>VB6 <c>optWarp_Click</c> (and door, arena and guild warps).</summary>
    private void OpenWarpDialog()
    {
        OpenDialog(_fraMapWarp);
        _scrlMapWarp.Max = MaxMaps;
        _scrlMapWarp.Value = 1;
        _scrlMapWarpX.Max = byte.MaxValue;
        _scrlMapWarpY.Max = byte.MaxValue;
        _scrlMapWarpX.Value = 0;
        _scrlMapWarpY.Value = 0;
        _lblMapWarp.Caption = "Map: " + _scrlMapWarp.Value;
        _lblMapWarpX.Caption = "X: 0";
        _lblMapWarpY.Caption = "Y: 0";
    }

    private string ItemName(int item) => item is > 0 and <= MaxItems ? Vb.Trim(State.Items.Definitions[item].Name) : string.Empty;

    private void WireAttributeDialogs()
    {
        _optWarp.Click += OpenWarpDialog;
        _optDoor.Click += OpenWarpDialog;
        _optArena.Click += OpenWarpDialog;
        _optGWarp.Click += OpenWarpDialog;
        _optGCWarp.Click += OpenWarpDialog;
        _optCraft.Click += () => OpenDialog(_fraCraftType);
        _optEvent.Click += () => OpenDialog(_fraEvent);
        _optHeal.Click += () => OpenDialog(_fraHeal);
        _optShop.Click += () => OpenDialog(_fraShop);
        _optSkillDoor.Click += () => OpenDialog(_fraSkillDoor);
        _optSlide.Click += () => OpenDialog(_fraSlide);
        _optSound.Click += () => OpenDialog(_fraSoundEffect);
        _optTrap.Click += () => OpenDialog(_fraTrap);
        _optThreshold.Click += ClearAttributeDialogue;
        _optCTFRED.Click += OpenCtfDialog;
        _optCTFBlue.Click += OpenCtfDialog;
        _optResource.Click += () =>
        {
            OpenDialog(_fraResource);
            _scrlResource.Max = MaxResources;
            _lblResource.Caption = "Resource: " + Vb.Trim(State.Resources[_scrlResource.Value].Name);
        };
        _optScripted.Click += () =>
        {
            OpenDialog(_sSTab1);
            _txtD2.Text = _txtD3.Text = _txtS1.Text = string.Empty;
        };
        _optNpcSpawn.Click += () =>
        {
            _lstNpc.Clear();
            for (var n = 1; n <= MaxMapNpcs; n++)
            {
                var npc = Map.Npcs[n];
                _lstNpc.AddItem(n + ": " + (npc is > 0 and <= MaxNpcs ? Vb.Trim(State.Npcs[npc].Name) : "No Npc"));
            }

            _scrlNpcDir.Value = 0;
            _lblNpcDir.Caption = "Direction: Up";
            _lstNpc.ListIndex = 0;
            OpenDialog(_fraNpcSpawn);
        };
        _optItem.Click += () =>
        {
            OpenDialog(_fraMapItem);
            _scrlMapItem.Max = MaxItems;
            _scrlMapItem.Value = 1;
            MapItemChanged();
        };
        _optKey.Click += () =>
        {
            OpenDialog(_fraMapKey);
            _scrlMapKey.Max = MaxItems;
            _scrlMapKey.Value = 1;
            _chkMapKey.Value = 1;
            _lblMapKey.Caption = "Item: " + ItemName(_scrlMapKey.Value);
        };
        _optKeyOpen.Click += () =>
        {
            OpenDialog(_fraKeyOpen);
            _scrlKeyX.Max = Map.MaxX;
            _scrlKeyY.Max = Map.MaxY;
            _scrlKeyX.Value = 0;
            _scrlKeyY.Value = 0;
            _lblKeyX.Caption = "X: 0";
            _lblKeyY.Caption = "Y: 0";
        };

        _cmdCraftType.Click += () => { _craftType = _cmbCraftType.ListIndex + 1; CloseDialog(_fraCraftType); };
        _cmdEvent.Click += () => { _eventIndex = _scrlEvent.Value; CloseDialog(_fraEvent); };
        _cmdHeal.Click += () => { _healType = _cmbHeal.ListIndex + 1; _healAmount = _scrlHeal.Value; CloseDialog(_fraHeal); };
        _cmdKeyOpen.Click += () => { _keyOpenX = _scrlKeyX.Value; _keyOpenY = _scrlKeyY.Value; CloseDialog(_fraKeyOpen); };
        _cmdMapItem.Click += () => { _itemNum = _scrlMapItem.Value; _itemValue = _scrlMapItemValue.Value; CloseDialog(_fraMapItem); };
        _cmdMapKey.Click += () => { _keyNum = _scrlMapKey.Value; _keyTake = _chkMapKey.Value; CloseDialog(_fraMapKey); };
        _cmdMapWarp.Click += () =>
        {
            _warpMap = _chkIsInstanced.Value == 1 ? _scrlMapWarp.Value | InstancedMapMask : _scrlMapWarp.Value;
            _warpX = _scrlMapWarpX.Value;
            _warpY = _scrlMapWarpY.Value;
            CloseDialog(_fraMapWarp);
        };
        _cmdNpcSpawn.Click += () => { _spawnNpcNum = _lstNpc.ListIndex + 1; _spawnNpcDir = _scrlNpcDir.Value; CloseDialog(_fraNpcSpawn); };
        _cmdOk.Click += () =>
        {
            _scriptNum = _scrlScript.Value;
            _scriptData2 = (int)Math.Clamp(Vb.Val(_txtD2.Text), int.MinValue, int.MaxValue);
            _scriptData3 = (int)Math.Clamp(Vb.Val(_txtD3.Text), int.MinValue, int.MaxValue);
            _scriptString = Vb.Trim(_txtS1.Text);
            CloseDialog(_sSTab1);
        };
        _cmdScriptCancel.Click += () =>
        {
            (_scriptNum, _scriptData2, _scriptData3, _scriptString) = (0, 0, 0, string.Empty);
            CloseDialog(_sSTab1);
        };
        _cmdReset.Click += () => _txtS1.Text = _txtD2.Text = _txtD3.Text = string.Empty;
        _cmdResourceOk.Click += () =>
        {
            if (_scrlResource.Value == 0)
            {
                MsgBox("you must select a resource!");
                return;
            }

            _resourceNum = _scrlResource.Value;
            CloseDialog(_fraResource);
        };
        _cmdShop.Click += () => { _shop = _cmbShop.ListIndex; CloseDialog(_fraShop); };
        _cmdSkillDoorOk.Click += () =>
        {
            _skillDoorSkill = _scrlSkillDoorSkillReq.Value;
            if (Vb.IsNumeric(_txtSkillDoorLvlReq.Text))
            {
                _skillDoorLevel = Vb.Long(_txtSkillDoorLvlReq.Text);
            }

            CloseDialog(_fraSkillDoor);
        };
        _cmdSlide.Click += () => { _slideDir = _cmbSlide.ListIndex; CloseDialog(_fraSlide); };
        _cmdSoundEffectOk.Click += () =>
        {
            _sound = _cmbSoundEffect.Text;
            CloseDialog(_fraSoundEffect);
        };
        _cmdTrap.Click += () => { _healAmount = _scrlTrap.Value; CloseDialog(_fraTrap); };
        _command2.Click += () =>
        {
            if (_scrlItem.Value <= 0)
            {
                MsgBox("You must select a Valid Item for a Flag !");
                return;
            }

            _itemNum = _scrlItem.Value;
            _itemValue = 1;
            _fraCTF.Visible = false;
        };
        _command3.Click += () => _fraCTF.Visible = false;

        _scrlEvent.Change += () =>
        {
            var v = _scrlEvent.Value;
            var name = v <= MaxEvents && State.Events.Definitions[v] is { } e ? Vb.Trim(e.Name) : string.Empty;
            _lblEvent.Caption = "Event: " + v + (name.Length > 0 ? " - " + name : string.Empty);
        };
        _scrlHeal.Change += () => _lblHeal.Caption = "Amount: " + _scrlHeal.Value;
        _scrlTrap.Change += () => _lblTrap.Caption = "Amount: " + _scrlTrap.Value;
        _scrlItem.Change += () => _lblItem.Caption = _scrlItem.Value > 0 ? ItemName(_scrlItem.Value) : "None";
        _scrlKeyX.Change += () => _lblKeyX.Caption = "X: " + _scrlKeyX.Value;
        _scrlKeyY.Change += () => _lblKeyY.Caption = "Y: " + _scrlKeyY.Value;
        _scrlScript.Change += () => _lblScript.Caption = "Script: " + _scrlScript.Value;
        _scrlSkillDoorSkillReq.Change += () =>
        {
            var v = _scrlSkillDoorSkillReq.Value;
            if (v >= 1 && v < SkillNames.Length)
            {
                _lblSkillDoorSkillReq.Caption = SkillNames[v];
            }
        };
        _scrlMapItem.Change += MapItemChanged;
        _scrlMapItemValue.Change += MapItemCaption;
        _scrlMapKey.Change += () => _lblMapKey.Caption = "Item: " + ItemName(_scrlMapKey.Value);
        _scrlMapWarp.Change += () => _lblMapWarp.Caption = "Map: " + _scrlMapWarp.Value;
        _scrlMapWarpX.Change += () => _lblMapWarpX.Caption = "X: " + _scrlMapWarpX.Value;
        _scrlMapWarpY.Change += () => _lblMapWarpY.Caption = "Y: " + _scrlMapWarpY.Value;
        _scrlNpcDir.Change += () =>
        {
            _lblNpcDir.Caption = _scrlNpcDir.Value switch
            {
                0 => "Direction: Up",
                1 => "Direction: Down",
                2 => "Direction: Left",
                _ => "Direction: Right",
            };
        };
        _scrlResource.Change += () => _lblResource.Caption = "Resource: " + Vb.Trim(State.Resources[Math.Clamp(_scrlResource.Value, 1, MaxResources)].Name);
        _picMapItem.Paint = (r, pic) => DrawItemPic(r, pic, _scrlMapItem.Value);
        _picMapKey.Paint = (r, pic) => DrawItemPic(r, pic, _scrlMapKey.Value);
    }

    private void OpenCtfDialog()
    {
        _scrlItem.Max = MaxItems;
        _fraCTF.Visible = true;
    }

    /// <summary>VB6 <c>scrlMapItem_Change</c>: an amount only for currency or stackable items.</summary>
    private void MapItemChanged()
    {
        var item = State.Items.Definitions[Math.Clamp(_scrlMapItem.Value, 1, MaxItems)];
        if (item.Type == (byte)ItemType.Currency || item.Stackable != 0)
        {
            _scrlMapItemValue.Enabled = true;
        }
        else
        {
            _scrlMapItemValue.Value = 1;
            _scrlMapItemValue.Enabled = false;
        }

        MapItemCaption();
    }

    private void MapItemCaption() => _lblMapItem.Caption = ItemName(_scrlMapItem.Value) + " x" + _scrlMapItemValue.Value;

    /// <summary>VB6 <c>EditorMap_DrawMapItem</c> / <c>EditorMap_DrawKey</c>.</summary>
    private void DrawItemPic(Renderer r, Rectangle pic, int item)
    {
        if (item is >= 1 and <= MaxItems)
        {
            EditorArt.Draw(r, pic, TextureSet.Item, State.Items.Definitions[item].Pic, 0, 0, 32, 32);
        }
    }
}
