using Orake.Common.Game;
using Orake.Common.Persistence;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.DevSuite.Forms;

/// <summary>VB6 <c>frmEditor_Recipes</c> with <c>RecipeEditorInit</c>/<c>Ok</c>/<c>Cancel</c> (modCrafting).</summary>
public sealed partial class RecipeEditorForm : VbForm, IEditorForm
{
    /// <summary>VB6 <c>GetToolTypeName</c> for <c>ToolType</c> 1 to <c>ToolType_Count - 1</c>.</summary>
    private static readonly string[] Tools = ["None", "Hatchet", "Rod", "Pickaxe", "Sick", "Crafting tools", "Alchemy pouch"];

    private readonly ChangedRecords<RecipeDefinition> _changed;
    private int _editorIndex;

    public RecipeEditorForm(DevSuiteHost host)
        : base(host, FormCaption, FormWidth, FormHeight)
    {
        InitializeComponent();
        _changed = new ChangedRecords<RecipeDefinition>(DataRevision.Recipe, i => State.Items.Recipes[i], MaxRecipes);

        // VB6 Form_Load.
        _scrlItem1.Max = MaxItems;
        _scrlSecondItem.Max = MaxItems;
        _scrlResult.Max = MaxItems;
        _scrlLevelReq.Max = 200;
        _cmbTool.Clear();
        foreach (var tool in Tools)
        {
            _cmbTool.AddItem(tool);
        }

        _cmdSave.Click += () =>
        {
            _changed.Save(Client);
            Hide();
        };
        _cmdCancel.Click += Cancel;
        _cmdDelete.Click += Delete;
        _lstIndex.Click += Init;
        _txtSearch.Change += () => Vb.Search(_lstIndex, _txtSearch.Text);
        _cmbRecipeType.Click += () => SetIfChosen(_cmbRecipeType, (r, v) => r.TileRecipe = (byte)v);
        _cmbTool.Click += () => SetIfChosen(_cmbTool, (r, v) => r.ToolRequired = v);
        _cmbType.Click += () => SetIfChosen(_cmbType, (r, v) => r.Type = (byte)v);
        _scrlItem1.Change += Item1Changed;
        _scrlItem1Count.Change += Item1CountChanged;
        _scrlLevelReq.Change += () =>
        {
            if (_editorIndex == 0)
            {
                return;
            }

            _lblLevelReq.Caption = "Level Req: " + _scrlLevelReq.Value;
            Recipe.LevelReq = _scrlLevelReq.Value;
        };
        _scrlResult.Change += ResultChanged;
        _scrlResultCount.Change += ResultCountChanged;
        _scrlSecondItem.Change += SecondItemChanged;
        _txtExp.Change += () => Set(r => r.Exp = Vb.Long(_txtExp.Text));

        // VB6 txtName_Change: the list keeps the old name until the editor is opened again.
        _txtName.Change += () => Set(r => r.Name = _txtName.Text);
    }

    private RecipeDefinition Recipe => State.Items.Recipes[_editorIndex];

    private void Set(Action<RecipeDefinition> change)
    {
        if (_editorIndex is > 0 and <= MaxRecipes)
        {
            change(Recipe);
        }
    }

    /// <summary>A combo's choice goes into the record; a value outside the list (no choice) leaves the record as it was.</summary>
    private void SetIfChosen(VbComboBox combo, Action<RecipeDefinition, int> change)
    {
        if (combo.ListIndex >= 0)
        {
            Set(r => change(r, combo.ListIndex));
        }
    }

    /// <summary>VB6 <c>GetItemName</c>.</summary>
    private string ItemName(int item)
    {
        if (item is <= 0 or > MaxItems)
        {
            return string.Empty;
        }

        var name = Vb.Trim(State.Items.Definitions[item].Name);
        return name.Length == 0 ? item.ToString() : name;
    }

    private void Item1Changed()
    {
        if (_editorIndex == 0)
        {
            return;
        }

        _lblItem1.Caption = "First Item: " + ItemName(_scrlItem1.Value);
        Recipe.ItemId = _scrlItem1.Value;
    }

    private void Item1CountChanged()
    {
        if (_editorIndex == 0)
        {
            return;
        }

        _lblItem1Count.Caption = "Count: " + _scrlItem1Count.Value;
        Recipe.ItemCount = _scrlItem1Count.Value;
    }

    private void ResultChanged()
    {
        if (_editorIndex == 0)
        {
            return;
        }

        _lblResult.Caption = "Result Item: " + ItemName(_scrlResult.Value);
        Recipe.ResultItem = _scrlResult.Value;
    }

    private void ResultCountChanged()
    {
        if (_editorIndex == 0)
        {
            return;
        }

        _lblResultCount.Caption = "Count: " + _scrlResultCount.Value;
        Recipe.ResultCount = _scrlResultCount.Value;
    }

    private void SecondItemChanged()
    {
        if (_editorIndex == 0)
        {
            return;
        }

        _lblSecondItem.Caption = "Second Item: " + (_scrlSecondItem.Value == 0 ? "None" : ItemName(_scrlSecondItem.Value));
        Recipe.SecondItem = _scrlSecondItem.Value;
    }

    /// <summary>VB6 <c>HandleRecipeEditor</c>.</summary>
    public void Open()
    {
        _lstIndex.Clear();
        for (var i = 1; i <= MaxRecipes; i++)
        {
            _lstIndex.AddItem(i + ": " + Vb.Trim(State.Items.Recipes[i].Name));
        }

        Show();
        _lstIndex.ListIndex = Math.Clamp((Host.StartIndex ?? 1) - 1, 0, MaxRecipes - 1);
        Host.StartIndex = null;
    }

    protected override void OnCloseBox() => Cancel();

    /// <summary>VB6 <c>RecipeEditorInit</c>.</summary>
    private void Init()
    {
        if (!Visible || _lstIndex.ListIndex < 0)
        {
            return;
        }

        _editorIndex = _lstIndex.ListIndex + 1;
        _changed.Mark(_editorIndex);
        var r = Recipe;
        var itemCount = r.ItemCount;
        var tileRecipe = r.TileRecipe;
        var secondItem = r.SecondItem;
        var resultItem = r.ResultItem;
        var resultCount = r.ResultCount;
        var tool = r.ToolRequired;
        var levelReq = r.LevelReq;
        var exp = r.Exp;
        var type = r.Type;
        _txtName.Text = r.Name;
        _scrlItem1.Value = r.ItemId is <= 0 or > MaxItems ? 1 : r.ItemId;
        _scrlItem1Count.Value = itemCount < _scrlItem1Count.Min || itemCount > _scrlItem1Count.Max ? _scrlItem1Count.Min : itemCount;
        _cmbRecipeType.ListIndex = tileRecipe;
        _scrlSecondItem.Value = secondItem < _scrlSecondItem.Min || secondItem > _scrlSecondItem.Max ? _scrlSecondItem.Min : secondItem;
        _scrlResult.Value = resultItem is <= 0 or > MaxItems ? 1 : resultItem;
        _scrlResultCount.Value = resultCount is <= 0 or > MaxItems ? 1 : resultCount;
        _cmbTool.ListIndex = tool < 0 || tool >= Tools.Length ? 0 : tool;
        _scrlLevelReq.Value = levelReq;
        _txtExp.Text = exp.ToString();
        _cmbType.ListIndex = type;

        // VB6 UpdateScrollBars: run the handlers so the labels (and the record) follow the bars.
        Item1Changed();
        Item1CountChanged();
        ResultChanged();
        ResultCountChanged();
        SecondItemChanged();
        _lblLevelReq.Caption = "Level Req: " + _scrlLevelReq.Value;
    }

    /// <summary>VB6 <c>cmdDelete_Click</c> (<c>ClearRecipe</c>).</summary>
    private void Delete()
    {
        if (_editorIndex is <= 0 or > MaxRecipes)
        {
            return;
        }

        Vb6Binary.Read(Vb6Binary.Write(new RecipeDefinition()), Recipe);
        Vb.Rename(_lstIndex, _editorIndex, Vb.Trim(Recipe.Name));
        Init();
    }

    private void Cancel()
    {
        _changed.Cancel();
        _editorIndex = 0;
        Hide();
    }
}
