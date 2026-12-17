using Orake.Client.Graphics;
using Orake.Common.Game;
using Orake.Common.Persistence;
using Orake.Common.Text;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.DevSuite.Forms;

/// <summary>VB6 <c>frmEditor_Pet</c> with <c>PetEditorInit</c>/<c>Ok</c>/<c>Cancel</c> (modPets) and <c>EditorPet_DrawSprite</c>.</summary>
public sealed partial class PetEditorForm : VbForm, IEditorForm
{
    /// <summary>
    /// The stat bars' captions. VB6 <c>scrlStat_Change</c> wrote "Str/End/Int/Agi" over the form's "Atk/Arch/End/Sorc",
    /// names left from an older stat list; these follow <see cref="Stat"/>, which the bars edit.
    /// </summary>
    private static readonly string[] StatPrefixes = ["HP: ", "Atk: ", "Arch: ", "End: ", "Sorc: ", "Will: ", "Mana: ", "Level: "];

    private readonly ChangedRecords<PetDefinition> _changed;
    private int _editorIndex;

    public PetEditorForm(DevSuiteHost host)
        : base(host, FormCaption, FormWidth, FormHeight)
    {
        InitializeComponent();
        _changed = new ChangedRecords<PetDefinition>(DataRevision.Pet, i => State.Pets[i], MaxPets);
        _scrlSprite.Max = R.Textures.Count(TextureSet.Character);
        _cmdSave.Click += () =>
        {
            // VB6 PetEditorOk sent every pet, changed or not; only the ones opened can have changed.
            _changed.Save(Client);
            Hide();
        };
        _cmdCancel.Click += Cancel;
        _cmdDelete.Click += Delete;
        _lstIndex.Click += Init;
        _chkStatType.Click += () => Set(p => p.StatType = (byte)(_chkStatType.Value == 1 ? 2 : 1));
        _scrlSprite.Change += () =>
        {
            _lblSprite.Caption = "Sprite: " + _scrlSprite.Value;
            Set(p => p.Sprite = _scrlSprite.Value);
        };
        _scrlRange.Change += () =>
        {
            _lblRange.Caption = "Range: " + _scrlRange.Value;
            Set(p => p.Range = _scrlRange.Value);
        };
        for (var i = 1; i <= MaxPetSpells; i++)
        {
            var slot = i;
            _scrlSpell[i].Change += () =>
            {
                var v = _scrlSpell[slot].Value;
                _lblSpell[slot].Caption = $"Spell {slot}: " + (v == 0 ? "None" : Vb.Trim(State.Spells[v].Name));
                Set(p => p.Spells[slot] = v);
            };
        }

        foreach (var i in (int[])[0, 1, 2, 3, 4, 6, 7])
        {
            var index = i;
            _scrlStat[i].Change += () =>
            {
                var v = _scrlStat[index].Value;
                _lblStat[index].Caption = StatPrefixes[index] + v;
                Set(p =>
                {
                    switch (index)
                    {
                        case 0: p.Health = v; break;
                        case 6: p.Mana = v; break;
                        case 7: p.Level = v; break;
                        default: p.Stats[index] = v; break;
                    }
                });
            };
        }

        _txtDesc.Change += () => Set(p => p.Description = VbString.ToFixed(_txtDesc.Text, DescriptionLength));
        _txtName.LostFocus += () =>
        {
            if (_editorIndex == 0)
            {
                return;
            }

            Pet.Name = VbString.ToFixed(Vb.Trim(_txtName.Text), NameLength);
            Vb.Rename(_lstIndex, _editorIndex, Vb.Trim(Pet.Name));
        };
        _picSprite.Paint = (r, pic) =>
            EditorArt.Draw(r, pic, TextureSet.Character, _scrlSprite.Value, 32 * 2, 0, 32, 32); // PIC_X * 2: facing down
    }

    private PetDefinition Pet => State.Pets[_editorIndex];

    private void Set(Action<PetDefinition> change)
    {
        if (_editorIndex > 0)
        {
            change(Pet);
        }
    }

    /// <summary>VB6 <c>HandlePetEditor</c>.</summary>
    public void Open()
    {
        _lstIndex.Clear();
        for (var i = 1; i <= MaxPets; i++)
        {
            _lstIndex.AddItem(i + ": " + Vb.Trim(State.Pets[i].Name));
        }

        Show();
        _lstIndex.ListIndex = Math.Clamp((Host.StartIndex ?? 1) - 1, 0, MaxPets - 1);
        Host.StartIndex = null;
    }

    protected override void OnCloseBox() => Cancel();

    /// <summary>VB6 <c>PetEditorInit</c>.</summary>
    private void Init()
    {
        if (!Visible || _lstIndex.ListIndex < 0)
        {
            return;
        }

        _editorIndex = _lstIndex.ListIndex + 1;
        _changed.Mark(_editorIndex);
        var p = Pet;
        var (health, mana, level) = (p.Health, p.Mana, p.Level);
        var spells = p.Spells.ToArray();
        var stats = p.Stats.ToArray();
        _txtName.Text = Vb.Trim(p.Name);
        _txtDesc.Text = Vb.Trim(p.Description);
        if (p.Sprite < 0 || p.Sprite > _scrlSprite.Max)
        {
            p.Sprite = 0;
        }

        _scrlSprite.Value = p.Sprite;
        _scrlRange.Value = p.Range;
        for (var i = 1; i <= (int)Stat.Sorcery; i++)
        {
            _scrlStat[i].Value = stats[i];
        }

        _chkStatType.Value = p.StatType == 2 ? 1 : 0;
        _scrlStat[0].Value = health;
        _scrlStat[6].Value = mana;
        _scrlStat[7].Value = level;
        for (var i = 1; i <= MaxPetSpells; i++)
        {
            _scrlSpell[i].Value = spells[i];
        }

        _lblSprite.Caption = "Sprite: " + _scrlSprite.Value;
        _lblRange.Caption = "Range: " + _scrlRange.Value;
        foreach (var i in (int[])[0, 1, 2, 3, 4, 6, 7])
        {
            _lblStat[i].Caption = StatPrefixes[i] + _scrlStat[i].Value;
        }

        for (var i = 1; i <= MaxPetSpells; i++)
        {
            _lblSpell[i].Caption = $"Spell {i}: " + (_scrlSpell[i].Value == 0 ? "None" : Vb.Trim(State.Spells[_scrlSpell[i].Value].Name));
        }
    }

    /// <summary>VB6 <c>cmdDelete_Click</c> (<c>ClearPet</c>).</summary>
    private void Delete()
    {
        if (_editorIndex == 0)
        {
            return;
        }

        Vb6Binary.Read(Vb6Binary.Write(new PetDefinition()), Pet);
        Vb.Rename(_lstIndex, _editorIndex, Vb.Trim(Pet.Name));
        Init();
    }

    private void Cancel()
    {
        _changed.Cancel();
        _editorIndex = 0;
        Hide();
    }
}
