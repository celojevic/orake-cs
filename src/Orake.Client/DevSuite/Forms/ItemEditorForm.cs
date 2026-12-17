using System.Globalization;
using Orake.Client.Graphics;
using Orake.Common.Game;
using Orake.Common.Persistence;
using Orake.Common.Text;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.DevSuite.Forms;

/// <summary>
/// VB6 <c>frmEditor_Item</c> with <c>ItemEditorInit</c>/<c>Ok</c>/<c>Cancel</c> and the <c>EditorItem_Draw*</c> previews.
/// Opening an item fills the controls without writing them back (VB6 wrote each value back as it was set, which
/// clamped values the shared fields' bars couldn't show); the corrections VB6's Init made on purpose are kept.
/// </summary>
public sealed partial class ItemEditorForm : VbForm, IEditorForm
{
    private const int TypeWeapon = 1, TypeRing = 8, TypeConsume = 9, TypeSpell = 12, TypePet = 14, TypePetStats = 15,
        TypeCostume = 17, TypeContainer = 19, TypeCostumeRing = 20, TypeGloves = 25;

    private static readonly string[] Elements = ["None", "Fire", "Ice", "Electric", "Life", "Death", "Earth", "Water", "Sand"];

    private static readonly string[] BonusPrefixes =
    [
        "", "Atk: ", "Arch: ", "End: ", "Sorc: ", "Wc: ", "Mine: ", "Fish: ", "Craft: ", "Alch: ", "Cck: ", "Sm: ", "Ga: ",
        "Kill: ", "DU: ", "Slay: ",
    ];

    private static readonly string[] ReqPrefixes =
    [
        "", "Atk: ", "Arch: ", "End: ", "Sorc: ", "Wc: ", "Mine: ", "Fish: ", "Craft: ", "Alch: ", "Cook: ", "Smith: ", "Gath: ",
        "Kills: ", "Du: ", "Slay: ",
    ];

    private static readonly string[] ExpStats =
    [
        "None", "Attack", "Archery", "Endurance", "Magic", "Woodcutting", "Mining", "Fishing", "Crafting", "Alchemy", "Cooking",
        "Smithing", "Gathering", "Kill", "Dungeon", "Slayer",
    ];

    private readonly ChangedRecords<ItemDefinition> _changed;
    private readonly List<Action> _captions = [];
    private int _editorIndex;
    private bool _loading;
    private bool _settingChance;

    public ItemEditorForm(DevSuiteHost host)
        : base(host, FormCaption, FormWidth, FormHeight)
    {
        InitializeComponent();
        _changed = new ChangedRecords<ItemDefinition>(DataRevision.Item, i => State.Items.Definitions[i], MaxItems);

        // VB6 Form_Load.
        _scrlPic.Max = R.Textures.Count(TextureSet.Item);
        _scrlAnim.Max = MaxAnimations;
        _scrlPaperdoll.Max = R.Textures.Count(TextureSet.Aura);
        _scrlProjectilePic.Max = R.Textures.Count(TextureSet.Projectile);
        _scrlProjectileAmmo.Max = MaxItems;
        _scrlItemNeed.Max = MaxItems;
        _scrlItem.Max = MaxItems;
        _scrlNoted.Max = MaxItems;
        _scrlExpStat.Max = StatCount;

        _cmdSave.Click += () =>
        {
            _changed.Save(Client);
            Hide();
        };
        _cmdCancel.Click += Cancel;
        _cmdDelete.Click += Delete;
        _lstIndex.Click += Init;
        _txtSearch.Change += () => Vb.Search(_lstIndex, _txtSearch.Text);

        // VB6 txtSearch2 searched lstIndex, which switched the item being edited; it is the container's item list's search.
        _txtSearch2.Change += () => Vb.Search(_lstItems, _txtSearch2.Text);
        _txtName.LostFocus += () =>
        {
            if (_editorIndex == 0)
            {
                return;
            }

            Item.Name = VbString.ToFixed(Vb.Trim(_txtName.Text), NameLength);
            Vb.Rename(_lstIndex, _editorIndex, Vb.Trim(Item.Name));
        };
        _txtDesc.Change += () => Set(i => i.Description = VbString.ToFixed(_txtDesc.Text, DescriptionLength));

        Check(_chkBlood, (i, v) => i.Bloodtinge = v);
        Check(_chkCanDrop, (i, v) => i.CanDropOnDeath = v);
        Check(_chkContainerMethod, (i, v) => i.ContainerType = v);
        Check(_chkProjectiles, (i, v) => i.Projectiles = v);
        Check(_chkProtectEq, (i, v) => i.ProtectEq = v);
        Check(_chkpvponly, (i, v) => i.IsPvpArmor = v);
        Check(_chkStackable, (i, v) => i.Stackable = v);
        Check(_chkMember, (i, v) => i.IsMember = v);
        Check(_chkTwoHanded, (i, v) => i.IsTwoHanded = v);
        Check(_chkRandom, (i, v) => i.Random = v);
        Check(_chkNoted, (i, v) => i.Noted = v);
        _chkNoted.Click += () => _lblNotedName.Visible = _scrlNoted.Visible = _chkNoted.Value == 1;
        _chkClassReq.Click += () =>
        {
            if (_cmbClassReq.ListIndex >= 0)
            {
                Set(i => i.ClassReq[_cmbClassReq.ListIndex + 1] = (byte)_chkClassReq.Value);
            }
        };
        _cmbClassReq.Click += () =>
        {
            if (_editorIndex > 0 && _cmbClassReq.ListIndex >= 0)
            {
                _chkClassReq.Value = Item.ClassReq[_cmbClassReq.ListIndex + 1] != 0 ? 1 : 0;
            }
        };

        Combo(_cmbBind, (i, v) => i.BindType = (byte)v);
        Combo(_cmbBuff1, (i, v) => i.Buff1 = v);
        Combo(_cmbBuff2, (i, v) => i.Buff2 = v);
        Combo(_cmbCustom, (i, v) => i.CustomType = (byte)v);
        Combo(_cmbItemIcon, (i, v) => i.ItemIcon = (byte)v);
        Combo(_cmbTool, (i, v) => i.Data3 = v);
        Combo(_cmdwtype, (i, v) => i.WeaponType = (byte)v);
        Combo(_cmbPetStat, (i, v) => i.Data1 = v);
        _cmbSound.Click += () => Set(i => i.Sound = VbString.ToFixed(_cmbSound.ListIndex >= 0 ? _cmbSound.Text : "None.", NameLength));
        _cmbType.Click += () =>
        {
            if (_editorIndex == 0)
            {
                return;
            }

            ShowTypeFrames();
            if (_cmbType.ListIndex >= 0)
            {
                Set(i => i.Type = (byte)_cmbType.ListIndex);
            }
        };
        for (var k = 0; k <= 1; k++)
        {
            var index = k;
            _optIncDec[k].Click += () =>
            {
                if (_optIncDec[index].Value)
                {
                    Set(i => i.Data2 = index);
                }
            };
        }

        Bar(_scrlAccessReq, v => _lblAccessReq.Caption = "Access Req: " + v, (i, v) => i.AccessReq = v);
        Bar(_scrlAddHp, v => _lblAddHP.Caption = "Add HP: " + v, (i, v) => i.AddHp = v);
        Bar(_scrlAddMP, v => _lblAddMP.Caption = "Add MP: " + v, (i, v) => i.AddMp = v);
        Bar(_scrlAnim, v => _lblAnim.Caption = "Anim: " + AnimationName(v), (i, v) => i.Animation = v);
        Bar(_scrlAnimationAtt, v => _lblAnimationAtt.Caption = "Animation attacker: " + AnimationName(v), (i, v) => i.AnimationAtt = v);
        Bar(_scrlAnimationVic, v => _lblAnimationVic.Caption = "Animation victim: " + AnimationName(v), (i, v) => i.AnimationVic = v);
        Bar(_scrlARCHBonus, v => _lblARCHBonus.Caption = "ARCH Bonus: " + v, (i, v) => i.ArchBonus2 = v);
        Bar(_scrlSTRBonus, v => _lblSTRBonus.Caption = "STR Bonus: " + v, (i, v) => i.StrBonus2 = v);
        Bar(_scrlSORCBonus, v => _lblSORCBonus.Caption = "SORC Bonus: " + v, (i, v) => i.SorcBonus2 = v);
        Bar(_scrlTruBonus, v => _lblTruBonus.Caption = "Tru Bonus: " + v, (i, v) => i.TruBonus2 = v);
        Bar(_scrlBarCost, v => _lblBarCost.Caption = "Bar cost: " + v, (i, v) => i.BarCost = (byte)v);
        Bar(_scrlHitsAmount, v => _lblHitsAmount.Caption = "Amount of hits: " + v, (i, v) => i.HitsAmount = (byte)v);
        Bar(_scrlBuff1, v => _lblBuff1.Caption = $"Duration: {v}s", (i, v) => i.Buff1Duration = v);
        Bar(_scrlBuff2, v => _lblBuff2.Caption = $"Duration: {v}s", (i, v) => i.Buff2Duration = v);
        Bar(_scrlCastSpell, v => _lblCastSpell.Caption = "Cast Spell: " + (v == 0 ? "None" : SpellName(v)), (i, v) => i.CastSpell = v);
        Bar(_scrlElement, v => _lblElement.Caption = "Element: " + (v is >= 0 and < 9 ? Elements[v] : string.Empty), (i, v) => i.Element = (byte)v);
        Bar(_scrlItem, v => _lblItem.Caption = "Giveback item:: " + (v == 0 ? "None" : ItemName(v)), (i, v) => i.ConsumeItem = v);
        Bar(_scrlItemNeed, v => _lblItemNeed.Caption = "Item needed to open: " + (v == 0 ? "None" : ItemName(v)), (i, v) => i.ConsumeItem = v);
        Bar(_scrlItemNeedVal, v => _lblItemNeedVal.Caption = "Need amount: " + v, (i, v) => i.Data2 = v);
        Bar(_scrlNoted, v => _lblNotedName.Caption = ItemName(v), (i, v) => i.NoteItem = v);
        Bar(_scrlNumToGive, v => _lblNumToGive.Caption = "Number of items to give: " + (v == 0 ? "(ALL)" : v.ToString()), (i, v) => i.Data1 = v);
        Bar(_scrlProjectileAmmo, v => _lblProjectileAmmo.Caption = "Ammo: " + v, (i, v) => i.Ammo = v);
        Bar(_scrlProjectilePic, v => _lblProjectilePic.Caption = "Pic: " + v, (i, v) => i.Projectile = v);
        Bar(_scrlProjectileRange, v => _lblProjectileRange.Caption = "Range: " + v, (i, v) => i.Range = (byte)v);
        Bar(_scrlProjectileRotation, v => _lblProjectileRotation.Caption = "Rotation: " + Number(v / 2.0), (i, v) => i.Rotation = (short)v);
        Bar(_scrlSpecSpeed, v => _lblSpecSpeed.Caption = $"Spec Speed: {Number(v / 1000.0)} sec", (i, v) => i.SpecSpeed = v);
        Bar(_scrlSpeed, v => _lblSpeed.Caption = $"Speed: {Number(v / 1000.0)} sec", (i, v) => i.Speed = v);
        Bar(_scrlLevelReq, v => _lblLevelReq.Caption = "Level req: " + v, (i, v) => i.LevelReq = v);
        Bar(_scrlPaperdoll, v => _lblPaperdoll.Caption = "Paperdoll: " + v, (i, v) => i.Paperdoll = v);
        Bar(_scrlPic, v => _lblPic.Caption = "Pic: " + v, (i, v) => i.Pic = v);
        Bar(_scrlRarity, v => _lblRarity.Caption = "Rarity: " + v, (i, v) => i.Rarity = (byte)v);
        Bar(_scrlilvl, v => _lbliLvl.Caption = "iLvl: " + v, (i, v) => i.ItemLevel = (byte)v);
        Bar(_scrlA, v => _lblA.Caption = "Alpha: " + (255 - v), (i, v) => i.A = (byte)v);
        Bar(_scrlR, v => _lblR.Caption = "Red: " + (255 - v), (i, v) => i.R = (byte)v);
        Bar(_scrlG, v => _lblG.Caption = "Green: " + (255 - v), (i, v) => i.G = (byte)v);
        Bar(_scrlB, v => _lblB.Caption = "Blue: " + (255 - v), (i, v) => i.B = (byte)v);
        Bar(_scrlExpStat, v => { if (v is >= 0 and <= 15) { _lblExpStat.Caption = "Stat: " + ExpStats[v]; } }, (i, v) => i.ExpStat = v);
        Bar(_scrlPet, v => _lblPet.Caption = "Pet: " + (v == 0 ? "None" : Vb.Trim(State.Pets[Math.Min(v, MaxPets)].Name)), (i, v) => i.Data1 = v);
        Bar(_scrlPetPercent, v => _lblPetPercent.Caption = $"Percent: {v}%", (i, v) => i.Data3 = v);
        Bar(_scrlSpell, v =>
        {
            var name = v is > 0 and <= MaxSpells ? Vb.Trim(State.Spells[v].Name) : string.Empty;
            _lblSpellName.Caption = "Name: " + (name.Length > 0 ? name : "None");
            _lblSpell.Caption = "Spell: " + v;
        }, (i, v) => i.Data1 = v);
        _scrlGiveAmount.Change += () => _lblGiveAmount.Caption = "Give amount: " + _scrlGiveAmount.Value;
        _captions.Add(() => _lblGiveAmount.Caption = "Give amount: " + _scrlGiveAmount.Value);
        for (var k = 1; k <= 15; k++)
        {
            var stat = k;
            Bar(_scrlStatBonus[k], v => _lblStatBonus[stat].Caption = BonusPrefixes[stat] + v, (i, v) => i.AddStat[stat] = (byte)v);
            Bar(_scrlStatReq[k], v => _lblStatReq[stat].Caption = ReqPrefixes[stat] + v, (i, v) => i.StatReq[stat] = (byte)v);
        }

        LongBox(_txtAddEXP, (i, v) => i.AddExp = v, min: 0);
        LongBox(_txtBuff1, (i, v) => i.Buff1Value = v, min: 0);
        LongBox(_txtBuff2, (i, v) => i.Buff2Value = v, min: 0);
        LongBox(_txtDamage, (i, v) => i.Data2 = v);
        LongBox(_txtPDef, (i, v) => i.PDef = v);
        LongBox(_txtMDef, (i, v) => i.MDef = v);
        LongBox(_txtRDef, (i, v) => i.RDef = v);
        LongBox(_txtPrice, (i, v) => i.Price = v);
        _txtCustomData.Change += () =>
        {
            if (Vb.IsNumeric(_txtCustomData.Text))
            {
                ClampBox(_txtCustomData, 0);
                Set(i => i.CustomData = Vb.Long(_txtCustomData.Text));
            }
        };
        _txtChance.Change += ChanceChanged;
        _cmdSetSlot.Click += SetSlot;
        _cmdDeleteSlot.Click += DeleteSlot;

        _picItem.Paint = (r, pic) => EditorArt.Draw(r, pic, TextureSet.Item, _scrlPic.Value, 0, 0, 32, 32, color: Tint);
        _picPaperdoll.Paint = (r, pic) =>
        {
            var (w, h) = EditorArt.Size(r, TextureSet.Aura, _scrlPaperdoll.Value);
            EditorArt.Draw(r, pic, TextureSet.Aura, _scrlPaperdoll.Value, 0, 0, w, h, color: Tint);
        };
        _picProjectile.Paint = (r, pic) => EditorArt.Draw(r, pic, TextureSet.Projectile, _scrlProjectilePic.Value, 0, 0, 32, 32);
    }

    private ItemDefinition Item => State.Items.Definitions[_editorIndex];

    private Microsoft.Xna.Framework.Color Tint => EditorArt.Tint(_scrlA.Value, _scrlR.Value, _scrlG.Value, _scrlB.Value);

    private static string Number(double value) => value.ToString(CultureInfo.InvariantCulture);

    private string ItemName(int v) => v is > 0 and <= MaxItems ? Vb.Trim(State.Items.Definitions[v].Name) : string.Empty;

    private string SpellName(int v) => v is > 0 and <= MaxSpells ? Vb.Trim(State.Spells[v].Name) : string.Empty;

    private string AnimationName(int v) => v is > 0 and <= MaxAnimations ? Vb.Trim(State.Animations[v].Name) : "None";

    private void Set(Action<ItemDefinition> change)
    {
        if (!_loading && _editorIndex is > 0 and <= MaxItems)
        {
            change(Item);
        }
    }

    private void Check(VbCheckBox box, Action<ItemDefinition, byte> set) => box.Click += () => Set(i => set(i, (byte)box.Value));

    private void Combo(VbComboBox combo, Action<ItemDefinition, int> set) => combo.Click += () =>
    {
        if (combo.ListIndex >= 0)
        {
            Set(i => set(i, combo.ListIndex));
        }
    };

    private void Bar(VbScrollBar bar, Action<int> caption, Action<ItemDefinition, int> set)
    {
        bar.Change += () =>
        {
            caption(bar.Value);
            Set(i => set(i, bar.Value));
        };
        _captions.Add(() => caption(bar.Value));
    }

    private void ClampBox(VbTextBox box, int? min)
    {
        if (_loading)
        {
            return;
        }

        if (min is { } low && Vb.Val(box.Text) < low)
        {
            box.Text = Vb.Str(low);
        }

        if (Vb.Val(box.Text) > int.MaxValue)
        {
            box.Text = Vb.Str(int.MaxValue);
        }
    }

    /// <summary>VB6 <c>txtPrice_Change</c> and the like: the value is cut to the Long range (and to 0 or more for some).</summary>
    private void LongBox(VbTextBox box, Action<ItemDefinition, int> set, int? min = null) => box.Change += () =>
    {
        ClampBox(box, min);
        Set(i => set(i, Vb.Long(box.Text)));
    };

    /// <summary>VB6 <c>cmbType_Click</c>: shows the frames the item type uses.</summary>
    private void ShowTypeFrames()
    {
        var t = _cmbType.ListIndex;
        var equipment = t is >= TypeWeapon and <= TypeRing || t == TypeCostume || t is >= TypeCostumeRing and <= TypeGloves;
        _fraEquipment.Visible = equipment;
        _fraWeapon.Visible = _fraSpec.Visible = equipment && t == TypeWeapon;
        _fraArmor.Visible = equipment && (t is > TypeWeapon and <= TypeRing || t >= TypeCostume || t is >= TypeCostumeRing and <= TypeGloves);
        _fraVitals.Visible = t == TypeConsume;
        _fraSpell.Visible = t == TypeSpell;
        _fraPet.Visible = t == TypePet;
        _fraPetStats.Visible = t == TypePetStats;
        _fraContainer.Visible = t == TypeContainer;
    }

    /// <summary>VB6 <c>HandleItemEditor</c>.</summary>
    public void Open()
    {
        _lstIndex.Clear();
        _lstItems.Clear();
        for (var i = 1; i <= MaxItems; i++)
        {
            var name = i + ": " + Vb.Trim(State.Items.Definitions[i].Name);
            _lstIndex.AddItem(name);
            _lstItems.AddItem(name);
        }

        Show();
        _lstItems.ListIndex = 0;
        _lstIndex.ListIndex = Math.Clamp((Host.StartIndex ?? 1) - 1, 0, MaxItems - 1);
        Host.StartIndex = null;
    }

    protected override void OnCloseBox() => Cancel();

    /// <summary>VB6 <c>ItemEditorInit</c>.</summary>
    private void Init()
    {
        if (!Visible || _lstIndex.ListIndex < 0)
        {
            return;
        }

        _editorIndex = _lstIndex.ListIndex + 1;
        _changed.Mark(_editorIndex);
        var item = Item;

        // The corrections VB6's Init wrote into the item.
        if (item.Pic > _scrlPic.Max)
        {
            item.Pic = 0;
        }

        if (item.Rarity == 0)
        {
            item.Rarity = 2;
        }

        if (item.Noted > 1)
        {
            item.Noted = 0;
        }

        if (item.Type == TypeWeapon && item.Speed < 100)
        {
            item.Speed = 100;
        }

        if (item.Type == TypeSpell && item.Data1 < 1)
        {
            item.Data1 = 1;
        }

        if (item.NoteItem is > MaxItems or < 1)
        {
            item.NoteItem = 1;
        }

        _loading = true;
        try
        {
            Load(item);
        }
        finally
        {
            _loading = false;
        }
    }

    private void Load(ItemDefinition item)
    {
        _cmbSound.Clear();
        _cmbSound.AddItem("None.");
        foreach (var file in EditorArt.Sounds(Context))
        {
            _cmbSound.AddItem(file);
        }

        _txtName.Text = Vb.Trim(item.Name);
        _scrlPic.Value = item.Pic;
        _cmbType.ListIndex = item.Type;
        _cmdwtype.ListIndex = item.WeaponType;
        _scrlAnim.Value = item.Animation;
        _txtDesc.Text = Vb.Trim(item.Description);
        _chkMember.Value = item.IsMember != 0 ? 1 : 0;
        _scrlA.Value = item.A;
        _scrlR.Value = item.R;
        _scrlG.Value = item.G;
        _scrlB.Value = item.B;
        _chkRandom.Value = item.Random != 0 ? 1 : 0;
        _scrlilvl.Value = item.ItemLevel;
        _scrlPaperdoll.Value = item.Paperdoll;
        _scrlCastSpell.Value = item.CastSpell;
        _chkCanDrop.Value = item.CanDropOnDeath != 0 ? 1 : 0;
        _chkpvponly.Value = item.IsPvpArmor != 0 ? 1 : 0;
        _chkProtectEq.Value = item.ProtectEq != 0 ? 1 : 0;
        _chkContainerMethod.Value = item.ContainerType != 0 ? 1 : 0;
        _chkNoted.Value = item.Noted == 1 ? 1 : 0;
        _lblNotedName.Visible = _scrlNoted.Visible = item.Noted == 1;
        _chkBlood.Value = item.Bloodtinge != 0 ? 1 : 0;
        var sound = Vb.Trim(item.Sound);
        var found = _cmbSound.Items.FindLastIndex(s => s == sound);
        _cmbSound.ListIndex = found >= 0 ? found : 0;

        // Equipment (VB6 filled these for every type).
        _cmbTool.ListIndex = item.Data3;
        for (var i = 1; i <= 15; i++)
        {
            _scrlStatBonus[i].Value = item.AddStat[i];
            _scrlStatReq[i].Value = item.StatReq[i];
        }

        _chkTwoHanded.Value = item.IsTwoHanded != 0 ? 1 : 0;
        _scrlProjectilePic.Value = item.Projectile;
        _scrlProjectileRange.Value = item.Range;
        _scrlProjectileRotation.Value = item.Rotation;
        _scrlProjectileAmmo.Value = item.Ammo;
        _scrlSpeed.Value = item.Speed;
        _txtPDef.Text = Vb.Str(Math.Max(0, item.PDef));
        _txtMDef.Text = Vb.Str(Math.Max(0, item.MDef));
        _txtRDef.Text = Vb.Str(Math.Max(0, item.RDef));

        // Consumables.
        _scrlAddHp.Value = item.AddHp;
        _scrlAddMP.Value = item.AddMp;
        _txtAddEXP.Text = Vb.Str(item.AddExp);
        _scrlExpStat.Value = item.ExpStat;
        _cmbBuff1.ListIndex = item.Buff1;
        _cmbBuff2.ListIndex = item.Buff2;
        _txtBuff1.Text = Vb.Str(item.Buff1Value);
        _txtBuff2.Text = Vb.Str(item.Buff2Value);
        _scrlBuff1.Value = item.Buff1Duration;
        _scrlBuff2.Value = item.Buff2Duration;
        _cmbCustom.ListIndex = item.CustomType;
        _txtCustomData.Text = Vb.Str(item.CustomData);
        _cmbItemIcon.ListIndex = item.ItemIcon;

        // Data1 to Data3 and ConsumeItem mean different things by type: each control shows them only for its own type.
        switch (item.Type)
        {
            case TypeWeapon:
                _txtDamage.Text = Vb.Str(item.Data2);
                break;
            case TypeConsume:
                _scrlItem.Value = item.ConsumeItem;
                break;
            case TypeSpell:
                _scrlSpell.Value = item.Data1;
                break;
            case TypePet:
                _scrlPet.Value = item.Data1;
                break;
            case TypePetStats:
                _cmbPetStat.ListIndex = item.Data1;
                if (item.Data2 is 0 or 1)
                {
                    _optIncDec[item.Data2].Value = true;
                }

                _scrlPetPercent.Value = item.Data3;
                break;
            case TypeContainer:
                _scrlNumToGive.Value = item.Data1;
                _scrlItemNeed.Value = item.ConsumeItem;
                _scrlItemNeedVal.Value = item.Data2;
                break;
        }

        // Basic requirements.
        _scrlAccessReq.Value = item.AccessReq;
        _scrlLevelReq.Value = item.LevelReq;
        _chkStackable.Value = item.Stackable != 0 ? 1 : 0;
        _scrlAnimationAtt.Value = item.AnimationAtt;
        _scrlAnimationVic.Value = item.AnimationVic;
        _scrlBarCost.Value = item.BarCost;
        _scrlHitsAmount.Value = item.HitsAmount;
        _chkProjectiles.Value = item.Projectiles != 0 ? 1 : 0;
        _scrlSTRBonus.Value = item.StrBonus2;
        _scrlARCHBonus.Value = item.ArchBonus2;
        _scrlSORCBonus.Value = item.SorcBonus2;
        _scrlTruBonus.Value = item.TruBonus2;
        if (item.SpecSpeed > 0)
        {
            _scrlSpecSpeed.Value = item.SpecSpeed;
        }

        _cmbClassReq.Clear();
        for (var i = 1; i <= MaxClasses; i++)
        {
            _cmbClassReq.AddItem(State.Classes[i].Name);
        }

        _lstItems2.Clear();
        for (var i = 1; i <= MaxContainerItems; i++)
        {
            _lstItems2.AddItem(SlotText(item.Container[i]));
        }

        _cmbClassReq.ListIndex = 0;
        _chkClassReq.Value = item.ClassReq[1] != 0 ? 1 : 0;
        _txtPrice.Text = Vb.Str(item.Price);
        _cmbBind.ListIndex = item.BindType;
        _scrlRarity.Value = item.Rarity;
        _scrlNoted.Value = item.NoteItem;
        _scrlElement.Value = item.Element;
        ShowTypeFrames();
        foreach (var caption in _captions)
        {
            caption();
        }
    }

    private string SlotText(ContainerEntry slot) =>
        slot.ItemNum > 0 ? $"{ItemName(slot.ItemNum)} x{slot.Value} 1 out of {slot.Chance}" : "<Empty Slot>";

    /// <summary>VB6 <c>cmdSetSlot_Click</c>: the chosen item, amount and chance into the chosen container slot.</summary>
    private void SetSlot()
    {
        var item = _lstItems.ListIndex + 1;
        var slot = _lstItems2.ListIndex + 1;
        if (_editorIndex == 0 || item is < 1 or > MaxItems || slot is < 1 or > MaxContainerItems)
        {
            return;
        }

        var entry = Item.Container[slot];
        entry.ItemNum = item;
        entry.Value = _scrlGiveAmount.Value;
        entry.Chance = Vb.Long(_txtChance.Text);
        _lstItems2.SetItem(slot - 1, SlotText(entry));
    }

    private void DeleteSlot()
    {
        var slot = _lstItems2.ListIndex + 1;
        if (_editorIndex == 0 || slot is < 1 or > MaxContainerItems)
        {
            return;
        }

        var entry = Item.Container[slot];
        entry.ItemNum = entry.Value = entry.Chance = 0;
        _lstItems2.SetItem(slot - 1, "<Empty Slot>");
    }

    private static double ChanceNumber(string text) =>
        double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : throw new FormatException("Type mismatch");

    /// <summary>VB6 <c>txtChance_Change</c> (the container's "1 out of" box): 1 to 10000; "5%" and "1/20" are worked out.</summary>
    private void ChanceChanged()
    {
        if (_settingChance)
        {
            return;
        }

        var text = _txtChance.Text;
        try
        {
            if (!Vb.IsNumeric(text) && !text.EndsWith('%') && !text.Contains('/') && !text.Contains('.'))
            {
                SetChance("1");
                return;
            }

            double value;
            if (text.EndsWith('%'))
            {
                value = ChanceNumber(text[..^1]) / 100;
                SetChance(Number(value));
            }
            else if (text.Contains('/'))
            {
                var parts = text.Split('/');
                var divisor = ChanceNumber(parts[1]);
                if (divisor == 0)
                {
                    throw new FormatException("Division by zero");
                }

                value = Math.Floor(ChanceNumber(parts[0]) / divisor * 1000) / 1000;
                SetChance(Number(value));
            }
            else
            {
                value = ChanceNumber(text);
            }

            if (value is > 10000 or < 1)
            {
                throw new FormatException("Value must be between 1 and 10000!");
            }
        }
        catch (FormatException e)
        {
            MsgBox("Invalid entry for chance! " + e.Message);
            SetChance("1");
        }
    }

    private void SetChance(string text)
    {
        _settingChance = true;
        _txtChance.Text = text;
        _settingChance = false;
    }

    /// <summary>VB6 <c>cmdDelete_Click</c> (<c>ClearItem</c>).</summary>
    private void Delete()
    {
        if (_editorIndex is 0 or > MaxItems)
        {
            return;
        }

        Vb6Binary.Read(Vb6Binary.Write(new ItemDefinition()), Item);
        Vb.Rename(_lstIndex, _editorIndex, Vb.Trim(Item.Name));
        Init();
    }

    private void Cancel()
    {
        _changed.Cancel();
        _editorIndex = 0;
        Hide();
    }
}
