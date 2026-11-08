using Orake.Client.Graphics;

namespace Orake.Client.Ui.Windows;

/// <summary>
/// Our own market listings (VB6 <c>DrawMarketTrade</c>, <c>MarketTrade_MouseDown</c>/<c>MouseUp</c>, the amount and
/// price fields in <c>HandleKeyPresses</c>): listing 1, and listing 2 for members, each with an item (double-click one
/// in the inventory, see <see cref="OfferInventoryItem"/>), amount and price, and sell / take back / collect pay buttons.
/// </summary>
/// <remarks>
/// Changed from VB6: a noted item in listing 1 was drawn at the market list's position; it is drawn in its slot.
/// </remarks>
public sealed class MarketTradeWindow : HudWindow
{
    private static readonly (MarketField Field, int Y)[] Fields =
        [(MarketField.Amount1, 47), (MarketField.Price1, 70), (MarketField.Amount2, 177), (MarketField.Price2, 200)];

    private readonly MarketSession _market;

    public MarketTradeWindow(Hud hud, MarketSession market) : base(hud, GuiWindowId.MarketTrade)
    {
        _market = market;
    }

    /// <summary>Typed text goes to the focused amount or price field.</summary>
    public override bool WantsTextInput => Hud.TextFieldFocused && _market.Focus is not (MarketField.None or MarketField.Search);

    private bool IsMember => State.Me is { IsMember: > 0 };

    /// <summary>
    /// VB6 <c>Inventory_DoubleClick</c>'s market part, for the inventory window to call while this window is open:
    /// puts the slot's item in a free listing. Returns true when the window used the double click (VB6 then stopped).
    /// </summary>
    public bool OfferInventoryItem(int inventorySlot)
    {
        if (!Visible || inventorySlot is < 1 or > Common.Game.GameConstants.MaxPlayerInventory)
        {
            return false;
        }

        _market.OfferItem(State.Items.Inventory[inventorySlot].ItemNum, IsMember);
        return true;
    }

    /// <summary>VB6 <c>DrawMarketTrade</c>.</summary>
    public override void Draw()
    {
        var a = Area;
        var market = State.Economy.Market;
        R.RenderTexture(TextureSet.Gui, 51, a.X, a.Y, 0, 0, a.Width, a.Height, a.Width, a.Height);
        for (var button = 68; button <= 74; button++)
        {
            if (_market.CanUseTradeButton(button, market, IsMember))
            {
                Hud.DrawButton(button, a.X + Layout.Buttons[button].X, a.Y + Layout.Buttons[button].Y);
            }
        }

        var caret = Context.Tick / 500 % 2 == 0 ? "|" : string.Empty;
        foreach (var (field, y) in Fields)
        {
            var text = _market[field] + (WantsTextInput && _market.Focus == field ? caret : string.Empty);
            R.RenderText(MarketSession.FitEnd(text, 141, R.TextWidth), a.X + 88, a.Y + y, VbColors.White);
        }

        DrawListingItem(_market.Market1ItemNum, a.X, a.Y);
        DrawListingItem(_market.Market2ItemNum, a.X, a.Y + 130);
    }

    /// <summary>VB6 <c>MarketTrade_MouseDown</c>: presses a usable button, or gives a field the keyboard.</summary>
    public override void MouseDown(MouseButton button)
    {
        var a = Area;
        for (var i = 68; i <= 74; i++)
        {
            var b = Layout.Buttons[i];
            if (_market.CanUseTradeButton(i, State.Economy.Market, IsMember) && b.Contains(a.X + b.X, a.Y + b.Y, Mouse.X, Mouse.Y))
            {
                b.State = GuiButton.Clicked;
            }
        }

        foreach (var (field, y) in Fields)
        {
            if (MouseOver(a.X + 88, a.Y + y, 140, 15))
            {
                _market.FocusField(field);
                Hud.TextFieldFocused = true;
            }
        }
    }

    /// <summary>VB6 <c>MarketTrade_MouseUp</c>.</summary>
    public override void MouseUp(MouseButton button)
    {
        var a = Area;
        for (var i = 68; i <= 74; i++)
        {
            var b = Layout.Buttons[i];
            if (_market.CanUseTradeButton(i, State.Economy.Market, IsMember) && b.Contains(a.X + b.X, a.Y + b.Y, Mouse.X, Mouse.Y))
            {
                Click(i);
                Hud.PlaySound(Hud.SoundButtonClick);
            }
        }
    }

    public override void TextInput(char c) => _market.Type(c);

    public override void Closed()
    {
        if (_market.Focus is not (MarketField.None or MarketField.Search))
        {
            _market.Focus = MarketField.None;
            Hud.TextFieldFocused = false;
        }
    }

    private void Click(int button)
    {
        var m = _market;
        var sender = Client.Market;
        switch (button)
        {
            case 68:
                BackToList();
                break;
            case 69 when m.MyMarket1 <= 0 && m.Market1ItemNum > 0:
                m.Amount1Text = m.Amount1Text.Replace(",", string.Empty, StringComparison.Ordinal);
                m.Market1Amount = MarketSession.ParseField(m.Amount1Text, m.Market1Amount);
                m.Price1Text = m.Price1Text.Replace(",", string.Empty, StringComparison.Ordinal);
                m.Market1Price = MarketSession.ParseField(m.Price1Text, m.Market1Price);
                sender.SendMarketSellItem(m.Market1ItemNum, m.Market1Amount, m.Market1Price, 0);
                BackToList();
                break;
            case 70 when m.MyMarket1 > 0 && m.Market1ItemNum > 0:
                sender.SendTakeMarketData(m.MyMarket1);
                BackToList();
                break;
            case 71 when m.MyMarket1 > 0 && m.Market1ItemNum > 0:
                sender.SendGetMarketPay(m.MyMarket1);
                BackToList();
                break;
            case 72 when IsMember && m.MyMarket2 <= 0 && m.Market2ItemNum > 0:
                m.Amount2Text = m.Amount2Text.Replace(",", string.Empty, StringComparison.Ordinal);
                m.Market2Amount = MarketSession.ParseField(m.Amount2Text, m.Market2Amount);
                m.Price2Text = m.Price2Text.Replace(",", string.Empty, StringComparison.Ordinal);
                m.Market2Price = MarketSession.ParseField(m.Price2Text, m.Market2Price);
                sender.SendMarketSellItem(m.Market2ItemNum, m.Market2Amount, m.Market2Price, 1);
                BackToList();
                break;
            case 73 when m.MyMarket2 > 0 && m.Market2ItemNum > 0:
                sender.SendTakeMarketData(m.MyMarket2); // VB6 left the window open here
                break;
            case 74 when m.MyMarket2 > 0 && m.Market2ItemNum > 0:
                sender.SendGetMarketPay(m.MyMarket2);
                BackToList();
                break;
        }
    }

    private void BackToList()
    {
        Hud.SetVisible(GuiWindowId.MarketTrade, false);
        Hud.SetVisible(GuiWindowId.MarketList, true);
    }

    /// <summary>A listing's item name and icon (VB6 <c>DrawMarketTrade</c>'s "Market" block; listing 2 is 130 pixels lower).</summary>
    private void DrawListingItem(int itemNum, int x, int y)
    {
        if (itemNum <= 0 || State.Items.Item(itemNum) is not { } item)
        {
            return;
        }

        R.RenderText(item.Name.Trim(), x + 48, y + 20, VbColors.White);
        Tooltips.DrawItemIcon(R, item, x + 13, y + 13);
    }
}
