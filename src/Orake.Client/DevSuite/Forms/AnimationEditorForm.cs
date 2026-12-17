using Orake.Client.Graphics;
using Orake.Common.Game;
using Orake.Common.Persistence;
using Orake.Common.Text;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.DevSuite.Forms;

/// <summary>VB6 <c>frmEditor_Animation</c> with <c>AnimationEditorInit</c>/<c>Ok</c>/<c>Cancel</c> and <c>EditorAnim_DrawAnim</c>.</summary>
public sealed partial class AnimationEditorForm : VbForm, IEditorForm
{
    private const int FrameSize = 192, Columns = 5;

    private readonly ChangedRecords<AnimationDefinition> _changed;
    private readonly long[] _frameTimer = new long[2];
    private readonly int[] _frame = new int[2];
    private int _editorIndex;

    public AnimationEditorForm(DevSuiteHost host)
        : base(host, FormCaption, FormWidth, FormHeight)
    {
        InitializeComponent();
        _changed = new ChangedRecords<AnimationDefinition>(DataRevision.Animation, i => State.Animations[i], MaxAnimations);
        _cmdSave.Click += () =>
        {
            _changed.Save(Client);
            Hide();
        };
        _cmdCancel.Click += Cancel;
        _cmdDelete.Click += Delete;
        _lstIndex.Click += Init;
        _txtName.LostFocus += NameValidate;
        _txtSearch.Change += () => Vb.Search(_lstIndex, _txtSearch.Text);
        _cmbSound.Click += () =>
        {
            if (_editorIndex > 0)
            {
                Animation.Sound = VbString.ToFixed(_cmbSound.ListIndex >= 0 ? _cmbSound.Text : "None.", NameLength);
            }
        };

        // VB6 Form_Load.
        for (var i = 0; i <= 1; i++)
        {
            var layer = i;
            _scrlSprite[i].Max = R.Textures.Count(TextureSet.Animation);
            _scrlLoopCount[i].Max = 100;
            _scrlFrameCount[i].Max = 100;
            _scrlLoopTime[i].Max = 1000;
            _scrlFrameCount[i].Change += () =>
            {
                _lblFrameCount[layer].Caption = "Frame Count: " + _scrlFrameCount[layer].Value;
                Set(a => a.Frames[layer] = _scrlFrameCount[layer].Value);
            };
            _scrlLoopCount[i].Change += () =>
            {
                _lblLoopCount[layer].Caption = "Loop Count: " + _scrlLoopCount[layer].Value;
                Set(a => a.LoopCount[layer] = _scrlLoopCount[layer].Value);
            };
            _scrlLoopTime[i].Change += () =>
            {
                _lblLoopTime[layer].Caption = "Loop Time: " + _scrlLoopTime[layer].Value;
                Set(a => a.LoopTime[layer] = _scrlLoopTime[layer].Value);
            };
            _scrlSprite[i].Change += () =>
            {
                _lblSprite[layer].Caption = "Sprite: " + _scrlSprite[layer].Value;
                Set(a => a.Sprite[layer] = _scrlSprite[layer].Value);
            };
            _picSprite[i].Paint = (r, pic) => DrawAnim(r, pic, layer);
        }
    }

    private AnimationDefinition Animation => State.Animations[_editorIndex];

    private void Set(Action<AnimationDefinition> change)
    {
        if (_editorIndex > 0)
        {
            change(Animation);
        }
    }

    /// <summary>VB6 <c>HandleAnimationEditor</c>.</summary>
    public void Open()
    {
        _lstIndex.Clear();
        for (var i = 1; i <= MaxAnimations; i++)
        {
            _lstIndex.AddItem(i + ": " + Vb.Trim(State.Animations[i].Name));
        }

        Show();
        _lstIndex.ListIndex = Math.Clamp((Host.StartIndex ?? 1) - 1, 0, MaxAnimations - 1);
        Host.StartIndex = null;
    }

    protected override void OnCloseBox() => Cancel();

    /// <summary>VB6 <c>AnimationEditorInit</c>.</summary>
    private void Init()
    {
        if (!Visible || _lstIndex.ListIndex < 0)
        {
            return;
        }

        _editorIndex = _lstIndex.ListIndex + 1;
        _changed.Mark(_editorIndex);
        var a = Animation;
        _cmbSound.Clear();
        _cmbSound.AddItem("None.");
        foreach (var file in EditorArt.Sounds(Context))
        {
            _cmbSound.AddItem(file);
        }

        _txtName.Text = Vb.Trim(a.Name);

        // Find the sound we have set (VB6 kept the last match; "None." otherwise).
        var sound = Vb.Trim(a.Sound);
        var found = _cmbSound.Items.FindLastIndex(s => s == sound);
        _cmbSound.ListIndex = found >= 0 ? found : 0;
        for (var i = 0; i <= 1; i++)
        {
            // VB6 skipped sprites >= NumAnimations (one short); the bar now takes every sprite it can show.
            _scrlSprite[i].Value = a.Sprite[i];
            _scrlFrameCount[i].Value = a.Frames[i];
            _scrlLoopCount[i].Value = a.LoopCount[i];
            _scrlLoopTime[i].Value = a.LoopTime[i] > 0 ? a.LoopTime[i] : 45;
        }
    }

    /// <summary>VB6 <c>cmdDelete_Click</c> (<c>ClearAnimation</c>).</summary>
    private void Delete()
    {
        if (_editorIndex is < 1 or > MaxAnimations)
        {
            return;
        }

        Vb6Binary.Read(Vb6Binary.Write(new AnimationDefinition()), Animation);
        Vb.Rename(_lstIndex, _editorIndex, Vb.Trim(Animation.Name));
        Init();
    }

    /// <summary>VB6 <c>txtName_Validate</c>.</summary>
    private void NameValidate()
    {
        if (_editorIndex is < 1 or > MaxAnimations)
        {
            return;
        }

        Animation.Name = VbString.ToFixed(Vb.Trim(_txtName.Text), NameLength);
        Vb.Rename(_lstIndex, _editorIndex, Vb.Trim(Animation.Name));
    }

    private void Cancel()
    {
        _changed.Cancel();
        _editorIndex = 0;
        Hide();
    }

    /// <summary>VB6 <c>EditorAnim_DrawAnim</c>: plays each layer's frames at its loop time.</summary>
    private void DrawAnim(Renderer r, Microsoft.Xna.Framework.Rectangle pic, int layer)
    {
        var sprite = _scrlSprite[layer].Value;
        var frames = _scrlFrameCount[layer].Value;
        if (sprite <= 0 || sprite > r.Textures.Count(TextureSet.Animation) || frames <= 0)
        {
            return;
        }

        var now = Environment.TickCount64;
        if (_frameTimer[layer] + _scrlLoopTime[layer].Value <= now)
        {
            _frame[layer] = _frame[layer] >= frames ? 1 : _frame[layer] + 1;
            _frameTimer[layer] = now;
        }

        var frame = Math.Clamp(_frame[layer], 1, frames);
        var sy = FrameSize * ((frame - 1) / Columns);
        var sx = FrameSize * ((frame - 1) % Columns);
        EditorArt.Draw(r, pic, TextureSet.Animation, sprite, sx, sy, FrameSize, FrameSize);
    }
}
