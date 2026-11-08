using System.Globalization;
using Orake.Client.Graphics;
using Orake.Common.Game;
using Orake.Common.Persistence;

namespace Orake.Client.Ui.Windows;

/// <summary>
/// Adding an auction (VB6 <c>DrawAddMarket</c>, <c>AddMarket_MouseDown</c>/<c>MouseUp</c>): click the picture area
/// to pick an item from the bank (the bank window double click and the currency box finish the pick, see
/// <see cref="PickingAuction"/> and <see cref="SetAuctionItem"/>), type the price, then [Sell].
/// </summary>
/// <remarks>
/// Changed from VB6: VB6 drew this window at the auction window's position but hit-tested it at its own; it is
/// drawn and clicked at its own. The price had its own buffer here; VB6 shared <c>sDialogue</c> with the currency and
/// change-name boxes.
/// </remarks>
public sealed class AddMarketWindow(Hud hud) : HudWindow(hud, GuiWindowId.AddMarket)
{
    private const string Help =
        "First select item from Bank by clicking above. Then pick how many you want to sell. Then write sell price for that item below and then click [Sell]";

    /// <summary>
    /// VB6 <c>IsPickingAuction</c>: the bank was opened to choose the item; its double click asks how many (currency
    /// menu 6). The flag lives on the HUD (<see cref="Hud.PickingAuction"/>) so the bank window sees it too.
    /// </summary>
    public bool PickingAuction
    {
        get => Hud.PickingAuction;
        set => Hud.PickingAuction = value;
    }

    /// <summary>VB6 <c>CurrentAuctionselection</c>: the bank slot chosen, 0 for none.</summary>
    public int Selection { get; private set; }

    /// <summary>VB6 <c>CurrentAuctionValue</c>: how many to auction.</summary>
    public int Value { get; private set; }

    /// <summary>The price being typed (VB6 <c>sDialogue</c> while this window is open).</summary>
    public string Price { get; private set; } = string.Empty;

    /// <summary>Typed text is the price (VB6 <c>HandleKeyPresses</c>), except while the bank is open to pick the item.</summary>
    public override bool WantsTextInput => !Hud.IsVisible(GuiWindowId.Bank);

    /// <summary>
    /// The currency box's "add auction" answer (VB6 <c>CurrencyMenu = 6</c>, for the currency window to call): the
    /// bank slot and the amount, clamped to 1 .. what the bank holds by the caller as VB6 did. Closes the bank.
    /// </summary>
    public void SetAuctionItem(int bankSlot, int amount)
    {
        Value = amount;
        Selection = bankSlot;
        Hud.SetVisible(GuiWindowId.Bank, false);
        PickingAuction = false;
    }

    /// <summary>VB6 <c>HandleOpenAuction</c>: <c>CurrentAuctionselection = CurrentAuctionValue = 0</c>.</summary>
    public void ResetSelection()
    {
        Selection = 0;
        Value = 0;
    }

    /// <summary>VB6 <c>DrawAddMarket</c>.</summary>
    public override void Draw()
    {
        var a = Area;
        R.RenderTexture(TextureSet.Gui, 20, a.X, a.Y, 0, 0, a.Width, a.Height, a.Width, a.Height);
        R.RenderText(ChatBuffer.WordWrap(Help, a.Width - 15, R.TextWidth), a.X + 10, a.Y + 100, VbColors.White);
        const string title = "Sell this item for:";
        R.RenderText(title, a.X + (a.Width / 2) - (R.TextWidth(title) / 2), a.Y + 160, VbColors.Yellow);
        if (!Hud.IsVisible(GuiWindowId.Bank))
        {
            R.RenderText(Price + (Context.Tick / 500 % 2 == 0 ? "|" : string.Empty), a.X + 44, a.Y + 174, VbColors.White);
        }

        Hud.DrawButton(15, a.X + 90, a.Y + Layout.Buttons[15].Y);
        if (Selection > 0 && Value > 1)
        {
            R.RenderText(Value.ToString(CultureInfo.InvariantCulture), a.X + (a.Width / 2) - 32, a.Y + 30 + 50, VbColors.White);
        }
    }

    /// <summary>VB6 <c>AddMarket_MouseDown</c>.</summary>
    public override void MouseDown(MouseButton button)
    {
        var b = Layout.Buttons[15];
        if (b.Contains(Area.X + 90, Area.Y + b.Y, Mouse.X, Mouse.Y))
        {
            b.State = GuiButton.Clicked;
        }
    }

    /// <summary>VB6 <c>AddMarket_MouseUp</c>: [Sell] sends the auction and goes back; the picture area opens the bank to pick.</summary>
    public override void MouseUp(MouseButton button)
    {
        var a = Area;
        var b = Layout.Buttons[15];
        if (b.Contains(a.X + 90, a.Y + b.Y, Mouse.X, Mouse.Y) && b.State == GuiButton.Clicked)
        {
            Client.Market.SendAddAuct(Selection, Value, VbConvert.ValInt(Price));
            ResetSelection();
            Price = string.Empty;
            Hud.SetVisible(GuiWindowId.AddMarket, false);
            Hud.InChat = false;
            Hud.SetVisible(GuiWindowId.Market, true);
            Hud.PlaySound(Hud.SoundButtonClick);
        }

        if (MouseOver(a.X + (a.Width / 2) - 32, a.Y + 30, 64, 64))
        {
            Hud.SetVisible(GuiWindowId.Bank, true);
            PickingAuction = true;
            Hud.PlaySound(Hud.SoundButtonClick);
        }
    }

    /// <summary>VB6 <c>HandleKeyPresses</c> for the add-market box: backspace, or any character but Enter and Tab.</summary>
    public override void TextInput(char c)
    {
        if (c == '\b')
        {
            Price = Price.Length > 0 ? Price[..^1] : Price;
        }
        else if (!char.IsControl(c))
        {
            Price += c;
        }
    }

    /// <summary>Closing the window (e.g. by walking, VB6 <c>CanMove</c>) ends a bank pick (added: VB6 left <c>IsPickingAuction</c> set).</summary>
    public override void Closed() => PickingAuction = false;
}
