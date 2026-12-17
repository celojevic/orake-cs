using Orake.Client.Graphics;
using Orake.Common.Game;
using Orake.Common.Persistence;
using Orake.Common.Text;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.DevSuite.Forms;

/// <summary>VB6 <c>frmEditor_Resource</c> with <c>ResourceEditorInit</c>/<c>Ok</c>/<c>Cancel</c> and <c>EditorResource_DrawSprite</c>.</summary>
public sealed partial class ResourceEditorForm : VbForm, IEditorForm
{
    private static readonly string[] ToolNames =
    [
        "None", "Hatchet", "Rod", "Pickaxe", "Sick", "Crafting tools", "Alchemy pouch", "Picker", "Spear", "Flaming Spear",
        "Ice Spear", "1", "2", "3", "4", "Dungeon", "Slayer",
    ];

    private readonly ChangedRecords<ResourceDefinition> _changed;
    private int _editorIndex;

    public ResourceEditorForm(DevSuiteHost host)
        : base(host, FormCaption, FormWidth, FormHeight)
    {
        InitializeComponent();
        _changed = new ChangedRecords<ResourceDefinition>(DataRevision.Resource, i => State.Resources[i], MaxResources);

        // VB6 Form_Load.
        _scrlReward.Max = MaxItems;
        _scrlAnimation.Max = MaxAnimations;
        _scrlExhaustedPic.Max = R.Textures.Count(TextureSet.Resource);
        _scrlNormalPic.Max = R.Textures.Count(TextureSet.Resource);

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

            Resource.Name = VbString.ToFixed(Vb.Trim(_txtName.Text), NameLength);
            Vb.Rename(_lstIndex, _editorIndex, Vb.Trim(Resource.Name));
        };
        _cmbType.Click += () =>
        {
            if (_cmbType.ListIndex >= 0)
            {
                Set(r => r.ResourceType = (byte)_cmbType.ListIndex);
            }
        };
        _cmbSound.Click += () => Set(r => r.Sound = VbString.ToFixed(_cmbSound.ListIndex >= 0 ? _cmbSound.Text : "None.", NameLength));
        _scrlAnimation.Change += () =>
        {
            var v = _scrlAnimation.Value;
            _lblAnim.Caption = "Animation: " + (v == 0 ? "None" : Vb.Trim(State.Animations[v].Name));
            Set(r => r.Animation = v);
        };
        _scrlExhaustedPic.Change += () =>
        {
            _lblExhaustedPic.Caption = "Exhausted Image: " + _scrlExhaustedPic.Value;
            Set(r => r.ExhaustedImage = _scrlExhaustedPic.Value);
        };
        _scrlNormalPic.Change += () =>
        {
            _lblNormalPic.Caption = "Normal Image: " + _scrlNormalPic.Value;
            Set(r => r.ResourceImage = _scrlNormalPic.Value);
        };
        _scrlRespawn.Change += () =>
        {
            _lblRespawn.Caption = "Respawn Time (Seconds): " + _scrlRespawn.Value;
            Set(r => r.RespawnTime = _scrlRespawn.Value);
        };
        _scrlMapWarp.Change += () =>
        {
            var n = _scrlMapWarp.Value;
            _lblWarp.Caption = "Warp " + n;
            if (_editorIndex == 0)
            {
                return;
            }

            _txtMapWarpNum.Text = Vb.Str(Resource.MapWarpNum[n]);
            _txtMapWarpX.Text = Vb.Str(Resource.MapWarpX[n]);
            _txtMapWarpY.Text = Vb.Str(Resource.MapWarpY[n]);
            _txtMapWarpChance.Text = Vb.Str(Resource.MapWarpChance[n]);
        };
        _scrlReward.Change += () =>
        {
            var slot = _scrlRewardNum.Value;
            if (slot is < 1 or > ResourceDefinition.MaxRewards)
            {
                return;
            }

            var v = _scrlReward.Value;
            _lblReward.Caption = $"Item Reward: ({slot}) " + (v > 0 ? Vb.Trim(State.Items.Definitions[v].Name) : "None");
            Set(r => r.ItemReward[slot] = v);
        };
        _scrlRewardNum.Change += () =>
        {
            if (_editorIndex == 0)
            {
                return;
            }

            _scrlReward.Value = Resource.ItemReward[_scrlRewardNum.Value];
            _txtRewardChance.Text = Vb.Str(Resource.ItemChance[_scrlRewardNum.Value]);
        };
        _scrlTool.Change += () =>
        {
            var v = _scrlTool.Value;
            _lblTool.Caption = "Tool Required: " + (v >= 0 && v < ToolNames.Length ? ToolNames[v] : string.Empty);
            Set(r => r.ToolRequired = v);
        };
        _txtHealth.Change += () => Set(r => r.Health = LongField(_txtHealth));
        _txtlevelreq.Change += () => Set(r => r.LevelReq = LongField(_txtlevelreq));
        _txtexp.Change += () => Set(r => r.Exp = LongField(_txtexp));
        _txtMessage.Change += () => Set(r => r.SuccessMessage = VbString.ToFixed(Vb.Trim(_txtMessage.Text), NameLength));
        _txtMessage2.Change += () => Set(r => r.EmptyMessage = VbString.ToFixed(Vb.Trim(_txtMessage2.Text), NameLength));
        _txtRewardChance.Change += () => SlotField(_scrlRewardNum, _txtRewardChance, (r, n, v) => r.ItemChance[n] = Vb.Long(v));
        _txtMapWarpChance.Change += () => SlotField(_scrlMapWarp, _txtMapWarpChance, (r, n, v) => r.MapWarpChance[n] = Vb.Byte(Vb.Val(v)));
        _txtMapWarpNum.Change += () => SlotField(_scrlMapWarp, _txtMapWarpNum, (r, n, v) => r.MapWarpNum[n] = Vb.Long(v));
        _txtMapWarpX.Change += () => SlotField(_scrlMapWarp, _txtMapWarpX, (r, n, v) => r.MapWarpX[n] = Vb.Long(v));
        _txtMapWarpY.Change += () => SlotField(_scrlMapWarp, _txtMapWarpY, (r, n, v) => r.MapWarpY[n] = Vb.Long(v));
        _picNormalPic.Paint = (r, pic) => DrawStretched(r, pic, _scrlNormalPic.Value);
        _picExhaustedPic.Paint = (r, pic) => DrawStretched(r, pic, _scrlExhaustedPic.Value);
    }

    private ResourceDefinition Resource => State.Resources[_editorIndex];

    private void Set(Action<ResourceDefinition> change)
    {
        if (_editorIndex > 0)
        {
            change(Resource);
        }
    }

    /// <summary>VB6 <c>If Val(txt) &gt; MAX_LONG Then txt = MAX_LONG</c>, then the field takes the value.</summary>
    private static int LongField(VbTextBox box)
    {
        if (Vb.Val(box.Text) > int.MaxValue)
        {
            box.Text = Vb.Str(int.MaxValue);
        }

        return Vb.Long(box.Text);
    }

    /// <summary>The reward and warp boxes: only numbers are taken, into the slot the bar shows (1 to 5).</summary>
    private void SlotField(VbScrollBar slot, VbTextBox box, Action<ResourceDefinition, int, string> set)
    {
        var n = slot.Value;
        if (n is < 1 or > ResourceDefinition.MaxRewards || !Vb.IsNumeric(box.Text))
        {
            return;
        }

        Set(r => set(r, n, box.Text));
    }

    /// <summary>VB6 <c>HandleResourceEditor</c>.</summary>
    public void Open()
    {
        _lstIndex.Clear();
        for (var i = 1; i <= MaxResources; i++)
        {
            _lstIndex.AddItem(i + ": " + Vb.Trim(State.Resources[i].Name));
        }

        Show();
        _lstIndex.ListIndex = Math.Clamp((Host.StartIndex ?? 1) - 1, 0, MaxResources - 1);
        Host.StartIndex = null;
    }

    protected override void OnCloseBox() => Cancel();

    /// <summary>VB6 <c>ResourceEditorInit</c>.</summary>
    private void Init()
    {
        if (!Visible || _lstIndex.ListIndex < 0)
        {
            return;
        }

        _editorIndex = _lstIndex.ListIndex + 1;
        _changed.Mark(_editorIndex);
        var res = Resource;
        _cmbSound.Clear();
        _cmbSound.AddItem("None.");
        foreach (var file in EditorArt.Sounds(Context))
        {
            _cmbSound.AddItem(file);
        }

        _txtName.Text = Vb.Trim(res.Name);
        _txtMessage.Text = Vb.Trim(res.SuccessMessage);
        _txtMessage2.Text = Vb.Trim(res.EmptyMessage);
        _cmbType.ListIndex = res.ResourceType;
        _scrlNormalPic.Value = res.ResourceImage;
        _scrlExhaustedPic.Value = res.ExhaustedImage;
        _scrlRewardNum.Value = 1;
        _scrlReward.Value = res.ItemReward[1];
        _txtRewardChance.Text = Vb.Str(res.ItemChance[1]);
        _scrlTool.Value = res.ToolRequired;
        _txtHealth.Text = Vb.Str(res.Health);
        _scrlRespawn.Value = res.RespawnTime;
        _scrlAnimation.Value = res.Animation;
        _txtexp.Text = " " + Vb.Str(res.Exp); // VB6 Str() puts a space before positive numbers
        _txtlevelreq.Text = " " + Vb.Str(res.LevelReq);
        _scrlMapWarp.Value = 1;
        _txtMapWarpNum.Text = Vb.Str(res.MapWarpNum[1]);
        _txtMapWarpX.Text = Vb.Str(res.MapWarpX[1]);
        _txtMapWarpY.Text = Vb.Str(res.MapWarpY[1]);
        _txtMapWarpChance.Text = Vb.Str(res.MapWarpChance[1]);
        var sound = Vb.Trim(res.Sound);
        var found = _cmbSound.Items.FindLastIndex(s => s == sound);
        _cmbSound.ListIndex = found >= 0 ? found : 0;

        // The labels follow their bars even when a value didn't change (VB6 had just loaded the form).
        _lblNormalPic.Caption = "Normal Image: " + _scrlNormalPic.Value;
        _lblExhaustedPic.Caption = "Exhausted Image: " + _scrlExhaustedPic.Value;
        _lblRespawn.Caption = "Respawn Time (Seconds): " + _scrlRespawn.Value;
        _lblAnim.Caption = "Animation: " + (_scrlAnimation.Value == 0 ? "None" : Vb.Trim(State.Animations[_scrlAnimation.Value].Name));
        _lblTool.Caption = "Tool Required: " + (_scrlTool.Value < ToolNames.Length ? ToolNames[_scrlTool.Value] : string.Empty);
        _lblReward.Caption = "Item Reward: (1) " + (_scrlReward.Value > 0 ? Vb.Trim(State.Items.Definitions[_scrlReward.Value].Name) : "None");
        _lblWarp.Caption = "Warp 1";
    }

    private void Delete()
    {
        if (_editorIndex == 0)
        {
            return;
        }

        Vb6Binary.Read(Vb6Binary.Write(new ResourceDefinition()), Resource);
        Vb.Rename(_lstIndex, _editorIndex, Vb.Trim(Resource.Name));
        Init();
    }

    private void Cancel()
    {
        _changed.Cancel();
        _editorIndex = 0;
        Hide();
    }

    /// <summary>VB6 <c>EditorResource_DrawSprite</c>: the whole image, stretched to the picture box.</summary>
    private static void DrawStretched(Renderer r, Microsoft.Xna.Framework.Rectangle pic, int sprite)
    {
        var (w, h) = EditorArt.Size(r, TextureSet.Resource, sprite);
        if (w > 0)
        {
            r.RenderTexture(TextureSet.Resource, sprite, pic.X, pic.Y, 0, 0, pic.Width, pic.Height, w, h);
        }
    }
}
