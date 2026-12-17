using Orake.Common.Game;
using Orake.Common.Persistence;
using Orake.Common.Text;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.DevSuite.Forms;

/// <summary>
/// VB6 <c>frmEditor_Quest</c> with <c>QuestEditorInit</c>/<c>Ok</c>/<c>Cancel</c>, <c>LoadTask</c> and the list updates
/// (modQuests). Opening a quest or task fills the controls without writing them back: VB6's <c>LoadTask</c> zeroed the
/// task fields its type doesn't use as it reset the bars.
/// </summary>
public sealed partial class QuestEditorForm : VbForm, IEditorForm
{
    private const int MaxLevels = 100;
    private const int GoSlay = 1, GoGather = 2, GoTalk = 3, GoReach = 4, GoGive = 5, GoKill = 6, GoTrain = 7, GoGet = 8;

    private static readonly string[] ExpStats =
    [
        "None", "Attack", "Archery", "Endurance", "Magic", "Woodcutting", "Mining", "Fishing", "Crafting", "Alchemy", "Cooking",
        "Smithing", "Gathering", "Kills", "Dungeon", "Slayer",
    ];

    private readonly ChangedRecords<QuestDefinition> _changed;
    private int _editorIndex;
    private bool _loading;

    public QuestEditorForm(DevSuiteHost host)
        : base(host, FormCaption, FormWidth, FormHeight)
    {
        InitializeComponent();
        _changed = new ChangedRecords<QuestDefinition>(DataRevision.Quest, QuestRecord, MaxQuests);

        // VB6 Form_Load.
        _scrlTotalTasks.Max = MaxQuestTasks;
        _scrlNPC.Max = MaxNpcs;
        _scrlItem.Max = MaxItems;
        _scrlMap.Max = MaxMaps;
        _scrlResource.Max = MaxResources;
        _scrlAmount.Max = byte.MaxValue;
        _scrlReqLevel.Max = MaxLevels;
        _scrlReqQuest.Max = MaxQuests;
        _scrlReqItem.Max = MaxItems;
        _scrlReqItemValue.Max = byte.MaxValue;
        _scrlGiveItem.Max = MaxItems;
        _scrlGiveItemValue.Max = byte.MaxValue;
        _scrlTakeItem.Max = MaxItems;
        _scrlTakeItemValue.Max = byte.MaxValue;
        _scrlExp.Max = short.MaxValue;
        _scrlItemRew.Max = MaxItems;
        _scrlItemRewValue.Max = byte.MaxValue;

        _cmdSave.Click += () =>
        {
            if (Vb.Trim(_txtName.Text).Length == 0)
            {
                MsgBox("Name required.");
                return;
            }

            _changed.Save(Client);
            Hide();
        };
        _cmdCancel.Click += Cancel;
        _cmdDelete.Click += Delete;
        _lstIndex.Click += Init;
        _txtSearch.Change += () => Vb.Search(_lstIndex, _txtSearch.Text);
        _txtName.LostFocus += () =>
        {
            if (_editorIndex == 0)
            {
                return;
            }

            Quest.Name = VbString.ToFixed(Vb.Trim(_txtName.Text), 30);
            Vb.Rename(_lstIndex, _editorIndex, Vb.Trim(Quest.Name));
        };

        for (var i = 0; i < _optShowFrame.Length; i++)
        {
            _optShowFrame[i].Click += ShowFrame;
        }

        _scrlExpStat.Change += () =>
        {
            var v = _scrlExpStat.Value;
            if (v is >= 0 and <= 15)
            {
                _lblExpStat.Caption = "Stat: " + ExpStats[v];
                Set(q => q.ExpType = (byte)v);
            }
        };
        _scrlTotalTasks.Change += () =>
        {
            _lblSelected.Caption = "Selected Task: " + _scrlTotalTasks.Value;
            LoadTask();
        };
        for (var i = 0; i < _optTask.Length; i++)
        {
            var order = i;
            _optTask[i].Click += () =>
            {
                if (_loading || !_optTask[order].Value)
                {
                    return;
                }

                Set(q => Task(q).Order = order);
                LoadTask();
            };
        }

        _txtExp.Change += ExpChanged;
        _txtQuestLog.Change += () => Set(q => q.QuestLog = VbString.ToFixed(Vb.Trim(_txtQuestLog.Text), 100));
        _txtTaskLog.Change += () => Set(q => Task(q).TaskLog = VbString.ToFixed(Vb.Trim(_txtTaskLog.Text), 100));
        _txtTaskSpeech.Change += () => Set(q => Task(q).Speech = VbString.ToFixed(Vb.Trim(_txtTaskSpeech.Text), 200));
        _txtTips.Change += () => Set(q => q.TipSpeech = VbString.ToFixed(Vb.Trim(_txtTips.Text), 200));
        for (var i = 1; i <= 3; i++)
        {
            var line = i;
            _txtSpeech[i].Change += () => Set(q => q.Speech[line] = VbString.ToFixed(Vb.Trim(_txtSpeech[line].Text), 200));
        }

        _chkRepeat.Click += () => Set(q => q.Repeat = _chkRepeat.Value == 1 ? 1 : 0);
        _chkEnd.Click += () => Set(q => Task(q).QuestEnd = _chkEnd.Value == 1);
        _scrlReqLevel.Change += () =>
        {
            _lblReqLevel.Caption = "Level: " + _scrlReqLevel.Value;
            Set(q => q.RequiredLevel = _scrlReqLevel.Value);
        };
        _scrlReqQuest.Change += () =>
        {
            var v = _scrlReqQuest.Value;
            var name = v is > 0 and <= MaxQuests ? Vb.Trim(State.Quests.Definitions[v]?.Name) : string.Empty;
            _lblReqQuest.Caption = "Quest: " + (name.Length > 0 ? name : "None");
            Set(q => q.RequiredQuest = v);
        };
        _scrlReqClass.Change += () =>
        {
            var v = _scrlReqClass.Value;
            _lblReqClass.Caption = v is < 1 or > MaxClasses ? "Class: 0" : $"Class: {v} ({Vb.Trim(State.Classes[v].Name)})";
        };
        _cmdReqClass.Click += () =>
        {
            var index = _lstReqClass.ListIndex + 1;
            var v = _scrlReqClass.Value;
            if (index == 0 || v is < 1 or > MaxClasses || Vb.Trim(State.Classes[v].Name).Length == 0)
            {
                return;
            }

            Set(q => q.RequiredClass[index] = v);
            UpdateClasses();
        };
        _cmdReqClassRemove.Click += () =>
        {
            var index = _lstReqClass.ListIndex + 1;
            if (index > 0)
            {
                Set(q => q.RequiredClass[index] = 0);
                UpdateClasses();
            }
        };

        ItemList(_lstReqItem, _scrlReqItem, _scrlReqItemValue, _lblReqItem, "Item Needed: ", _cmdReqItem, _cmdReqItemRemove, q => q.RequiredItem);
        ItemList(_lstGiveItem, _scrlGiveItem, _scrlGiveItemValue, _lblGiveItem, "Give Item on Start: ", _cmdGiveItem, _cmdGiveItemRemove, q => q.GiveItem);
        ItemList(_lstTakeItem, _scrlTakeItem, _scrlTakeItemValue, _lblTakeItem, "Take Item on the End: ", _cmdTakeItem, _cmdTakeItemRemove, q => q.TakeItem);
        ItemList(_lstItemRew, _scrlItemRew, _scrlItemRewValue, _lblItemRew, "Item Reward: ", _cmdItemRew, _cmdItemRewRemove, q => q.RewardItem);

        TaskBar(_scrlAmount, _lblAmount, "Amount: ", (t, v) => t.Amount = v);
        TaskBar(_scrlNPC, _lblNPC, "NPC: ", (t, v) => t.Npc = v);
        TaskBar(_scrlItem, _lblItem, "Item: ", (t, v) => t.Item = v);
        TaskBar(_scrlMap, _lblMap, "Map: ", (t, v) => t.Map = v);
        TaskBar(_scrlResource, _lblResource, "Resource: ", (t, v) => t.Resource = v);

        // VB6 showed none of the four pages until one was picked; open on the first.
        _optShowFrame[0].Value = true;
    }

    private QuestDefinition QuestRecord(int index) => State.Quests.Definitions[index] ??= new QuestDefinition();

    private QuestDefinition Quest => QuestRecord(_editorIndex);

    private QuestTask Task(QuestDefinition q) => q.Tasks[_scrlTotalTasks.Value];

    private void Set(Action<QuestDefinition> change)
    {
        if (!_loading && _editorIndex is > 0 and <= MaxQuests)
        {
            change(Quest);
        }
    }

    private void TaskBar(VbScrollBar bar, VbLabel label, string prefix, Action<QuestTask, int> set) => bar.Change += () =>
    {
        label.Caption = prefix + bar.Value;
        Set(q => set(Task(q), bar.Value));
    };

    /// <summary>The four item lists (required, given on start, taken at the end, rewards): pick a row, set or clear it.</summary>
    private void ItemList(VbListBox list, VbScrollBar item, VbScrollBar value, VbLabel label, string prefix, VbButton add, VbButton remove,
        Func<QuestDefinition, InventorySlot[]> slots)
    {
        void Caption() => label.Caption = $"{prefix}{item.Value} ({value.Value})";
        item.Change += Caption;
        value.Change += Caption;
        add.Click += () =>
        {
            var index = list.ListIndex + 1;
            var v = item.Value;
            if (index == 0 || v is < 1 or > MaxItems || Vb.Trim(State.Items.Definitions[v].Name).Length == 0)
            {
                return;
            }

            Set(q =>
            {
                slots(q)[index].ItemNum = v;
                slots(q)[index].Value = value.Value;
            });
            Fill(list, slots(Quest));
        };
        remove.Click += () =>
        {
            var index = list.ListIndex + 1;
            if (index == 0)
            {
                return;
            }

            Set(q =>
            {
                slots(q)[index].ItemNum = 0;
                slots(q)[index].Value = 1;
            });
            Fill(list, slots(Quest));
        };
    }

    /// <summary>VB6 <c>UpdateQuestGiveItems</c> and the like (the selected row is kept, as VB6's Clear lost it).</summary>
    private void Fill(VbListBox list, InventorySlot[] slots)
    {
        var selected = list.ListIndex;
        list.Clear();
        for (var i = 1; i <= MaxQuestItems; i++)
        {
            var slot = slots[i];
            list.AddItem(slot.ItemNum == 0 ? "-" : Vb.Trim(Vb.Trim(State.Items.Definitions[Math.Clamp(slot.ItemNum, 1, MaxItems)].Name) + ":" + slot.Value));
        }

        list.ListIndex = Math.Min(selected, list.Items.Count - 1);
    }

    /// <summary>VB6 <c>UpdateQuestClass</c>.</summary>
    private void UpdateClasses()
    {
        var selected = _lstReqClass.ListIndex;
        _lstReqClass.Clear();
        for (var i = 1; i <= QuestDefinition.MaxRequiredClasses; i++)
        {
            var c = Quest.RequiredClass[i];
            _lstReqClass.AddItem(c == 0 ? "-" : Vb.Trim(c <= MaxClasses ? State.Classes[c].Name : string.Empty));
        }

        _lstReqClass.ListIndex = Math.Min(selected, _lstReqClass.Items.Count - 1);
    }

    /// <summary>VB6 <c>optShowFrame_Click</c>.</summary>
    private void ShowFrame()
    {
        _fraGeneral.Visible = _optShowFrame[0].Value;
        _fraRequirements.Visible = _optShowFrame[1].Value;
        _fraRewards.Visible = _optShowFrame[2].Value;
        _fraTasks.Visible = _optShowFrame[3].Value;
    }

    /// <summary>VB6 <c>txtExp_Change</c>: a number from 0 to the Long maximum, else the box is put back.</summary>
    private void ExpChanged()
    {
        if (_loading || !_fraRewards.Visible || _editorIndex == 0)
        {
            return;
        }

        var text = _txtExp.Text;
        var value = Vb.IsNumeric(text) ? Math.Clamp(Vb.Val(text), 0, int.MaxValue) : 0;
        var exp = (int)Math.Round(value, MidpointRounding.ToEven);
        Quest.RewardExp = exp;
        _lblExp.Caption = "Exp Reward: " + exp;
        if (_txtExp.Text != Vb.Str(exp))
        {
            _txtExp.Text = Vb.Str(exp);
        }
    }

    /// <summary>VB6 <c>HandleQuestEditor</c>.</summary>
    public void Open()
    {
        _lstIndex.Clear();
        for (var i = 1; i <= MaxQuests; i++)
        {
            _lstIndex.AddItem(i + ": " + Vb.Trim(State.Quests.Definitions[i]?.Name));
        }

        Show();
        _lstIndex.ListIndex = Math.Clamp((Host.StartIndex ?? 1) - 1, 0, MaxQuests - 1);
        Host.StartIndex = null;
    }

    protected override void OnCloseBox() => Cancel();

    /// <summary>VB6 <c>QuestEditorInit</c>.</summary>
    private void Init()
    {
        if (!Visible || _lstIndex.ListIndex < 0)
        {
            return;
        }

        _editorIndex = _lstIndex.ListIndex + 1;
        _changed.Mark(_editorIndex);
        var q = Quest;
        if (q.ExpType > 12)
        {
            q.ExpType = 0;
        }

        _loading = true;
        try
        {
            _txtName.Text = Vb.Trim(q.Name);
            _chkRepeat.Value = q.Repeat == 1 ? 1 : 0;
            _txtQuestLog.Text = Vb.Trim(q.QuestLog);
            for (var i = 1; i <= 3; i++)
            {
                _txtSpeech[i].Text = Vb.Trim(q.Speech[i]);
            }

            _txtTips.Text = Vb.Trim(q.TipSpeech);
            _scrlReqLevel.Value = q.RequiredLevel;
            _scrlReqQuest.Value = q.RequiredQuest;
            _scrlReqClass.Value = q.RequiredClass[QuestDefinition.MaxRequiredClasses];
            _txtExp.Text = Vb.Str(q.RewardExp);
            _lblExp.Caption = "Exp Reward: " + q.RewardExp;
            _scrlExpStat.Value = q.ExpType;
            _lblExpStat.Caption = "Stat: " + ExpStats[q.ExpType];
            Fill(_lstGiveItem, q.GiveItem);
            Fill(_lstTakeItem, q.TakeItem);
            Fill(_lstItemRew, q.RewardItem);
            Fill(_lstReqItem, q.RequiredItem);
            UpdateClasses();
            _scrlTotalTasks.Value = 1;
            _lblSelected.Caption = "Selected Task: 1";
            var reqQuest = q.RequiredQuest is > 0 and <= MaxQuests ? Vb.Trim(State.Quests.Definitions[q.RequiredQuest]?.Name) : string.Empty;
            _lblReqLevel.Caption = "Level: " + _scrlReqLevel.Value;
            _lblReqQuest.Caption = "Quest: " + (reqQuest.Length > 0 ? reqQuest : "None");
        }
        finally
        {
            _loading = false;
        }

        LoadTask();
    }

    /// <summary>VB6 <c>LoadTask</c>: shows the selected task and enables the fields its type uses.</summary>
    private void LoadTask()
    {
        if (_editorIndex == 0)
        {
            return;
        }

        var task = Task(Quest);
        var wasLoading = _loading;
        _loading = true;
        try
        {
            if (task.Order is >= 0 and <= 8)
            {
                _optTask[task.Order].Value = true;
            }

            _txtTaskLog.Text = Vb.Trim(task.TaskLog);
            _chkEnd.Value = task.QuestEnd ? 1 : 0;
            var order = task.Order;
            var npc = order is GoSlay or GoTalk or GoGive or GoGet;
            var item = order is GoGather or GoGive or GoGet;
            var amount = order is GoSlay or GoGather or GoGive or GoKill or GoTrain or GoGet;
            var map = order == GoReach;
            var resource = order == GoTrain;
            var speech = order is >= GoSlay and <= GoGet;
            _scrlNPC.Enabled = npc;
            _scrlItem.Enabled = item;
            _scrlAmount.Enabled = amount;
            _scrlMap.Enabled = map;
            _scrlResource.Enabled = resource;
            _txtTaskSpeech.Enabled = speech;
            _scrlNPC.Value = npc ? task.Npc : 0;
            _scrlItem.Value = item ? task.Item : 0;
            _scrlAmount.Value = amount ? task.Amount : 0;
            _scrlMap.Value = map ? task.Map : 0;
            _scrlResource.Value = resource ? task.Resource : 0;
            _txtTaskSpeech.Text = speech ? Vb.Trim(task.Speech) : string.Empty;
            _lblNPC.Caption = "NPC: " + _scrlNPC.Value;
            _lblItem.Caption = "Item: " + _scrlItem.Value;
            _lblAmount.Caption = "Amount: " + _scrlAmount.Value;
            _lblMap.Caption = "Map: " + _scrlMap.Value;
            _lblResource.Caption = "Resource: " + _scrlResource.Value;
        }
        finally
        {
            _loading = wasLoading;
        }
    }

    /// <summary>VB6 <c>cmdDelete_Click</c> (<c>ClearQuest</c>).</summary>
    private void Delete()
    {
        if (_editorIndex == 0)
        {
            return;
        }

        Vb6Binary.Read(Vb6Binary.Write(new QuestDefinition()), Quest);
        Quest.Name = VbString.ToFixed(string.Empty, 30);
        Vb.Rename(_lstIndex, _editorIndex, Vb.Trim(Quest.Name));
        Init();
    }

    private void Cancel()
    {
        _changed.Cancel();
        _editorIndex = 0;
        Hide();
    }
}
