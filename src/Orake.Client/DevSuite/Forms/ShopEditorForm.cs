using Orake.Common.Game;
using Orake.Common.Text;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.DevSuite.Forms;

/// <summary>VB6 <c>frmEditor_Shop</c> with <c>ShopEditorInit</c>, <c>UpdateShopTrade</c>, <c>ShopEditorOk</c>/<c>Cancel</c>.</summary>
public sealed partial class ShopEditorForm : VbForm, IEditorForm
{
    private readonly ChangedRecords<ShopDefinition> _changed;
    private int _editorIndex;

    public ShopEditorForm(DevSuiteHost host)
        : base(host, FormCaption, FormWidth, FormHeight)
    {
        InitializeComponent();
        _changed = new ChangedRecords<ShopDefinition>(DataRevision.Shop, i => State.Items.Shops[i], MaxShops);
        _cmdSave.Click += () =>
        {
            if (Vb.Trim(_txtName.Text).Length == 0)
            {
                MsgBox("Name required.");
            }
            else
            {
                _changed.Save(Client);
                Hide();
            }
        };
        _cmdCancel.Click += Cancel;
        _cmdDelete.Click += Delete;
        _cmdUpdate.Click += UpdateTrade;
        _cmdDeleteTrade.Click += DeleteTrade;
        _lstIndex.Click += Init;
        _scrlBuy.Change += () =>
        {
            _lblBuy.Caption = "Buy Rate: " + _scrlBuy.Value + "%";
            if (_editorIndex > 0)
            {
                Shop.BuyRate = _scrlBuy.Value;
            }
        };
        _txtName.LostFocus += NameValidate;
        _txtSearch.Change += () => Vb.Search(_lstIndex, _txtSearch.Text);
    }

    private ShopDefinition Shop => State.Items.Shops[_editorIndex];

    /// <summary>VB6 <c>HandleShopEditor</c>.</summary>
    public void Open()
    {
        _lstIndex.Clear();
        for (var i = 1; i <= MaxShops; i++)
        {
            _lstIndex.AddItem(i + ": " + Vb.Trim(State.Items.Shops[i].Name));
        }

        Show();
        _lstIndex.ListIndex = Math.Clamp((Host.StartIndex ?? 1) - 1, 0, MaxShops - 1);
        Host.StartIndex = null;
    }

    protected override void OnCloseBox() => Cancel();

    /// <summary>VB6 <c>ShopEditorInit</c>.</summary>
    private void Init()
    {
        if (!Visible || _lstIndex.ListIndex < 0)
        {
            return;
        }

        _editorIndex = _lstIndex.ListIndex + 1;
        _changed.Mark(_editorIndex);
        var shop = Shop;
        _txtName.Text = Vb.Trim(shop.Name);
        _scrlBuy.Value = shop.BuyRate > 0 ? shop.BuyRate : 100;
        if (_cmbItem.ListCount != MaxItems + 1)
        {
            _cmbItem.Clear();
            _cmbCostItem.Clear();
            _cmbItem.AddItem("None");
            _cmbCostItem.AddItem("None");
            for (var i = 1; i <= MaxItems; i++)
            {
                var name = i + ": " + Vb.Trim(State.Items.Definitions[i].Name);
                _cmbItem.AddItem(name);
                _cmbCostItem.AddItem(name);
            }
        }

        _cmbCostItem.ListIndex = shop.Trades[1].CostItem;
        _txtCostValue.Text = Vb.Str(shop.Trades[1].CostValue);
        _cmbItem.ListIndex = shop.Trades[1].Item;
        _txtItemValue.Text = Vb.Str(shop.Trades[1].ItemValue);
        UpdateShopTrade();
    }

    /// <summary>VB6 <c>UpdateShopTrade</c>.</summary>
    private void UpdateShopTrade(int position = 0)
    {
        _lstTradeItem.Clear();
        var items = State.Items.Definitions;
        for (var i = 1; i <= MaxTrades; i++)
        {
            var t = Shop.Trades[i];
            _lstTradeItem.AddItem(t.Item == 0 && t.CostItem == 0
                ? "Empty Trade Slot"
                : $"{i}: {t.ItemValue}x {ItemName(items, t.Item)} for {t.CostValue}x {ItemName(items, t.CostItem)}");
        }

        _lstTradeItem.ListIndex = position;
    }

    private static string ItemName(ItemDefinition[] items, int n) => n >= 1 && n < items.Length ? Vb.Trim(items[n].Name) : string.Empty;

    private void UpdateTrade()
    {
        var position = _lstTradeItem.ListIndex;
        var index = position + 1;
        if (index == 0 || _editorIndex == 0)
        {
            return;
        }

        var t = Shop.Trades[index];
        t.Item = Math.Max(0, _cmbItem.ListIndex);
        t.ItemValue = Vb.Long(_txtItemValue.Text);
        t.CostItem = Math.Max(0, _cmbCostItem.ListIndex);
        t.CostValue = Vb.Long(_txtCostValue.Text);
        UpdateShopTrade(position);
    }

    private void DeleteTrade()
    {
        var index = _lstTradeItem.ListIndex + 1;
        if (index == 0 || _editorIndex == 0)
        {
            return;
        }

        var t = Shop.Trades[index];
        t.Item = t.ItemValue = t.CostItem = t.CostValue = 0;
        UpdateShopTrade();
    }

    /// <summary>
    /// The form's Delete button: VB6 had no handler for it (the button did nothing). It now clears the shop, the
    /// way the other editors' Delete buttons clear their entry.
    /// </summary>
    private void Delete()
    {
        if (_editorIndex == 0)
        {
            return;
        }

        var shop = new ShopDefinition();
        Common.Persistence.Vb6Binary.Read(Common.Persistence.Vb6Binary.Write(shop), Shop);
        Vb.Rename(_lstIndex, _editorIndex, string.Empty);
        Init();
    }

    /// <summary>VB6 <c>txtName_Validate</c>.</summary>
    private void NameValidate()
    {
        if (_editorIndex == 0)
        {
            return;
        }

        Shop.Name = VbString.ToFixed(Vb.Trim(_txtName.Text), NameLength);
        Vb.Rename(_lstIndex, _editorIndex, Vb.Trim(Shop.Name));
    }

    /// <summary>VB6 <c>ShopEditorCancel</c>.</summary>
    private void Cancel()
    {
        _changed.Cancel();
        _editorIndex = 0;
        Hide();
    }
}
