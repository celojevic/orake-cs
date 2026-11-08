namespace Orake.Client.Ui;

/// <summary>What the amount box (the Currency window) is asking for (VB6 <c>CurrencyMenu</c>).</summary>
public enum CurrencyMenu : byte
{
    None = 0,

    /// <summary>Drop an inventory item (<see cref="Hud.CurrencyItem"/> is the inventory slot).</summary>
    Drop = 1,

    /// <summary>Deposit an inventory item in the bank ("N" + amount deposits notes).</summary>
    Deposit = 2,

    /// <summary>Withdraw a bank item (<see cref="Hud.CurrencyItem"/> is the bank slot; "N" + amount withdraws notes).</summary>
    Withdraw = 3,

    /// <summary>Offer an inventory item in the trade.</summary>
    Trade = 4,

    /// <summary>Sell an inventory item to the open shop.</summary>
    Sell = 5,

    /// <summary>Put a bank item up for auction (<see cref="Hud.CurrencyItem"/> is the bank slot).</summary>
    AddAuction = 6,
}

/// <summary>
/// The state the amount box works on (VB6 <c>CurrencyMenu</c>, <c>CurrencyText</c>, <c>tmpCurrencyItem</c>): windows that
/// need an amount call <see cref="AskCurrency"/>, the Currency window shows <see cref="CurrencyText"/> and on Accept runs
/// VB6 <c>Currency_MouseUp</c>'s case for <see cref="CurrencyMenu"/>.
/// </summary>
public sealed partial class Hud
{
    /// <summary>VB6 <c>CurrencyMenu</c>.</summary>
    public CurrencyMenu CurrencyMenu { get; set; }

    /// <summary>VB6 <c>CurrencyText</c>: the question shown in the amount box.</summary>
    public string CurrencyText { get; set; } = string.Empty;

    /// <summary>VB6 <c>tmpCurrencyItem</c>: the inventory or bank slot the amount is for.</summary>
    public int CurrencyItem { get; set; }

    /// <summary>
    /// VB6 <c>IsPickingAuction</c>: the auction window asked for a bank item, so double-clicking one in the bank asks
    /// how many to auction instead of withdrawing it.
    /// </summary>
    public bool PickingAuction { get; set; }

    /// <summary>
    /// Opens the amount box (VB6 <c>CurrencyMenu = n: CurrencyText = ...: tmpCurrencyItem = slot: sDialogue = "":
    /// GUIWindow(GUI_CURRENCY).visible = True: inChat = True</c>).
    /// </summary>
    public void AskCurrency(CurrencyMenu menu, string text, int item)
    {
        CurrencyMenu = menu;
        CurrencyText = text;
        CurrencyItem = item;
        SetVisible(GuiWindowId.Currency, true);
        InChat = true;
    }
}
