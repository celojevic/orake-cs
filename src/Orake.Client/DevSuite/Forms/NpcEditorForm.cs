using System.Globalization;
using Orake.Client.Graphics;
using Orake.Common.Game;
using Orake.Common.Persistence;
using Orake.Common.Text;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.DevSuite.Forms;

/// <summary>VB6 <c>frmEditor_NPC</c> with <c>NpcEditorInit</c>/<c>Ok</c>/<c>Cancel</c> and <c>EditorNpc_DrawSprite</c>.</summary>
public sealed partial class NpcEditorForm : VbForm, IEditorForm
{
    private static readonly string[] Elements = ["None", "Fire", "Ice", "Electric", "Life", "Death", "Earth", "Water", "Sand"];
    private static readonly string[] StatPrefixes = ["", "Atk: ", "Arch: ", "End: ", "Sorc: "];

    private static readonly string[] StatReqPrefixes =
    [
        "", "Atk: ", "Arch: ", "End: ", "Sorc: ", "Wc: ", "Mine: ", "Fish: ", "Craft: ", "Alch: ", "Cook: ", "Smith: ", "Gath: ",
        "Kills: ", "Du: ", "Slay: ",
    ];

    private readonly ChangedRecords<NpcDefinition> _changed;

    /// <summary>Puts each bar's caption in step with its value (VB6 got this from loading the form fresh each time).</summary>
    private readonly List<Action> _captions = [];

    private int _editorIndex;
    private int _spellIndex;
    private bool _settingChance;

    public NpcEditorForm(DevSuiteHost host)
        : base(host, FormCaption, FormWidth, FormHeight)
    {
        InitializeComponent();
        _changed = new ChangedRecords<NpcDefinition>(DataRevision.Npc, i => State.Npcs[i], MaxNpcs);

        // VB6 Form_Load.
        _scrlSprite.Max = R.Textures.Count(TextureSet.Character);
        _scrlAnimation.Max = MaxAnimations;
        _scrlDrop.Max = MaxNpcDrops;
        _scrlProjectilePic.Max = R.Textures.Count(TextureSet.Projectile);
        _scrlEvent.Max = MaxEvents;
        _scrlQuest.Max = MaxQuests;

        _cmdSave.Click += () =>
        {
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

            Npc.Name = VbString.ToFixed(Vb.Trim(_txtName.Text), NameLength);
            Vb.Rename(_lstIndex, _editorIndex, Vb.Trim(Npc.Name));
        };
        _cmbBehaviour.Click += () => Combo(_cmbBehaviour, (n, v) => n.Behaviour = (byte)v);
        _cmbMoral.Click += () => Combo(_cmbMoral, (n, v) => n.Moral = (byte)v);
        _cmbSound.Click += () => Set(n => n.Sound = VbString.ToFixed(_cmbSound.ListIndex >= 0 ? _cmbSound.Text : "None.", NameLength));
        _chkIsBoss.Click += () => Set(n => n.IsBoss = (byte)_chkIsBoss.Value);
        _chkAni.Click += () => Set(n => n.Animated = (byte)_chkAni.Value);
        _chkQuest.Click += () => Set(n => n.Quest = (byte)_chkQuest.Value);
        _chkDay.Click += () => Set(n => n.SpawnAtDay = (byte)_chkDay.Value);
        _chkNight.Click += () => Set(n => n.SpawnAtNight = (byte)_chkNight.Value);

        Bar(_scrlAnimation, v => _lblAnimation.Caption = "Anim: " + (v == 0 ? "None" : Vb.Trim(State.Animations[v].Name)), (n, v) => n.Animation = v);
        Bar(_scrlElement, v => _lblElement.Caption = "Element: " + (v is >= 0 and < 9 ? Elements[v] : string.Empty), (n, v) => n.Element = (byte)v);
        Bar(_scrlEvent, v => _lblEvent.Caption = "Event: " + (v > 0 ? EventName(v) : "None"), (n, v) => n.Event = v);
        Bar(_scrlSprite, v => _lblSprite.Caption = "Sprite: " + v, (n, v) => n.Sprite = v);
        Bar(_scrlRange, v => _lblRange.Caption = "Range: " + v, (n, v) => n.Range = (byte)v);
        Bar(_scrlNum, v =>
        {
            _lblNum.Caption = "Num: " + v;
            _lblItemName.Caption = "Item: " + (v > 0 && v <= MaxItems ? Vb.Trim(State.Items.Definitions[v].Name) : string.Empty);
        }, (n, v) => n.DropItem[_scrlDrop.Value] = v);
        Bar(_scrlValue, v => _lblValue.Caption = "Value: " + v, (n, v) => n.DropItemValue[_scrlDrop.Value] = (short)v);
        Bar(_scrlStage2NPC, v => _lblStage2NPC.Caption = v > 0 ? Vb.Trim(State.Npcs[Math.Min(v, MaxNpcs)].Name) : "NONE", (n, v) => n.Stage2Npc = v);
        Bar(_scrlStage2NPC2, v => _lblStage2NPC2.Caption = v > 0 ? "Map Npc #: " + v : "NONE", (n, v) => n.Stage2Npc2 = v);
        Bar(_scrlTailleFX, v => _lblTailleFX.Caption = "Width(face): " + (v + 1), (n, v) => n.TailleFX = (byte)v);
        Bar(_scrlTaillePX, v => _lblTaillePX.Caption = "Width(Profil): " + (v + 1), (n, v) => n.TaillePX = (byte)v);
        Bar(_scrlTailleFY, v => _lblTailleFY.Caption = "Height(face): " + (v + 1), (n, v) => n.TailleFY = (byte)v);
        Bar(_scrlTaillePY, v => _lblTaillePY.Caption = "Height(Profil): " + (v + 1), (n, v) => n.TaillePY = (byte)v);
        Bar(_scrlPDef, v => _lblPDef.Caption = "PDef: " + v, (n, v) => n.PDef = v);
        Bar(_scrlMDef, v => _lblMDef.Caption = "MDef: " + v, (n, v) => n.MDef = v);
        Bar(_scrlRDef, v => _lblRDef.Caption = "RDef: " + v, (n, v) => n.RDef = v);
        Bar(_scrlA, v => _lblA.Caption = "Alpha: " + (255 - v), (n, v) => n.A = (byte)v);
        Bar(_scrlR, v => _lblR.Caption = "Red: " + (255 - v), (n, v) => n.R = (byte)v);
        Bar(_scrlG, v => _lblG.Caption = "Green: " + (255 - v), (n, v) => n.G = (byte)v);
        Bar(_scrlB, v => _lblB.Caption = "Blue: " + (255 - v), (n, v) => n.B = (byte)v);
        Bar(_scrlQuest, v => _chkQuest.Caption = "Quest: " + (v > 0 ? QuestName(v) : "None"), (n, v) => n.QuestNum = v);
        Bar(_scrlProjectilePic, v => _lblProjectilePic.Caption = "Pic: " + v, (n, v) => n.Projectile = v);
        Bar(_scrlProjectileRange, v => _lblProjectileRange.Caption = "Range: " + v, (n, v) => n.ProjectileRange = (byte)v);
        Bar(_scrlProjectileRotation, v => _lblProjectileRotation.Caption = "Rotation: " + (v / 2.0).ToString(CultureInfo.InvariantCulture), (n, v) => n.Rotation = (short)v);
        Bar(_scrlSpell, v =>
        {
            _lblSpellNum.Caption = "Num: " + v;
            _lblSpellName.Caption = "Spell: " + (v > 0 && v <= MaxSpells ? Vb.Trim(State.Spells[v].Name) : "None");
        }, (n, v) => n.Spells[_spellIndex] = v);
        for (var i = 1; i <= 4; i++)
        {
            var stat = i;
            Bar(_scrlStat[i], v => _lblStat[stat].Caption = StatPrefixes[stat] + v, (n, v) => n.Stats[stat] = (byte)v);
        }

        for (var i = 1; i <= 15; i++)
        {
            var stat = i;
            Bar(_scrlStatReq[i], v => _lblStatReq[stat].Caption = StatReqPrefixes[stat] + v, (n, v) => n.StatReq[stat] = (byte)v);
        }

        // VB6 scrlDrop_Change / scrlSpellNum_Change: the slot bars show that slot's values.
        _scrlDrop.Change += () =>
        {
            _fraDrop.Caption = "Drop - " + _scrlDrop.Value;
            if (_editorIndex == 0)
            {
                return;
            }

            _txtChance.Text = Chance(Npc.DropChance[_scrlDrop.Value]);
            _scrlNum.Value = Npc.DropItem[_scrlDrop.Value];
            _scrlValue.Value = Npc.DropItemValue[_scrlDrop.Value];
        };
        _scrlSpellNum.Change += () =>
        {
            _spellIndex = _scrlSpellNum.Value;
            _fraSpell.Caption = "Spell - " + _spellIndex;
            if (_editorIndex > 0 && _spellIndex is >= 1 and <= MaxNpcSpells)
            {
                _scrlSpell.Value = Npc.Spells[_spellIndex];
            }
        };

        _txtAttackSay.Change += () =>
        {
            if (Vb.Trim(_txtAttackSay.Text).Length > 0)
            {
                Set(n => n.AttackSay = VbString.ToFixed(Vb.Trim(_txtAttackSay.Text), 100));
            }
        };
        _txtChance.Change += ChanceChanged;
        _txtDamage.Change += () => NumberField(_txtDamage, int.MaxValue, (n, v) => n.Damage = v);
        _txtHP.Change += () => NumberField(_txtHP, int.MaxValue, (n, v) => n.Hp = v);
        _txtLevel.Change += () => NumberField(_txtLevel, int.MaxValue, (n, v) => n.Level = v);
        _txtEventTrigger.Change += () =>
        {
            if (_txtEventTrigger.Text.Length == 0)
            {
                return;
            }

            if (Vb.Val(_txtEventTrigger.Text) > MaxEvents)
            {
                _txtEventTrigger.Text = Vb.Str(MaxEvents);
            }

            Set(n => n.TriggerEvent = Vb.Long(_txtEventTrigger.Text));
        };
        _txtSpawnSecs.Change += () =>
        {
            if (_txtSpawnSecs.Text.Length == 0)
            {
                return;
            }

            if (Vb.Val(_txtSpawnSecs.Text) > int.MaxValue)
            {
                _txtSpawnSecs.Text = Vb.Str(int.MaxValue);
            }

            Set(n => n.SpawnSecs = Vb.Long(_txtSpawnSecs.Text));
        };
        _picSprite.Paint = (r, pic) => EditorArt.Draw(r, pic, TextureSet.Character, _scrlSprite.Value, 32 * 2, 0, 32, 32,
            color: EditorArt.Tint(_scrlA.Value, _scrlR.Value, _scrlG.Value, _scrlB.Value));
    }

    private NpcDefinition Npc => State.Npcs[_editorIndex];

    private void Set(Action<NpcDefinition> change)
    {
        if (_editorIndex is > 0 and <= MaxNpcs)
        {
            change(Npc);
        }
    }

    private void Combo(VbComboBox combo, Action<NpcDefinition, int> set)
    {
        if (combo.ListIndex >= 0)
        {
            Set(n => set(n, combo.ListIndex));
        }
    }

    private void Bar(VbScrollBar bar, Action<int> caption, Action<NpcDefinition, int> set)
    {
        bar.Change += () =>
        {
            caption(bar.Value);
            Set(n => set(n, bar.Value));
        };
        _captions.Add(() => caption(bar.Value));
    }

    /// <summary>VB6 <c>txtHP_Change</c> and the like: empty text is skipped, numbers past the maximum are cut back.</summary>
    private void NumberField(VbTextBox box, int max, Action<NpcDefinition, int> set)
    {
        if (box.Text.Length == 0)
        {
            return;
        }

        if (Vb.Val(box.Text) > max)
        {
            box.Text = Vb.Str(max);
        }

        if (Vb.IsNumeric(box.Text))
        {
            Set(n => set(n, Vb.Long(box.Text)));
        }
    }

    private string EventName(int v) =>
        v <= MaxEvents && State.Events.Definitions[v] is { } e ? Vb.Trim(e.Name) : string.Empty;

    private string QuestName(int v) =>
        v <= MaxQuests && State.Quests.Definitions[v] is { } q ? Vb.Trim(q.Name) : string.Empty;

    /// <summary>VB6 <c>CStr</c> of a drop chance.</summary>
    private static string Chance(double value) => value.ToString(CultureInfo.InvariantCulture);

    private static double Number(string text) =>
        double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : throw new FormatException("Type mismatch");

    /// <summary>
    /// VB6 <c>txtChance_Change</c>: takes a fraction from 0 to 1, a percentage ("5%") or a ratio ("1/20"); anything else
    /// sets 0, after a message when it can't be read.
    /// </summary>
    private void ChanceChanged()
    {
        if (_settingChance || _editorIndex == 0)
        {
            return;
        }

        var text = _txtChance.Text;
        var slot = _scrlDrop.Value;
        try
        {
            if (!Vb.IsNumeric(text) && !text.EndsWith('%') && !text.Contains('/') && !text.Contains('.'))
            {
                SetChance("0");
                Npc.DropChance[slot] = 0;
                return;
            }

            double value;
            if (text.EndsWith('%'))
            {
                value = Number(text[..^1]) / 100;
                SetChance(Chance(value));
            }
            else if (text.Contains('/'))
            {
                var parts = text.Split('/');
                var divisor = Number(parts[1]);
                if (divisor == 0)
                {
                    throw new FormatException("Division by zero");
                }

                value = Math.Floor(Number(parts[0]) / divisor * 1000) / 1000;
                SetChance(Chance(value));
            }
            else
            {
                value = Number(text);
            }

            if (value is > 1 or < 0)
            {
                throw new FormatException("Value must be between 0 and 1!");
            }

            Npc.DropChance[slot] = value;
        }
        catch (FormatException e)
        {
            MsgBox("Invalid entry for chance! " + e.Message);
            SetChance("0");
            Npc.DropChance[slot] = 0;
        }
    }

    private void SetChance(string text)
    {
        _settingChance = true;
        _txtChance.Text = text;
        _settingChance = false;
    }

    /// <summary>VB6 <c>HandleNpcEditor</c>.</summary>
    public void Open()
    {
        _lstIndex.Clear();
        for (var i = 1; i <= MaxNpcs; i++)
        {
            _lstIndex.AddItem(i + ": " + Vb.Trim(State.Npcs[i].Name));
        }

        Show();
        _lstIndex.ListIndex = Math.Clamp((Host.StartIndex ?? 1) - 1, 0, MaxNpcs - 1);
        Host.StartIndex = null;
    }

    protected override void OnCloseBox() => Cancel();

    /// <summary>VB6 <c>NpcEditorInit</c>.</summary>
    private void Init()
    {
        if (!Visible || _lstIndex.ListIndex < 0)
        {
            return;
        }

        _editorIndex = 0;
        var index = _lstIndex.ListIndex + 1;
        _changed.Mark(index);
        var record = State.Npcs[index];
        if (record.Sprite < 0 || record.Sprite > _scrlSprite.Max)
        {
            record.Sprite = 0;
        }

        // Read from a copy: each control writes its value back to the record as it is set.
        var n = new NpcDefinition();
        Vb6Binary.Read(Vb6Binary.Write(record), n);
        _editorIndex = index;

        _cmbSound.Clear();
        _cmbSound.AddItem("None.");
        foreach (var file in EditorArt.Sounds(Context))
        {
            _cmbSound.AddItem(file);
        }

        _txtName.Text = Vb.Trim(n.Name);
        _txtAttackSay.Text = Vb.Trim(n.AttackSay);
        _scrlSprite.Value = n.Sprite;
        _txtSpawnSecs.Text = Vb.Str(n.SpawnSecs);
        _cmbBehaviour.ListIndex = n.Behaviour;
        _cmbMoral.ListIndex = n.Moral;
        _scrlRange.Value = n.Range;
        _scrlNum.Max = MaxItems;
        _scrlDrop.Value = 1;
        _txtChance.Text = Chance(n.DropChance[1]);
        _scrlNum.Value = n.DropItem[1];
        _scrlValue.Value = n.DropItemValue[1];
        _txtHP.Text = Vb.Str(n.Hp);
        _txtLevel.Text = Vb.Str(n.Level);
        _txtDamage.Text = Vb.Str(n.Damage);
        _scrlAnimation.Value = n.Animation;
        _scrlPDef.Value = n.PDef;
        _scrlMDef.Value = n.MDef;
        _scrlRDef.Value = n.RDef;
        _chkQuest.Value = n.Quest != 0 ? 1 : 0;
        _scrlQuest.Value = n.QuestNum;
        _scrlA.Value = n.A;
        _scrlR.Value = n.R;
        _scrlG.Value = n.G;
        _scrlB.Value = n.B;
        _chkDay.Value = n.SpawnAtDay != 0 ? 1 : 0;
        _chkNight.Value = n.SpawnAtNight != 0 ? 1 : 0;
        _scrlEvent.Value = n.Event;
        _chkIsBoss.Value = n.IsBoss != 0 ? 1 : 0;
        _scrlProjectilePic.Value = n.Projectile;
        _scrlProjectileRange.Value = n.ProjectileRange;
        _scrlProjectileRotation.Value = n.Rotation;
        _scrlSpellNum.Max = MaxNpcSpells;
        _scrlSpellNum.Value = 1;
        _spellIndex = 1;
        _fraSpell.Caption = "Spell - 1";
        _scrlSpell.Value = n.Spells[1];
        _scrlTailleFX.Value = n.TailleFX;
        _scrlTailleFY.Value = n.TailleFY;
        _scrlTaillePX.Value = n.TaillePX;
        _scrlTaillePY.Value = n.TaillePY;
        _chkAni.Value = n.Animated != 0 ? 1 : 0;
        for (var i = 1; i <= 15; i++)
        {
            _scrlStatReq[i].Value = n.StatReq[i];
        }

        var sound = Vb.Trim(n.Sound);
        var found = _cmbSound.Items.FindLastIndex(s => s == sound);
        _cmbSound.ListIndex = found >= 0 ? found : 0;
        for (var i = 1; i <= 4; i++)
        {
            _scrlStat[i].Value = n.Stats[i];
        }

        _txtEventTrigger.Text = Vb.Str(n.TriggerEvent);
        _scrlElement.Value = n.Element;
        _fraDrop.Caption = "Drop - 1";
        foreach (var caption in _captions)
        {
            caption();
        }

        // VB6 set only the labels of the stage-two bars, which keep their last position.
        _lblStage2NPC.Caption = n.Stage2Npc > 0 && n.Stage2Npc <= MaxNpcs ? Vb.Trim(State.Npcs[n.Stage2Npc].Name) : "NONE";
        _lblStage2NPC2.Caption = n.Stage2Npc2 > 0 ? "Map Npc #: " + n.Stage2Npc2 : "NONE";
    }

    /// <summary>VB6 <c>cmdDelete_Click</c> (<c>ClearNPC</c>).</summary>
    private void Delete()
    {
        if (_editorIndex == 0)
        {
            return;
        }

        Vb6Binary.Read(Vb6Binary.Write(new NpcDefinition()), Npc);
        Vb.Rename(_lstIndex, _editorIndex, Vb.Trim(Npc.Name));
        Init();
    }

    private void Cancel()
    {
        _changed.Cancel();
        _editorIndex = 0;
        Hide();
    }
}
