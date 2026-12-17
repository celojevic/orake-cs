using Microsoft.Xna.Framework;
using Orake.Client.Graphics;
using Orake.Common.Game;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.DevSuite.Forms;

/// <summary>
/// VB6 <c>frmEditor_Events</c> with <c>EventEditorInit</c>/<c>Ok</c>/<c>Cancel</c>, <c>Events_SetSubEventType</c> and
/// <c>GetEventTypeName</c> (modEvents). A command's settings are written into its data values as the controls change;
/// values a command's type doesn't have are left alone (VB6 raised a subscript error).
/// </summary>
public sealed partial class EventEditorForm : VbForm, IEditorForm
{
    /// <summary>VB6 Form_Load: 9450 x 8835 twips.</summary>
    private const int VisibleWidth = 624, VisibleHeight = 566;

    private static readonly string[] Operators = [">=", "<=", ">", "<", "=", "><"];

    private static readonly string[] ColourNames =
    [
        "Black", "Blue", "Green", "Cyan", "Red", "Magenta", "Brown", "Grey", "Dark Grey", "Bright Blue", "Bright Green",
        "Bright Cyan", "Bright Red", "Pink", "Yellow", "White",
    ];

    private readonly ChangedRecords<EventDefinition> _changed;
    private int _editorIndex;

    /// <summary>The command being edited, 1-based (VB6 the form's <c>ListIndex</c>); 0 for none.</summary>
    private int _sub;

    private bool _loading;
    private int _renameType, _renameIndex;

    public EventEditorForm(DevSuiteHost host)
        : base(host, FormCaption, VisibleWidth, VisibleHeight)
    {
        InitializeComponent();
        _changed = new ChangedRecords<EventDefinition>(default, i => State.Events.Definitions[i], MaxEvents);

        // VB6 Form_Load moved the command dialogs over the event and sized the labelling panel to the form.
        Shift(_fraEditCommand, 224 - _fraEditCommand.Left, 152 - _fraEditCommand.Top);
        Shift(_fraCommands, 224 - _fraCommands.Left, 152 - _fraCommands.Top);
        _fraLabeling.Width = 609;
        _fraLabeling.Height = 513;

        _lstIndex.Click += Init;
        _txtSearch.Change += () => Vb.Search(_lstIndex, _txtSearch.Text);
        _cmdSave.Click += Save;
        _cmdCancel.Click += Cancel;
        _cmdDelete.Click += Delete;
        WireEvent();
        WireCommandList();
        WireCommandSettings();
        WireLabelling();
    }

    private EventDefinition Event => State.Events.Definitions[_editorIndex];

    /// <summary>The command being edited, when there is one.</summary>
    private SubEvent? Sub => _editorIndex > 0 && _sub > 0 && _sub < Event.SubEvents.Length ? Event.SubEvents[_sub] : null;

    private int SubCount => Math.Max(Event.SubEvents.Length - 1, 0);

    private void Shift(VbControl root, int dx, int dy)
    {
        foreach (var c in Controls)
        {
            for (var p = c; p is not null; p = p.Parent)
            {
                if (p == root)
                {
                    c.Left += dx;
                    c.Top += dy;
                    break;
                }
            }
        }
    }

    // ---- Opening, saving ----

    /// <summary>VB6 <c>Events_HandleEventEditor</c> with Form_Load's lists.</summary>
    public void Open()
    {
        FillLists();
        _lstIndex.Clear();
        for (var i = 1; i <= MaxEvents; i++)
        {
            _lstIndex.AddItem(i + ": " + Vb.Trim(State.Events.Definitions[i].Name));
        }

        _sub = 0;
        _fraEditCommand.Visible = false;
        _fraCommands.Visible = false;
        _fraLabeling.Visible = false;
        _fraGraphic.Visible = false;
        Show();
        _lstIndex.ListIndex = Math.Clamp((Host.StartIndex ?? 1) - 1, 0, MaxEvents - 1);
        Host.StartIndex = null;
    }

    protected override void OnCloseBox() => Cancel();

    /// <summary>VB6 <c>EventEditorOk</c>.</summary>
    private void Save()
    {
        _changed.Save(Client.Editors.SendSaveEvent);
        _sub = 0;
        Hide();
    }

    /// <summary>VB6 <c>EventEditorCancel</c> (which asked the server for every event again).</summary>
    private void Cancel()
    {
        _changed.Cancel();
        _sub = 0;
        Hide();
    }

    /// <summary>VB6 <c>cmdDelete_Click</c>.</summary>
    private void Delete()
    {
        if (_editorIndex < 1)
        {
            return;
        }

        _sub = 0;
        _changed.Mark(_editorIndex);
        Vb6Reset(Event);
        Vb.Rename(_lstIndex, _editorIndex, Vb.Trim(Event.Name));
        Init();
    }

    private static void Vb6Reset(EventDefinition e) => Common.Persistence.Vb6Binary.Read(Common.Persistence.Vb6Binary.Write(new EventDefinition()), e);

    /// <summary>Form_Load's lists (VB6 filled them each time the form was loaded).</summary>
    private void FillLists()
    {
        void Fill(VbComboBox box, IEnumerable<string> items)
        {
            box.Clear();
            foreach (var item in items)
            {
                box.AddItem(item);
            }
        }

        var operators = Operators;
        Fill(_cmbLevelReqOperator, operators);
        Fill(_cmbPlayerVarCompare, operators);
        Fill(_cmbVarReqOperator, operators);
        var items = Enumerable.Range(1, MaxItems).Select(i => Vb.Trim(State.Items.Definitions[i].Name)).ToList();
        Fill(_cmbHasItem, items);
        Fill(_cmbBranchItem, items);
        var switches = Enumerable.Range(1, MaxEventSwitches).Select(i => i + ". " + State.Events.SwitchNames[i]).ToList();
        Fill(_cmbSwitch, switches);
        Fill(_cmbPlayerSwitch, switches);
        Fill(_cmbBranchSwitch, switches);
        var variables = Enumerable.Range(1, MaxEventVariables).Select(i => i + ". " + State.Events.VariableNames[i]).ToList();
        Fill(_cmbVariable, variables);
        Fill(_cmbPlayerVar, variables);
        Fill(_cmbBranchVar, variables);
        var classes = Enumerable.Range(1, MaxClasses).Select(i => Vb.Trim(State.Classes[i].Name)).ToList();
        Fill(_cmbBranchClass, classes);
        Fill(_cmbChangeClass, classes);

        // VB6 added the spells to the class list by mistake, leaving the branch's spell list empty.
        var spells = Enumerable.Range(1, MaxSpells).Select(i => Vb.Trim(State.Spells[i].Name)).ToList();
        Fill(_cmbBranchSkill, spells);
        Fill(_cmbChangeSkills, spells);
        var npcs = Enumerable.Range(1, MaxMapNpcs).Select(i =>
        {
            var npc = State.Map.Npcs[i];
            return i + ". " + (npc is > 0 and <= MaxNpcs ? Vb.Trim(State.Npcs[npc].Name) : string.Empty);
        }).ToList();
        Fill(_cmbChatBubbleTarget, npcs);
        Fill(_cmbSpawnNPC, npcs);
        var stats = Enumerable.Range(1, StatCount).Select(i => ((Stat)i).ToString()).ToList();
        Fill(_cmbChangeStat, stats);
        Fill(_cmbChangeLevel, stats);
        Fill(_cmbPlaySound, EditorArt.Sounds(Context));
        Fill(_cmbPlayBGM, EditorArt.Music(Context));

        _scrlOpenShop.Max = MaxShops;
        _scrlGiveItemID.Max = MaxItems;
        _scrlPlayAnimationAnim.Max = MaxAnimations;
        _scrlWarpMap.Max = MaxMaps;
        _scrlMessageSprite.Max = Math.Max(0, R.Textures.Count(TextureSet.Character));
        _scrlFogData[0].Max = Math.Max(0, R.Textures.Count(TextureSet.Fog));
        _scrlGiveQuest.Max = MaxQuests;
        _scrlGraphic.Max = Math.Max(0, R.Textures.Count(TextureSet.Event));
    }

    // ---- The event ----

    /// <summary>VB6 <c>EventEditorInit</c>.</summary>
    private void Init()
    {
        if (!Visible || _lstIndex.ListIndex < 0)
        {
            return;
        }

        _editorIndex = _lstIndex.ListIndex + 1;
        _changed.Mark(_editorIndex);
        var e = Event;
        _loading = true;
        _txtName.Text = Vb.Trim(e.Name);
        _chkPlayerSwitch.Value = e.CheckSwitch == 0 ? 0 : 1;
        _chkPlayerVar.Value = e.CheckVariable == 0 ? 0 : 1;
        _chkHasItem.Value = e.CheckHasItem == 0 ? 0 : 1;
        _cmbPlayerSwitch.ListIndex = e.SwitchIndex;
        _cmbPlayerSwitchCompare.ListIndex = e.SwitchCompare;
        _cmbPlayerVar.ListIndex = e.VariableIndex;
        _cmbPlayerVarCompare.ListIndex = e.VariableCompare;
        _txtPlayerVariable.Text = e.VariableCondition.ToString();
        _cmbHasItem.ListIndex = e.HasItemIndex - 1;
        _cmbTrigger.ListIndex = e.Trigger;
        _chkWalkthrought.Value = e.WalkThrough == 0 ? 0 : 1;
        _chkAnimated.Value = e.Animated == 0 ? 0 : 1;
        _scrlCurGraphic.Value = 0;
        _scrlGraphic.Value = e.Graphic[0];
        _loading = false;
        ConditionsEnabled();
        GraphicCaption();
        PopulateSubEventList();
    }

    private void ConditionsEnabled()
    {
        _cmbHasItem.Enabled = _chkHasItem.Value != 0;
        _cmbPlayerSwitch.Enabled = _cmbPlayerSwitchCompare.Enabled = _chkPlayerSwitch.Value != 0;
        _cmbPlayerVar.Enabled = _txtPlayerVariable.Enabled = _cmbPlayerVarCompare.Enabled = _chkPlayerVar.Value != 0;
    }

    private void GraphicCaption() => _lblGraphic.Caption = "Sprite#" + _scrlCurGraphic.Value + ": " + _scrlGraphic.Value;

    private void WireEvent()
    {
        void OnEvent(Action<EventDefinition> set)
        {
            if (!_loading && _editorIndex > 0)
            {
                set(Event);
            }
        }

        _txtName.Change += () => OnEvent(e => e.Name = _txtName.Text);
        _chkHasItem.Click += () => { ConditionsEnabled(); OnEvent(e => e.CheckHasItem = (byte)_chkHasItem.Value); };
        _chkPlayerSwitch.Click += () => { ConditionsEnabled(); OnEvent(e => e.CheckSwitch = (byte)_chkPlayerSwitch.Value); };
        _chkPlayerVar.Click += () => { ConditionsEnabled(); OnEvent(e => e.CheckVariable = (byte)_chkPlayerVar.Value); };
        _chkWalkthrought.Click += () => OnEvent(e => e.WalkThrough = (byte)_chkWalkthrought.Value);
        _chkAnimated.Click += () => OnEvent(e => e.Animated = (byte)_chkAnimated.Value);
        _cmbHasItem.Click += () => OnEvent(e => e.HasItemIndex = _cmbHasItem.ListIndex + 1);
        _cmbPlayerSwitch.Click += () => OnEvent(e => e.SwitchIndex = _cmbPlayerSwitch.ListIndex);
        _cmbPlayerSwitchCompare.Click += () => OnEvent(e => e.SwitchCompare = (byte)Math.Max(0, _cmbPlayerSwitchCompare.ListIndex));
        _cmbPlayerVar.Click += () => OnEvent(e => e.VariableIndex = _cmbPlayerVar.ListIndex);
        _cmbPlayerVarCompare.Click += () => OnEvent(e => e.VariableCompare = (byte)Math.Max(0, _cmbPlayerVarCompare.ListIndex));
        _txtPlayerVariable.Change += () => OnEvent(e => e.VariableCondition = Vb.Long(_txtPlayerVariable.Text));
        _cmbTrigger.Click += () => OnEvent(e => e.Trigger = (byte)Math.Max(0, _cmbTrigger.ListIndex));
        _scrlGraphic.Change += () =>
        {
            OnEvent(e => e.Graphic[_scrlCurGraphic.Value] = _scrlGraphic.Value);
            GraphicCaption();
        };
        _scrlCurGraphic.Change += () =>
        {
            if (_editorIndex > 0)
            {
                _scrlGraphic.Value = Event.Graphic[_scrlCurGraphic.Value];
            }

            GraphicCaption();
        };
        _cmbGraphic.Click += () => _fraGraphic.Visible = true;
        _cmdGraphicClose.Click += () => _fraGraphic.Visible = false;

        // VB6 EditorEvent_DrawEvent: the top-left tile of the event graphic.
        _picGraphic.Paint = (r, pic) =>
        {
            r.Fill(pic, Color.Black);
            if (_scrlGraphic.Value >= 1)
            {
                EditorArt.Draw(r, pic, TextureSet.Event, _scrlGraphic.Value, 0, 0, 32, 32);
            }
        };
    }

    // ---- The command list ----

    /// <summary>VB6 <c>PopulateSubEventList</c>.</summary>
    private void PopulateSubEventList()
    {
        var keep = _lstSubEvents.ListIndex;
        _lstSubEvents.Clear();
        for (var i = 1; i <= SubCount; i++)
        {
            _lstSubEvents.AddItem(i + ": " + CommandName(Event, i));
        }

        _cmdSubEventRemove.Enabled = Event.HasSubEvents;

        // VB6 kept the selection unless it was the last row, and kept editing the old number either way.
        _lstSubEvents.ListIndex = keep < _lstSubEvents.ListCount ? keep : -1;
        _sub = _lstSubEvents.ListIndex + 1;
        MoveButtonsEnabled();
        PopulateSubEventConfig();
    }

    private void MoveButtonsEnabled()
    {
        _cmdSubEventDown.Enabled = _sub > 0 && _sub < _lstSubEvents.ListCount;
        _cmdSubEventUp.Enabled = _sub > 1 && _sub <= _lstSubEvents.ListCount;
    }

    private void WireCommandList()
    {
        _lstSubEvents.Click += () =>
        {
            _sub = _lstSubEvents.ListIndex + 1;
            MoveButtonsEnabled();
        };
        _lstSubEvents.DblClick += EditCommand;
        _cmdSubEventEdit.Click += EditCommand;
        _cmdSubEventAdd.Click += () => _fraCommands.Visible = true;
        _cmdAddOk.Click += () => _fraCommands.Visible = false;
        _cmdEditOk.Click += () =>
        {
            PopulateSubEventList();
            _fraEditCommand.Visible = false;
        };
        foreach (var button in _cmdCommand)
        {
            if (button is null)
            {
                continue;
            }

            var type = button.Index;
            button.Click += () => AddCommand(type);
        }

        _cmdSubEventRemove.Click += () =>
        {
            if (_sub < 1 || _sub > SubCount)
            {
                return;
            }

            var list = Event.SubEvents.ToList();
            list.RemoveAt(_sub);
            Event.SubEvents = list.Count > 1 ? list.ToArray() : [];
            PopulateSubEventList();
        };
        _cmdSubEventUp.Click += () => SwapCommands(_lstSubEvents.ListIndex + 1, _lstSubEvents.ListIndex);
        _cmdSubEventDown.Click += () => SwapCommands(_lstSubEvents.ListIndex + 1, _lstSubEvents.ListIndex + 2);
    }

    private void EditCommand()
    {
        if (_sub > 0 && _sub <= _lstSubEvents.ListCount)
        {
            _fraEditCommand.Visible = true;
            PopulateSubEventConfig();
        }
    }

    /// <summary>VB6 <c>cmdCommand_Click</c>: a command of the button's type goes on the end.</summary>
    private void AddCommand(int type)
    {
        if (_editorIndex < 1)
        {
            return;
        }

        var list = Event.SubEvents.Length > 0 ? Event.SubEvents.ToList() : [new SubEvent()];
        list.Add(new SubEvent());
        Event.SubEvents = list.ToArray();
        SetSubEventType(Event.SubEvents[^1], type);
        PopulateSubEventList();
        _fraCommands.Visible = false;
    }

    /// <summary>VB6 <c>cmdSubEventUp_Click</c>/<c>cmdSubEventDown_Click</c> (the selection stays on the row number).</summary>
    private void SwapCommands(int a, int b)
    {
        if (a < 1 || b < 1 || a > SubCount || b > SubCount)
        {
            return;
        }

        (Event.SubEvents[a], Event.SubEvents[b]) = (Event.SubEvents[b], Event.SubEvents[a]);
        PopulateSubEventList();
    }

    /// <summary>VB6 <c>Events_SetSubEventType</c>: the text lines and data values each type has.</summary>
    internal static void SetSubEventType(SubEvent sub, int type)
    {
        sub.Type = type;
        static string[] Texts(string[] a, int n)
        {
            var b = new string[n + 1];
            for (var i = 0; i <= n; i++)
            {
                b[i] = i < a.Length ? a[i] : string.Empty;
            }

            return b;
        }

        static int[] Datas(int[] a, int n)
        {
            var b = new int[n + 1];
            Array.Copy(a, b, Math.Min(a.Length, n + 1));
            return b;
        }

        (int Text, int Data) shape = (EventCommand)type switch
        {
            EventCommand.Message => (1, 1),
            EventCommand.Menu => (Math.Max(2, sub.Text.Length - 1), Math.Max(1, sub.Data.Length - 1)),
            EventCommand.OpenShop or EventCommand.MapRespawn or EventCommand.GoTo or EventCommand.ChangeSprite
                or EventCommand.ChangePK or EventCommand.SpawnNpc or EventCommand.ChangeClass or EventCommand.ChangeSex
                or EventCommand.SetAccess or EventCommand.CustomScript or EventCommand.GiveQuest => (0, 1),
            EventCommand.GiveItem or EventCommand.PlayAnimation or EventCommand.Warp or EventCommand.ChangeLevel
                or EventCommand.ChangeExp or EventCommand.ChangeVitals => (0, 3),
            EventCommand.Switch or EventCommand.ChangeSkill => (0, 2),
            EventCommand.Variable or EventCommand.OpenEvent or EventCommand.ChangeGraphic => (0, 4),
            EventCommand.AddText or EventCommand.ChatBubble => (1, 2),
            EventCommand.Branch => (0, 6),
            EventCommand.SpecialEffect => (0, 5),
            EventCommand.PlaySound or EventCommand.PlayBgm or EventCommand.PlayVideo => (1, 0),
            _ => (0, 0),
        };
        sub.Text = shape.Text > 0 ? Texts(sub.Text, shape.Text) : [];
        sub.Data = shape.Data > 0 ? Datas(sub.Data, shape.Data) : [];
    }

    /// <summary>VB6 <c>GetEventTypeName</c>.</summary>
    private string CommandName(EventDefinition e, int index)
    {
        var s = e.SubEvents[index];
        int D(int k) => k < s.Data.Length ? s.Data[k] : 0;
        string T(int k) => k < s.Text.Length ? Vb.Trim(s.Text[k]) : string.Empty;
        string Colour(int c) => c >= 0 && c < ColourNames.Length ? ColourNames[c] : string.Empty;
        return (EventCommand)s.Type switch
        {
            EventCommand.Message => "@Show Message: '" + T(1) + "'",
            EventCommand.Menu => "@Show Choices",
            EventCommand.Quit => "@Exit Event",
            EventCommand.OpenShop => "@Open Shop: " + D(1) + "-" + (D(1) is > 0 and <= MaxShops ? Vb.Trim(State.Items.Shops[D(1)].Name) : " None "),
            EventCommand.MapRespawn => "@Respawn Map: " + D(1),
            EventCommand.OpenBank => "@Open Bank",
            EventCommand.GiveItem => "@Change Item",
            EventCommand.ChangeLevel => "@Change Level",
            EventCommand.OpenBankMember => "@Open Bank Member",
            EventCommand.PlayAnimation => D(1) is > 0 and <= MaxAnimations
                ? "@Play Animation: " + D(1) + "." + Vb.Trim(State.Animations[D(1)].Name) + " {" + D(2) + ", " + D(3) + "}"
                : "@Play Animation: None {" + D(2) + ", " + D(3) + "}",
            EventCommand.Warp => "@Warp to: " + D(1) + " {" + D(2) + ", " + D(3) + "}",
            EventCommand.GoTo => "@GoTo: " + D(1),
            EventCommand.Switch => "@Change Switch: " + (D(1) + 1) + "." + SwitchName(D(1) + 1) + (D(2) == 1 ? " = True" : " = False"),
            EventCommand.Variable => "@Change Variable: ",
            EventCommand.AddText => D(2) switch
            {
                0 => "@Add text: '" + T(1) + "' {" + Colour(D(1)) + ", Player}",
                1 => "@Add text: '" + T(1) + "' {" + Colour(D(1)) + ", Map}",
                2 => "@Add text: '" + T(1) + "' {" + Colour(D(1)) + ", Global}",
                _ => string.Empty,
            },
            EventCommand.OpenMarket => "@Open Market",
            EventCommand.ChatBubble => "@Show chatbubble",
            EventCommand.Branch => "@Conditional branch",
            EventCommand.ChangeSkill => "@Change Spells",
            EventCommand.ChangeSprite => "@Change Sprite: " + D(1),
            EventCommand.ChangePK => D(1) switch { 0 => "@Change PK: NO", 1 => "@Change PK: YES", _ => string.Empty },
            EventCommand.SpawnNpc => D(1) is > 0 and <= MaxMapNpcs && State.Map.Npcs[D(1)] is > 0 and <= MaxNpcs
                ? "@Spawn NPC: " + Vb.Trim(State.Npcs[State.Map.Npcs[D(1)]].Name)
                : D(1) > 0 ? "@Spawn NPC: " : "@Spawn NPC: None",
            EventCommand.ChangeClass => D(1) is > 0 and <= MaxClasses ? "@Change Class: " + Vb.Trim(State.Classes[D(1)].Name) : "@Change Class: None",
            EventCommand.ChangeSex => D(1) switch { 0 => "@Change Sex: MALE", 1 => "@Change Sex: FEMALE", _ => string.Empty },
            EventCommand.ChangeExp => "@Change Exp",
            EventCommand.SpecialEffect => "@Special Effect",
            EventCommand.PlaySound => "@Play Sound: '" + T(1) + "'",
            EventCommand.PlayBgm => "@Play BGM: '" + T(1) + "'",
            EventCommand.StopSound => "@Stop Sound",
            EventCommand.FadeoutBgm => "@Fadeout BGM",
            EventCommand.SetAccess => "@Set Access: " + D(1),
            EventCommand.CustomScript => "@Custom Script: " + D(1),
            EventCommand.OpenEvent => D(3) switch
            {
                0 => "@Open Event: {" + D(1) + ", " + D(2) + "}",
                1 => "@Close Event: {" + D(1) + ", " + D(2) + "}",
                _ => string.Empty,
            },
            EventCommand.GiveQuest => D(1) is > 0 and <= MaxQuests
                ? "@Give Quest: " + Vb.Trim(State.Quests.Definitions[D(1)]?.Name)
                : "@Give Quest: None",
            EventCommand.Checkpoint => "@Set Checkpoint",
            EventCommand.ChangeGraphic => "@Change graphic: " + D(3) + " {" + D(1) + ", " + D(2) + "}",
            EventCommand.PlayVideo => "@Play Video",
            EventCommand.ChangeVitals => "@Change Vitals",
            _ => "Unknown",
        };
    }

    private string SwitchName(int i) => i is >= 1 and <= MaxEventSwitches ? State.Events.SwitchNames[i] : string.Empty;

    // ---- A command's settings ----

    private int Data(int k) => Sub is { } s && k < s.Data.Length ? s.Data[k] : 0;

    private void SetData(int k, int value)
    {
        if (!_loading && Sub is { } s && k < s.Data.Length)
        {
            s.Data[k] = value;
        }
    }

    private void SetText(int k, string value)
    {
        if (!_loading && Sub is { } s && k < s.Text.Length)
        {
            s.Text[k] = value;
        }
    }

    private string Text(int k) => Sub is { } s && k < s.Text.Length ? Vb.Trim(s.Text[k]) : string.Empty;

    private static void Pick(VbOption[] options, int index)
    {
        if (index >= 0 && index < options.Length && options[index] is { } o)
        {
            o.Value = true;
        }
    }

    private static void SetBar(VbScrollBar bar, int value) => bar.Value = Math.Clamp(value, bar.Min, bar.Max);

    private VbFrame[] CommandFrames =>
    [
        _fraPlayerText, _fraMenu, _fraOpenShop, _fraMapRespawn, _fraGiveItem, _fraAnimation, _fraMapWarp, _fraGoTo,
        _fraChangeSwitch, _fraChangeVariable, _fraAddText, _fraChatbubble, _fraBranch, _fraChangeSkill, _fraChangeSprite,
        _fraChangePK, _fraSpawnNPC, _fraChangeClass, _fraChangeSex, _fraSpecialEffect, _fraPlaySound, _fraPlayBGM,
        _fraSetAccess, _fraCustomScript, _fraOpenEvent, _fraChangeExp, _fraChangeGraphic, _fraPlayVideo, _fraChangeVitals,
        _fraGiveQuest, _fraChangeLevel,
    ];

    /// <summary>VB6 <c>PopulateSubEventConfig</c>: the edit dialog for the selected command.</summary>
    private void PopulateSubEventConfig()
    {
        if (!_fraEditCommand.Visible || Sub is not { } s)
        {
            return;
        }

        // VB6 HideMenus missed the map respawn, give quest and change level dialogs; every dialog is hidden here.
        foreach (var frame in CommandFrames)
        {
            frame.Visible = false;
        }

        SetSubEventType(s, s.Type);
        switch ((EventCommand)s.Type)
        {
            case EventCommand.Message:
                _txtPlayerText.Text = Text(1);
                SetBar(_scrlMessageSprite, Data(1));
                MessageSpriteCaption();
                _fraPlayerText.Visible = true;
                break;
            case EventCommand.Menu:
                _txtMenuQuery.Text = Text(1);
                _lstMenuOptions.Clear();
                for (var i = 2; i < s.Text.Length; i++)
                {
                    _lstMenuOptions.AddItem(Vb.Trim(s.Text[i]) + ": " + Data(i - 1));
                }

                _scrlMenuOptDest.Max = Math.Max(_scrlMenuOptDest.Min, SubCount);
                _fraMenu.Visible = true;
                break;
            case EventCommand.OpenShop:
                ClampData(1, 1, MaxShops);
                SetBar(_scrlOpenShop, Data(1));
                OpenShopCaption();
                _fraOpenShop.Visible = true;
                break;
            case EventCommand.MapRespawn:
                ClampData(1, 1, MaxMaps);
                SetBar(_scrlMapRespawnNum, Data(1));
                _lblMapRespawnNum.Caption = "Map #: " + _scrlMapRespawnNum.Value;
                _fraMapRespawn.Visible = true;
                break;
            case EventCommand.GiveItem:
                ClampData(1, 1, MaxItems);
                if (Data(2) < 1) s.Data[2] = 1;
                Pick(_optItemOperation, Data(3));
                SetBar(_scrlGiveItemID, Data(1));
                SetBar(_scrlGiveItemAmount, Data(2));
                GiveItemCaption();
                _lblGiveItemAmount.Caption = "Amount: " + _scrlGiveItemAmount.Value;
                _fraGiveItem.Visible = true;
                break;
            case EventCommand.PlayAnimation:
                ClampData(1, 1, MaxAnimations);
                SetBar(_scrlPlayAnimationAnim, Data(1));
                SetBar(_scrlPlayAnimationX, Data(2));
                SetBar(_scrlPlayAnimationY, Data(3));
                AnimationCaptions();
                _fraAnimation.Visible = true;
                break;
            case EventCommand.Warp:
                ClampData(1, 1, MaxMaps);
                SetBar(_scrlWarpMap, Data(1));
                SetBar(_scrlWarpX, Data(2));
                SetBar(_scrlWarpY, Data(3));
                WarpCaptions();
                _fraMapWarp.Visible = true;
                break;
            case EventCommand.GoTo:
                ClampData(1, 1, SubCount);
                _scrlGOTO.Max = Math.Max(_scrlGOTO.Min, SubCount);
                SetBar(_scrlGOTO, Data(1));
                _lblGOTO.Caption = "Goto: " + _scrlGOTO.Value;
                _fraGoTo.Visible = true;
                break;
            case EventCommand.Switch:
                _cmbSwitch.ListIndex = Data(1);
                _cmbPlayerSwitchSet.ListIndex = Data(2);
                _fraChangeSwitch.Visible = true;
                break;
            case EventCommand.Variable:
                _cmbVariable.ListIndex = Data(1);
                Pick(_optVariableAction, Data(2));
                VariableBoxesEnabled(Data(2));
                if (Data(2) == 3)
                {
                    _txtVariableData[1].Text = Data(3).ToString();
                    _txtVariableData[2].Text = Data(4).ToString();
                }
                else
                {
                    _txtVariableData[0].Text = Data(3).ToString();
                }

                _fraChangeVariable.Visible = true;
                break;
            case EventCommand.AddText:
                _txtAddText_Text.Text = Text(1);
                SetBar(_scrlAddText_Colour, Data(1));
                _lblAddText_Colour.Caption = "Color: " + ColourName(_scrlAddText_Colour.Value);
                Pick(_optChannel, Data(2));
                _fraAddText.Visible = true;
                break;
            case EventCommand.ChatBubble:
                _txtChatbubbleText.Text = Text(1);
                Pick(_optChatBubbleTarget, Data(1));
                _cmbChatBubbleTarget.Visible = Data(1) == 1;
                _cmbChatBubbleTarget.ListIndex = Data(2) - 1;
                _fraChatbubble.Visible = true;
                break;
            case EventCommand.Branch:
                _scrlPositive.Max = SubCount;
                _scrlNegative.Max = SubCount;
                SetBar(_scrlPositive, Data(3));
                SetBar(_scrlNegative, Data(4));
                _lblPositive.Caption = "Positive: " + _scrlPositive.Value;
                _lblNegative.Caption = "Negative: " + _scrlNegative.Value;
                Pick(_optCondition_Index, Data(1));
                BranchEnabled(Data(1));
                switch (Data(1))
                {
                    case 0:
                        _cmbBranchVar.ListIndex = Data(6);
                        _txtBranchVarReq.Text = Data(2).ToString();
                        _cmbVarReqOperator.ListIndex = Data(5);
                        break;
                    case 1:
                        _cmbBranchSwitch.ListIndex = Data(5);
                        _cmbBranchSwitchReq.ListIndex = Data(2);
                        break;
                    case 2:
                        _cmbBranchItem.ListIndex = Data(2) - 1;
                        break;
                    case 3:
                        _cmbBranchClass.ListIndex = Data(2) - 1;
                        break;
                    case 4:
                        _cmbBranchSkill.ListIndex = Data(2) - 1;
                        break;
                    case 5:
                        _cmbLevelReqOperator.ListIndex = Data(5);
                        _txtBranchLevelReq.Text = Data(2).ToString();
                        break;
                }

                _fraBranch.Visible = true;
                break;
            case EventCommand.ChangeSkill:
                _cmbChangeSkills.ListIndex = Data(1) - 1;
                Pick(_optChangeSkills, Data(2));
                _fraChangeSkill.Visible = true;
                break;
            case EventCommand.ChangeLevel:
                if (Data(1) < 1) s.Data[1] = 1;
                SetBar(_scrlChangeLevel, Data(1));
                _lblChangeLevel.Caption = "Level: " + _scrlChangeLevel.Value;
                _cmbChangeLevel.ListIndex = Data(2) - 1;
                Pick(_optLevelAction, Data(3));
                _fraChangeLevel.Visible = true;
                break;
            case EventCommand.ChangeSprite:
                SetBar(_scrlChangeSprite, Data(1));
                _lblChangeSprite.Caption = "Sprite: " + _scrlChangeSprite.Value;
                _fraChangeSprite.Visible = true;
                break;
            case EventCommand.ChangePK:
                Pick(_optChangePK, Data(1));
                _fraChangePK.Visible = true;
                break;
            case EventCommand.SpawnNpc:
                _cmbSpawnNPC.ListIndex = Data(1) - 1;
                _fraSpawnNPC.Visible = true;
                break;
            case EventCommand.ChangeClass:
                _cmbChangeClass.ListIndex = Data(1) - 1;
                _fraChangeClass.Visible = true;
                break;
            case EventCommand.ChangeSex:
                Pick(_optChangeSex, Data(1));
                _fraChangeSex.Visible = true;
                break;
            case EventCommand.ChangeExp:
                SetBar(_scrlChangeExp, Data(1));
                _lblChangeExp.Caption = "Exp: " + _scrlChangeExp.Value;
                _cmbChangeStat.ListIndex = Data(2) - 1;
                Pick(_optExpAction, Data(3));
                _fraChangeExp.Visible = true;
                break;
            case EventCommand.SpecialEffect:
                _cmbEffectType.ListIndex = Data(1);
                EffectFrames(Data(1));
                switch (Data(1))
                {
                    case 3:
                        for (var i = 0; i < 3; i++)
                        {
                            SetBar(_scrlFogData[i], Data(i + 2));
                        }

                        break;
                    case 4:
                        _cmbWeather.ListIndex = Data(2);
                        SetBar(_scrlWeatherIntensity, Data(3));
                        break;
                    case 5:
                        for (var i = 0; i < 4; i++)
                        {
                            SetBar(_scrlMapTintData[i], Data(i + 2));
                        }

                        break;
                }

                EffectCaptions();
                _fraSpecialEffect.Visible = true;
                break;
            case EventCommand.PlaySound:
                _cmbPlaySound.ListIndex = _cmbPlaySound.Items.LastIndexOf(Text(1));
                _fraPlaySound.Visible = true;
                break;
            case EventCommand.PlayBgm:
                _cmbPlayBGM.ListIndex = _cmbPlayBGM.Items.LastIndexOf(Text(1));
                _fraPlayBGM.Visible = true;
                break;
            case EventCommand.SetAccess:
                _cmbSetAccess.ListIndex = Data(1);
                _fraSetAccess.Visible = true;
                break;
            case EventCommand.CustomScript:
                SetBar(_scrlCustomScript, Data(1));
                _lblCustomScript.Caption = "Case: " + _scrlCustomScript.Value;
                _fraCustomScript.Visible = true;
                break;
            case EventCommand.OpenEvent:
                SetBar(_scrlOpenEventX, Data(1));
                SetBar(_scrlOpenEventY, Data(2));
                _lblOpenEventX.Caption = "X: " + _scrlOpenEventX.Value;
                _lblOpenEventY.Caption = "Y: " + _scrlOpenEventY.Value;
                Pick(_optOpenEventType, Data(3));
                _cmbOpenEventType.ListIndex = Data(4);
                _fraOpenEvent.Visible = true;
                break;
            case EventCommand.GiveQuest:
                SetBar(_scrlGiveQuest, Data(1));
                GiveQuestCaption();
                _fraGiveQuest.Visible = true;
                break;
            case EventCommand.ChangeGraphic:
                SetBar(_scrlChangeGraphicX, Data(1));
                SetBar(_scrlChangeGraphicY, Data(2));
                SetBar(_scrlChangeGraphic, Data(3));
                _lblChangeGraphicX.Caption = "X: " + _scrlChangeGraphicX.Value;
                _lblChangeGraphicY.Caption = "Y: " + _scrlChangeGraphicY.Value;
                _lblChangeGraphic.Caption = "Graphic#: " + _scrlChangeGraphic.Value;
                _cmbChangeGraphicType.ListIndex = Data(4);
                _fraChangeGraphic.Visible = true;
                break;
            case EventCommand.PlayVideo:
                _txtPlayVideo.Text = Text(1);
                _fraPlayVideo.Visible = true;
                break;
            case EventCommand.ChangeVitals:
                SetBar(_scrlChangeVitals, Data(1));
                _cmbChangeVitals.ListIndex = Data(2) - 1;
                VitalsCaption();
                Pick(_optVitalsAction, Data(3));
                _fraChangeVitals.Visible = true;
                break;
        }
    }

    private void ClampData(int k, int min, int max)
    {
        if (Sub is { } s && k < s.Data.Length && (s.Data[k] < min || s.Data[k] > max))
        {
            s.Data[k] = min;
        }
    }

    private static string ColourName(int c) => c >= 0 && c < ColourNames.Length ? ColourNames[c] : string.Empty;

    private void MessageSpriteCaption() =>
        _lblMessageSprite.Caption = _scrlMessageSprite.Value == 0 ? "Sprite: Player" : "Sprite: " + _scrlMessageSprite.Value;

    private void OpenShopCaption()
    {
        var v = _scrlOpenShop.Value;
        _lblOpenShop.Caption = "Open Shop: " + v + "-" + (v is > 0 and <= MaxShops ? Vb.Trim(State.Items.Shops[v].Name) : string.Empty);
    }

    private void GiveItemCaption()
    {
        var v = _scrlGiveItemID.Value;
        _lblGiveItemID.Caption = "Item: " + v + "-" + (v is > 0 and <= MaxItems ? Vb.Trim(State.Items.Definitions[v].Name) : string.Empty);
    }

    private void AnimationCaptions()
    {
        var v = _scrlPlayAnimationAnim.Value;
        _lblPlayAnimationAnim.Caption = "Animation: " + v + "-" + (v is > 0 and <= MaxAnimations ? Vb.Trim(State.Animations[v].Name) : string.Empty);
        _lblPlayAnimationX.Caption = _scrlPlayAnimationX.Value >= 0 ? "X: " + _scrlPlayAnimationX.Value : "X: Player's X Position";
        _lblPlayAnimationY.Caption = _scrlPlayAnimationY.Value >= 0 ? "Y: " + _scrlPlayAnimationY.Value : "Y: Player's Y Position";
    }

    private void WarpCaptions()
    {
        _lblWarpMap.Caption = "Map: " + _scrlWarpMap.Value;
        _lblWarpX.Caption = "X: " + _scrlWarpX.Value;
        _lblWarpY.Caption = "Y: " + _scrlWarpY.Value;
    }

    private void GiveQuestCaption()
    {
        var v = _scrlGiveQuest.Value;
        _lblGiveQuest.Caption = v > 0 ? "Give Quest: " + Vb.Trim(State.Quests.Definitions[Math.Min(v, MaxQuests)]?.Name) : "Give Quest: None";
    }

    private void VitalsCaption() =>
        _lblChangeVitals.Caption = (_cmbChangeVitals.ListIndex + 1) switch
        {
            1 => "Health: " + _scrlChangeVitals.Value,
            2 => "Mana: " + _scrlChangeVitals.Value,
            _ => _lblChangeVitals.Caption,
        };

    private void EffectFrames(int type)
    {
        _fraSetFog.Visible = type == 3;
        _fraSetWeather.Visible = type == 4;
        _fraMapOverlay.Visible = type == 5;
    }

    private void EffectCaptions()
    {
        string[] fog = ["Fog: ", "Fog Speed: ", "Fog Opacity: "];
        for (var i = 0; i < 3; i++)
        {
            _lblFogData[i].Caption = fog[i] + _scrlFogData[i].Value;
        }

        string[] tint = ["Red: ", "Green: ", "Blue: ", "Opacity: "];
        for (var i = 0; i < 4; i++)
        {
            _lblMapTintData[i].Caption = tint[i] + _scrlMapTintData[i].Value;
        }

        _lblWeatherIntensity.Caption = "Intensity: " + _scrlWeatherIntensity.Value;
    }

    private void VariableBoxesEnabled(int action)
    {
        _txtVariableData[0].Enabled = action is >= 0 and <= 2;
        _txtVariableData[1].Enabled = _txtVariableData[2].Enabled = action == 3;
    }

    /// <summary>VB6 <c>optCondition_Index_Click</c>: only the chosen condition's controls are enabled.</summary>
    private void BranchEnabled(int condition)
    {
        _cmbBranchVar.Enabled = _cmbVarReqOperator.Enabled = _txtBranchVarReq.Enabled = condition == 0;
        _cmbBranchSwitch.Enabled = _cmbBranchSwitchReq.Enabled = condition == 1;
        _cmbBranchItem.Enabled = condition == 2;
        _cmbBranchClass.Enabled = condition == 3;
        _cmbBranchSkill.Enabled = condition == 4;
        _cmbLevelReqOperator.Enabled = _txtBranchLevelReq.Enabled = condition == 5;
    }

    private void WireCommandSettings()
    {
        void Combo(VbComboBox box, int k, int offset = 0) => box.Click += () => SetData(k, box.ListIndex + offset);
        void Bar(VbScrollBar bar, int k, Action caption) => bar.Change += () =>
        {
            caption();
            SetData(k, bar.Value);
        };
        void Options(VbOption[] options, int k, Action<int>? also = null)
        {
            foreach (var o in options)
            {
                if (o is null)
                {
                    continue;
                }

                var index = o.Index;
                o.Click += () =>
                {
                    also?.Invoke(index);
                    SetData(k, index);
                };
            }
        }

        Combo(_cmbBranchClass, 2, 1);
        Combo(_cmbBranchItem, 2, 1);
        Combo(_cmbBranchSkill, 2, 1);
        Combo(_cmbBranchSwitch, 5);
        Combo(_cmbBranchSwitchReq, 2);
        Combo(_cmbBranchVar, 6);
        Combo(_cmbChangeClass, 1, 1);
        Combo(_cmbChangeLevel, 2, 1);
        Combo(_cmbChangeSkills, 1, 1);
        Combo(_cmbChangeStat, 2, 1);
        Combo(_cmbChatBubbleTarget, 2, 1);
        Combo(_cmbLevelReqOperator, 5);
        Combo(_cmbPlayerSwitchSet, 2);
        Combo(_cmbSetAccess, 1);
        Combo(_cmbSpawnNPC, 1, 1);
        Combo(_cmbSwitch, 1);
        Combo(_cmbVariable, 1);
        Combo(_cmbVarReqOperator, 5);
        Combo(_cmbWeather, 2);
        Combo(_cmbChangeGraphicType, 4);
        Combo(_cmbOpenEventType, 4);
        _cmbChangeVitals.Click += () =>
        {
            SetData(2, _cmbChangeVitals.ListIndex + 1);
            VitalsCaption();
        };
        _cmbEffectType.Click += () =>
        {
            EffectFrames(_cmbEffectType.ListIndex);
            SetData(1, _cmbEffectType.ListIndex);
        };
        _cmbPlayBGM.Click += () => SetText(1, Vb.Trim(_cmbPlayBGM.Text));
        _cmbPlaySound.Click += () => SetText(1, Vb.Trim(_cmbPlaySound.Text));

        Options(_optCondition_Index, 1, BranchEnabled);
        Options(_optExpAction, 3);
        Options(_optChangePK, 1);
        Options(_optChangeSex, 1);
        Options(_optChangeSkills, 2);
        Options(_optChannel, 2);
        Options(_optChatBubbleTarget, 1, i => _cmbChatBubbleTarget.Visible = i == 1);
        Options(_optItemOperation, 3);
        Options(_optLevelAction, 3);
        Options(_optOpenEventType, 3);
        Options(_optVariableAction, 2, VariableBoxesEnabled);
        Options(_optVitalsAction, 3);

        Bar(_scrlAddText_Colour, 1, () => _lblAddText_Colour.Caption = "Color: " + ColourName(_scrlAddText_Colour.Value));
        Bar(_scrlCustomScript, 1, () => _lblCustomScript.Caption = "Case: " + _scrlCustomScript.Value);
        for (var i = 0; i < 3; i++)
        {
            Bar(_scrlFogData[i], i + 2, EffectCaptions);
        }

        for (var i = 0; i < 4; i++)
        {
            Bar(_scrlMapTintData[i], i + 2, EffectCaptions);
        }

        Bar(_scrlWeatherIntensity, 3, EffectCaptions);
        Bar(_scrlGiveQuest, 1, GiveQuestCaption);
        Bar(_scrlChangeExp, 1, () => _lblChangeExp.Caption = "Exp: " + _scrlChangeExp.Value);
        Bar(_scrlGiveItemAmount, 2, () => _lblGiveItemAmount.Caption = "Amount: " + _scrlGiveItemAmount.Value);
        Bar(_scrlGiveItemID, 1, GiveItemCaption);
        Bar(_scrlGOTO, 1, () => _lblGOTO.Caption = "Goto: " + _scrlGOTO.Value);
        Bar(_scrlChangeLevel, 1, () => _lblChangeLevel.Caption = "Level: " + _scrlChangeLevel.Value);
        Bar(_scrlChangeSprite, 1, () => _lblChangeSprite.Caption = "Sprite: " + _scrlChangeSprite.Value);
        Bar(_scrlMapRespawnNum, 1, () => _lblMapRespawnNum.Caption = "Map #: " + _scrlMapRespawnNum.Value);
        Bar(_scrlMessageSprite, 1, MessageSpriteCaption);
        Bar(_scrlOpenEventX, 1, () => _lblOpenEventX.Caption = "X: " + _scrlOpenEventX.Value);
        Bar(_scrlOpenEventY, 2, () => _lblOpenEventY.Caption = "Y: " + _scrlOpenEventY.Value);
        Bar(_scrlOpenShop, 1, OpenShopCaption);
        Bar(_scrlPlayAnimationAnim, 1, AnimationCaptions);
        Bar(_scrlPlayAnimationX, 2, AnimationCaptions);
        Bar(_scrlPlayAnimationY, 3, AnimationCaptions);
        Bar(_scrlPositive, 3, () => _lblPositive.Caption = "Positive: " + _scrlPositive.Value);
        Bar(_scrlNegative, 4, () => _lblNegative.Caption = "Negative: " + _scrlNegative.Value);
        Bar(_scrlWarpMap, 1, WarpCaptions);
        Bar(_scrlWarpX, 2, WarpCaptions);
        Bar(_scrlWarpY, 3, WarpCaptions);
        Bar(_scrlChangeGraphicX, 1, () => _lblChangeGraphicX.Caption = "X: " + _scrlChangeGraphicX.Value);
        Bar(_scrlChangeGraphicY, 2, () => _lblChangeGraphicY.Caption = "Y: " + _scrlChangeGraphicY.Value);
        Bar(_scrlChangeGraphic, 3, () => _lblChangeGraphic.Caption = "Graphic#: " + _scrlChangeGraphic.Value);
        Bar(_scrlChangeVitals, 1, VitalsCaption);
        _scrlMenuOptDest.Change += () => _lblMenuOptDest.Caption = "Destination: " + _scrlMenuOptDest.Value;

        _txtAddText_Text.Change += () => SetText(1, Vb.Trim(_txtAddText_Text.Text));
        _txtChatbubbleText.Change += () => SetText(1, _txtChatbubbleText.Text);
        _txtMenuQuery.Change += () => SetText(1, _txtMenuQuery.Text);
        _txtPlayerText.Change += () => SetText(1, _txtPlayerText.Text);
        _txtPlayVideo.Change += () => SetText(1, _txtPlayVideo.Text);
        _txtBranchLevelReq.Change += () => SetData(2, Vb.Long(_txtBranchLevelReq.Text));
        _txtBranchVarReq.Change += () => SetData(2, Vb.Long(_txtBranchVarReq.Text));
        _txtVariableData[0].Change += () => SetData(3, Vb.Long(_txtVariableData[0].Text));
        _txtVariableData[1].Change += () => SetData(3, Vb.Long(_txtVariableData[1].Text));
        _txtVariableData[2].Change += () => SetData(4, Vb.Long(_txtVariableData[2].Text));

        // Menu choices: text line n + 1 and data value n are choice n.
        _lstMenuOptions.Click += () =>
        {
            var option = _lstMenuOptions.ListIndex + 1;
            if (Sub is not { } s || option < 1 || option >= s.Data.Length)
            {
                return;
            }

            _txtMenuOptText.Text = option + 1 < s.Text.Length ? Vb.Trim(s.Text[option + 1]) : string.Empty;
            if (s.Data[option] <= 0)
            {
                s.Data[option] = 1;
            }

            SetBar(_scrlMenuOptDest, s.Data[option]);
        };
        _cmdAddMenuOption.Click += () =>
        {
            if (Sub is not { } s)
            {
                return;
            }

            var count = s.Data.Length; // the new choice's number
            var data = new int[count + 1];
            Array.Copy(s.Data, data, s.Data.Length);
            data[count] = 1;
            s.Data = data;
            var text = new string[count + 2];
            for (var i = 0; i < text.Length; i++)
            {
                text[i] = i < s.Text.Length ? s.Text[i] : string.Empty;
            }

            s.Text = text;
            _lstMenuOptions.AddItem(": 1");
        };
        _cmdModifyMenuOption.Click += () =>
        {
            var option = _lstMenuOptions.ListIndex + 1;
            if (Sub is not { } s || option < 1 || option >= s.Data.Length || option + 1 >= s.Text.Length)
            {
                return;
            }

            s.Text[option + 1] = Vb.Trim(_txtMenuOptText.Text);
            s.Data[option] = _scrlMenuOptDest.Value;
            _lstMenuOptions.SetItem(option - 1, Vb.Trim(_txtMenuOptText.Text) + ": " + _scrlMenuOptDest.Value);
        };
        _cmdRemoveMenuOption.Click += () =>
        {
            // VB6 could not remove the last choice (Index < ListCount); any choice can be removed here.
            var option = _lstMenuOptions.ListIndex + 1;
            if (Sub is not { } s || option < 1 || option > _lstMenuOptions.ListCount || option >= s.Data.Length)
            {
                return;
            }

            var data = s.Data.ToList();
            data.RemoveAt(option);
            s.Data = data.ToArray();
            if (option + 1 < s.Text.Length)
            {
                var text = s.Text.ToList();
                text.RemoveAt(option + 1);
                s.Text = text.ToArray();
            }

            PopulateSubEventConfig();
        };
    }

    // ---- Switch and variable names ----

    private void WireLabelling()
    {
        _cmdSwitchesVariables.Click += () =>
        {
            _fraLabeling.Visible = true;
            FillNames();
        };
        _cmbLabel_Ok.Click += () =>
        {
            _fraLabeling.Visible = false;
            Client.EventSystem.SendSwitchesAndVariables();
        };
        _cmdLabel_Cancel.Click += () =>
        {
            _fraLabeling.Visible = false;
            Client.EventSystem.SendRequestSwitchesAndVariables();
        };
        _cmdRenameSwitch.Click += () => StartRename(2, _lstSwitches.ListIndex, MaxEventSwitches, "Editing Switch #", State.Events.SwitchNames);
        _cmdRenameVariable.Click += () => StartRename(1, _lstVariables.ListIndex, MaxEventVariables, "Editing Variable #", State.Events.VariableNames);
        _cmdRename_Ok.Click += () =>
        {
            var names = _renameType == 1 ? State.Events.VariableNames : _renameType == 2 ? State.Events.SwitchNames : null;
            if (names is not null && _renameIndex > 0 && _renameIndex < names.Length)
            {
                names[_renameIndex] = _txtRename.Text;
                EndRename();
            }

            FillNames();
        };
        _cmdRename_Cancel.Click += () =>
        {
            EndRename();
            FillNames();
        };
    }

    private void StartRename(int type, int listIndex, int max, string caption, string[] names)
    {
        if (listIndex < 0 || listIndex >= max)
        {
            return;
        }

        _fraRenaming.Visible = true;
        _lblEditing.Caption = caption + (listIndex + 1);
        _txtRename.Text = names[listIndex + 1];
        _renameType = type;
        _renameIndex = listIndex + 1;
    }

    private void EndRename()
    {
        _fraRenaming.Visible = false;
        _renameType = 0;
        _renameIndex = 0;
    }

    private void FillNames()
    {
        _lstSwitches.Clear();
        for (var i = 1; i <= MaxEventSwitches; i++)
        {
            _lstSwitches.AddItem(i + ". " + Vb.Trim(State.Events.SwitchNames[i]));
        }

        _lstSwitches.ListIndex = 0;
        _lstVariables.Clear();
        for (var i = 1; i <= MaxEventVariables; i++)
        {
            _lstVariables.AddItem(i + ". " + Vb.Trim(State.Events.VariableNames[i]));
        }

        _lstVariables.ListIndex = 0;
    }
}
