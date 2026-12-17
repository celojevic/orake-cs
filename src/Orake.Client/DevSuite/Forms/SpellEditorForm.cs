using Orake.Client.Graphics;
using Orake.Common.Game;
using Orake.Common.Persistence;
using Orake.Common.Text;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.DevSuite.Forms;

/// <summary>VB6 <c>frmEditor_Spell</c> with <c>SpellEditorInit</c>/<c>Ok</c>/<c>Cancel</c> and <c>EditorSpell_DrawIcon</c>.</summary>
public sealed partial class SpellEditorForm : VbForm, IEditorForm
{
    private const int TypeDamageHp = 0, TypeHealMp = 3, TypeWarp = 4, TypeBuff = 5, TypeAlchemy = 7, TypeWarpToTarget = 9;

    private static readonly string[] Elements = ["None", "Fire", "Ice", "Electric", "Life", "Death", "Earth", "Water", "Sand"];
    private static readonly string[] Directions = ["Up", "Down", "Left", "Right"];

    private readonly ChangedRecords<SpellDefinition> _changed;

    /// <summary>Puts each bar's caption in step with its value (VB6 got this from loading the form fresh each time).</summary>
    private readonly List<Action> _captions = [];
    private int _editorIndex;

    public SpellEditorForm(DevSuiteHost host)
        : base(host, FormCaption, FormWidth, FormHeight)
    {
        InitializeComponent();
        _changed = new ChangedRecords<SpellDefinition>(DataRevision.Spell, i => State.Spells[i], MaxSpells);

        // VB6 Form_Load.
        _scrlIcon.Max = R.Textures.Count(TextureSet.SpellIcon);
        _scrlAnim.Max = MaxAnimations;
        _scrlAnimCast.Max = MaxAnimations;
        _scrlMap.Max = MaxMaps;
        _scrlSprite.Max = R.Textures.Count(TextureSet.Character);
        _scrlNext.Max = MaxSpells;
        _scrlNPCNumber.Max = MaxNpcs;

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

            Spell.Name = VbString.ToFixed(Vb.Trim(_txtName.Text), NameLength);
            Vb.Rename(_lstIndex, _editorIndex, Vb.Trim(Spell.Name));
        };
        _txtDesc.Change += () => Set(s => s.Description = VbString.ToFixed(_txtDesc.Text, DescriptionLength));
        _cmbBuffType.Click += () =>
        {
            if (_cmbBuffType.ListIndex >= 0)
            {
                Set(s => s.BuffType = (byte)_cmbBuffType.ListIndex);
            }
        };
        _cmbClassReq.Click += () =>
        {
            if (_editorIndex > 0 && _cmbClassReq.ListIndex >= 0)
            {
                _chkClassReq.Value = Spell.ClassReq[_cmbClassReq.ListIndex + 1] != 0 ? 1 : 0;
            }
        };
        _chkClassReq.Click += () =>
        {
            if (_cmbClassReq.ListIndex >= 0)
            {
                Set(s => s.ClassReq[_cmbClassReq.ListIndex + 1] = (byte)_chkClassReq.Value);
            }
        };
        _chkNotExp.Click += () => Set(s => s.GiveExp = (byte)_chkNotExp.Value);
        _chkAOE.Click += () => Set(s => s.IsAoE = _chkAOE.Value != 0);
        _chkLinear.Click += () => Set(s => s.IsLinear = _chkLinear.Value != 0);
        _cmbType.Click += TypeChanged;
        _cmbSound.Click += () => Set(s => s.Sound = VbString.ToFixed(_cmbSound.ListIndex >= 0 ? _cmbSound.Text : "None.", NameLength));
        Bar(_scrlAccess, v => _lblAccess.Caption = "Access Required: " + (v > 0 ? v.ToString() : "None"), (s, v) => s.AccessReq = v);
        Bar(_scrlAnim, v => _lblAnim.Caption = "Animation: " + AnimationName(v), (s, v) => s.SpellAnim = v);
        Bar(_scrlAnimCast, v => _lblAnimCast.Caption = "Cast Anim: " + AnimationName(v), (s, v) => s.CastAnim = v);
        Bar(_scrlAOE, v => _lblAOE.Caption = v > 0 ? $"AoE: {v} tiles." : "AoE: Self-cast", (s, v) => s.AoE = v);
        Bar(_scrlCast, v => _lblCast.Caption = $"Casting Time: {v}s", (s, v) => s.CastTime = v);
        Bar(_scrlCool, v => _lblCool.Caption = $"Cooldown Time: {v}s", (s, v) => s.CooldownTime = v);
        Bar(_scrlDir, v => _lblDir.Caption = "Dir: " + (v is >= 0 and < 4 ? Directions[v] : string.Empty), (s, v) => s.Dir = (byte)v);
        Bar(_scrlDuration, v => _lblDuration.Caption = $"Duration: {v}s", (s, v) => s.Duration = v);
        Bar(_scrlElement, v => _lblElement.Caption = "Element: " + (v is >= 0 and < 9 ? Elements[v] : string.Empty), (s, v) => s.Element = (byte)v);
        Bar(_scrlIcon, v => _lblIcon.Caption = "Icon: " + (v > 0 ? v.ToString() : "None"), (s, v) => s.Icon = v);
        Bar(_scrlInterval, v => _lblInterval.Caption = $"Interval: {v}s", (s, v) => s.Interval = v);
        Bar(_scrlLevel, v => _lblLevel.Caption = "Level Required: " + (v > 0 ? v.ToString() : "None"), (s, v) => s.LevelReq = v);
        Bar(_scrlMap, v => _lblMap.Caption = "Map: " + v, (s, v) => s.Map = v);
        Bar(_scrlRange, v => _lblRange.Caption = v > 0 ? $"Range: {v} tiles." : "Range: Self-cast", (s, v) => s.Range = (byte)v);
        Bar(_scrlSprite, v => _lblSprite.Caption = "Sprite: " + v, (s, v) => s.Sprite = v);
        Bar(_scrlStun, v => _lblStun.Caption = "Stun Duration: " + (v > 0 ? v + "s" : "None"), (s, v) => s.StunDuration = v);
        Bar(_scrlX, v => _lblX.Caption = "X: " + v, (s, v) => s.X = v);
        Bar(_scrlY, v => _lblY.Caption = "Y: " + v, (s, v) => s.Y = v);
        Bar(_scrlNext, v => _lblNext.Caption = "Next: " + (v > 0 ? Vb.Trim(State.Spells[v].Name) : "None"), (s, v) => s.NextRank = v);
        Bar(_scrlUses, v => _lblUses.Caption = "Uses: " + v, (s, v) => s.NextUses = v);
        _txtMP.Change += () => Set(s => s.MpCost = LongField(_txtMP));
        _txtVital.Change += () => Set(s => s.Vital = LongField(_txtVital));
        _picSprite.Paint = (r, pic) => EditorArt.Draw(r, pic, TextureSet.SpellIcon, _scrlIcon.Value, 0, 0, 32, 32);
    }

    private SpellDefinition Spell => State.Spells[_editorIndex];

    private void Set(Action<SpellDefinition> change)
    {
        if (_editorIndex is > 0 and <= MaxSpells)
        {
            change(Spell);
        }
    }

    /// <summary>A scroll bar's Change handler: its caption follows the value, and the value goes into the spell.</summary>
    private void Bar(VbScrollBar bar, Action<int> caption, Action<SpellDefinition, int> set)
    {
        bar.Change += () =>
        {
            caption(bar.Value);
            Set(s => set(s, bar.Value));
        };
        _captions.Add(() => caption(bar.Value));
    }

    private string AnimationName(int v) => v > 0 && v <= MaxAnimations ? Vb.Trim(State.Animations[v].Name) : "None";

    private static int LongField(VbTextBox box)
    {
        if (Vb.Val(box.Text) > int.MaxValue)
        {
            box.Text = Vb.Str(int.MaxValue);
        }

        return Vb.Long(box.Text);
    }

    /// <summary>VB6 <c>cmbType_Click</c>: shows the frames the spell type uses.</summary>
    private void TypeChanged()
    {
        var type = _cmbType.ListIndex;
        if (type >= 0)
        {
            Set(s => s.Type = (byte)type);
        }

        _fraCombat.Visible = type is >= TypeDamageHp and <= TypeHealMp;
        _fraWarp.Visible = type == TypeWarp;
        _fraBuff.Visible = type == TypeBuff;
        if (type == TypeAlchemy)
        {
            _fraBuff.Visible = _fraWarp.Visible = _fraCombat.Visible = false;
        }

        if (type == TypeWarpToTarget)
        {
            _fraCombat.Visible = true;
        }
    }

    /// <summary>VB6 <c>HandleSpellEditor</c>.</summary>
    public void Open()
    {
        _lstIndex.Clear();
        for (var i = 1; i <= MaxSpells; i++)
        {
            _lstIndex.AddItem(i + ": " + Vb.Trim(State.Spells[i].Name));
        }

        Show();
        _lstIndex.ListIndex = Math.Clamp((Host.StartIndex ?? 1) - 1, 0, MaxSpells - 1);
        Host.StartIndex = null;
    }

    protected override void OnCloseBox() => Cancel();

    /// <summary>VB6 <c>SpellEditorInit</c>.</summary>
    private void Init()
    {
        if (!Visible || _lstIndex.ListIndex < 0)
        {
            return;
        }

        // Read the record before the controls write back to it (each control's handler stores its value).
        _editorIndex = 0;
        var index = _lstIndex.ListIndex + 1;
        _changed.Mark(index);
        var s = State.Spells[index];
        var saved = Vb6Binary.Write(s);
        var copy = new SpellDefinition();
        Vb6Binary.Read(saved, copy);
        _editorIndex = index;

        _cmbSound.Clear();
        _cmbSound.AddItem("None.");
        foreach (var file in EditorArt.Sounds(Context))
        {
            _cmbSound.AddItem(file);
        }

        _scrlAnimCast.Max = MaxAnimations;
        _scrlAnim.Max = MaxAnimations;
        _scrlAOE.Max = byte.MaxValue;
        _scrlRange.Max = byte.MaxValue;
        _scrlMap.Max = MaxMaps;

        _cmbClassReq.Clear();
        for (var i = 1; i <= MaxClasses; i++)
        {
            _cmbClassReq.AddItem(State.Classes[i].Name);
        }

        _cmbClassReq.ListIndex = 0;
        _chkClassReq.Value = copy.ClassReq[1] != 0 ? 1 : 0;
        _txtName.Text = Vb.Trim(copy.Name);
        _txtDesc.Text = Vb.Trim(copy.Description);
        _cmbType.ListIndex = copy.Type;
        _txtMP.Text = Vb.Str(copy.MpCost);
        _scrlLevel.Value = copy.LevelReq;
        _scrlAccess.Value = copy.AccessReq;
        _scrlCast.Value = copy.CastTime;
        _scrlCool.Value = copy.CooldownTime;
        _scrlIcon.Value = copy.Icon;
        _scrlMap.Value = copy.Map;
        _scrlX.Value = copy.X;
        _scrlY.Value = copy.Y;
        _scrlDir.Value = copy.Dir;
        _txtVital.Text = Vb.Str(copy.Vital);
        _scrlDuration.Value = copy.Duration;
        _scrlInterval.Value = copy.Interval;
        _scrlRange.Value = copy.Range;
        _chkNotExp.Value = copy.GiveExp != 0 ? 1 : 0;
        _chkAOE.Value = copy.IsAoE ? 1 : 0;
        _chkLinear.Value = copy.IsLinear ? 1 : 0;
        _scrlAOE.Value = copy.AoE;
        _scrlAnimCast.Value = copy.CastAnim;
        _scrlAnim.Value = copy.SpellAnim;
        _scrlStun.Value = copy.StunDuration;
        _cmbBuffType.ListIndex = copy.BuffType;
        _scrlSprite.Value = copy.Sprite;
        _scrlNext.Value = copy.NextRank;
        _scrlUses.Value = copy.NextUses;
        var sound = Vb.Trim(copy.Sound);
        var found = _cmbSound.Items.FindLastIndex(x => x == sound);
        _cmbSound.ListIndex = found >= 0 ? found : 0;
        _scrlElement.Value = copy.Element;
        TypeChanged();
        foreach (var caption in _captions)
        {
            caption();
        }
    }

    /// <summary>VB6 <c>cmdDelete_Click</c> (<c>ClearSpell</c>).</summary>
    private void Delete()
    {
        if (_editorIndex == 0)
        {
            return;
        }

        Vb6Binary.Read(Vb6Binary.Write(new SpellDefinition()), Spell);
        Vb.Rename(_lstIndex, _editorIndex, Vb.Trim(Spell.Name));
        Init();
    }

    private void Cancel()
    {
        _changed.Cancel();
        _editorIndex = 0;
        Hide();
    }
}
