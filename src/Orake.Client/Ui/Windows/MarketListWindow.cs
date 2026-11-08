using System.Globalization;
using Orake.Client.Graphics;
using Orake.Common.Game;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.Ui.Windows;

/// <summary>
/// The player market's listing (VB6 <c>DrawMarketList</c>, <c>MarketList_MouseDown</c>/<c>MouseUp</c>, the search box
/// in <c>HandleKeyPresses</c>/<c>HandleMenuKeyPresses</c>; opened by <c>HandleOpenMarket</c>). Ten listings a page with
/// search, buy, page buttons and the button to our own listings (<see cref="MarketTradeWindow"/>).
/// </summary>
/// <remarks>
/// Changed from VB6: "No match found." is a battle message instead of a message box.
/// </remarks>
public sealed class MarketListWindow : HudWindow
{
    private readonly MarketSession _market;

    public MarketListWindow(Hud hud, MarketSession market) : base(hud, GuiWindowId.MarketList)
    {
        _market = market;
        Client.Market.MarketChanged += () => _market.Sort(State.Economy.Market);
        Client.Market.MarketOpened += Open;
    }

    /// <summary>Typed text goes to the search box while it has the keyboard.</summary>
    public override bool WantsTextInput => Hud.TextFieldFocused && _market.Focus == MarketField.Search;

    /// <summary>VB6 <c>HandleOpenMarket</c>: <c>SortMarketData</c> then <c>OpenMarketList</c>.</summary>
    public void Open()
    {
        _market.Sort(State.Economy.Market);
        _market.Open();
        Hud.SetVisible(GuiWindowId.MarketList, true);
    }

    /// <summary>VB6 <c>DrawMarketList</c>.</summary>
    public override void Draw()
    {
        var a = Area;
        R.RenderTexture(TextureSet.Gui, 50, a.X, a.Y, 0, 0, a.Width, a.Height, a.Width, a.Height);
        for (var button = 63; button <= 67; button++)
        {
            Hud.DrawButton(button, a.X + Layout.Buttons[button].X, a.Y + Layout.Buttons[button].Y);
        }

        var search = _market.SearchText + (WantsTextInput ? Caret : string.Empty);
        R.RenderText(MarketSession.FitEnd(search, 139, R.TextWidth), a.X + 419, a.Y + 11, VbColors.White);

        var market = State.Economy.Market;
        foreach (var (row, pos) in _market.PageRows())
        {
            var slot = _market.SlotAt(row);
            if (slot == 0 || market[slot].Status == MarketSession.StatusNone)
            {
                R.RenderText("Empty", a.X + 49, a.Y + 66 + (35 * pos), VbColors.White);
                continue;
            }

            var listing = market[slot];
            var colour = _market.CurSelected == slot ? VbColors.Yellow : VbColors.White;
            var item = State.Items.Item(listing.ItemNum);
            if (item is { Pic: > 0 })
            {
                Tooltips.DrawItemIcon(R, item, a.X + 15, a.Y + 59 + (35 * pos));
            }

            R.RenderText(row.ToString(CultureInfo.InvariantCulture), a.X + 14, a.Y + 55 + (35 * pos), colour);
            if (item is not null)
            {
                R.RenderText(item.Name.Trim(), a.X + 49, a.Y + 58 + (35 * pos), colour);
            }

            R.RenderText("Amount: " + listing.ItemAmount.ToString(CultureInfo.InvariantCulture), a.X + 49, a.Y + 74 + (35 * pos), colour);
            R.RenderText(listing.SellerName.Trim(), a.X + 237, a.Y + 66 + (35 * pos), colour);
            R.RenderText(listing.Price > 0 ? "$" + listing.Price.ToString("#,###,###,###", CultureInfo.InvariantCulture) : "Free",
                a.X + 356, a.Y + 66 + (35 * pos), colour);
            var status = listing.Status switch
            {
                MarketSession.StatusAvailable => "Available",
                MarketSession.StatusSold => "Sold",
                MarketSession.StatusExpired => "Expired",
                _ => string.Empty,
            };
            R.RenderText(status, a.X + 477, a.Y + 66 + (35 * pos), colour);
        }
    }

    /// <summary>The description of the hovered listing's item (drawn last so other text doesn't overlap it, as in VB6).</summary>
    public override void DrawOverlay()
    {
        var a = Area;
        var market = State.Economy.Market;
        foreach (var (row, pos) in _market.PageRows())
        {
            var slot = _market.SlotAt(row);
            if (slot == 0 || market[slot].Status == MarketSession.StatusNone || !MouseOver(a.X + 15, a.Y + 59 + (35 * pos), 32, 32))
            {
                continue;
            }

            var description = Layout[GuiWindowId.Description];
            var x = a.X + a.Width + description.Width > Layout.ScreenWidth ? Layout.ScreenWidth - description.Width : a.X + a.Width;
            Tooltips.DrawItemDesc(Hud, market[slot].ItemNum, x, a.Y + 100);
            return;
        }
    }

    /// <summary>VB6 <c>MarketList_MouseDown</c>: presses a button, focuses the search box, or selects a listing.</summary>
    public override void MouseDown(MouseButton button)
    {
        var a = Area;
        for (var i = 63; i <= 67; i++)
        {
            var b = Layout.Buttons[i];
            if (b.Contains(a.X + b.X, a.Y + b.Y, Mouse.X, Mouse.Y))
            {
                b.State = GuiButton.Clicked;
            }
        }

        if (MouseOver(a.X + 417, a.Y + 10, 142, 17))
        {
            _market.FocusField(MarketField.Search);
            Hud.TextFieldFocused = true;
        }

        var market = State.Economy.Market;
        foreach (var (row, pos) in _market.PageRows())
        {
            var slot = _market.SlotAt(row);
            if (slot > 0 && market[slot].Status != MarketSession.StatusNone && MouseOver(a.X + 15, a.Y + 59 + (35 * pos), 565, 31))
            {
                _market.CurSelected = slot;
                break;
            }
        }
    }

    /// <summary>VB6 <c>MarketList_MouseUp</c>: search, buy, our listings, page left and right.</summary>
    public override void MouseUp(MouseButton button)
    {
        var a = Area;
        for (var i = 63; i <= 67; i++)
        {
            var b = Layout.Buttons[i];
            if (!b.Contains(a.X + b.X, a.Y + b.Y, Mouse.X, Mouse.Y))
            {
                continue;
            }

            switch (i)
            {
                case 63:
                    Search();
                    break;
                case 66:
                    if (_market.CurSelected > 0 && State.Economy.Market[_market.CurSelected].Status == MarketSession.StatusAvailable)
                    {
                        Client.Market.SendBuyMarketData(_market.CurSelected);
                    }

                    break;
                case 67:
                    _market.CheckMine(State.Economy.Market, State.Me?.Name ?? string.Empty);
                    Hud.SetVisible(GuiWindowId.MarketTrade, true);
                    Hud.SetVisible(GuiWindowId.MarketList, false);
                    break;
                case 64:
                    _market.PreviousPage();
                    break;
                case 65:
                    _market.NextPage();
                    break;
            }

            Hud.PlaySound(Hud.SoundButtonClick);
        }
    }

    /// <summary>VB6 <c>HandleKeyPresses</c> (typing) and <c>HandleMenuKeyPresses</c> (Enter searches).</summary>
    public override void TextInput(char c)
    {
        if (c == '\r' && _market.SearchText.Trim().Length > 0)
        {
            Search();
            _market.Focus = MarketField.None;
            Hud.TextFieldFocused = false;
            return;
        }

        _market.Type(c);
    }

    public override void Closed()
    {
        if (_market.Focus == MarketField.Search)
        {
            _market.Focus = MarketField.None;
            Hud.TextFieldFocused = false;
        }
    }

    /// <summary>VB6 <c>chatShowLine</c>: the caret, blinking every 500 ms.</summary>
    private string Caret => Context.Tick / 500 % 2 == 0 ? "|" : string.Empty;

    /// <summary>VB6 <c>SearchItem</c>.</summary>
    private void Search()
    {
        if (!_market.Search(State.Economy.Market, _market.SearchText.Trim(), n => State.Items.Item(n)?.Name ?? string.Empty))
        {
            Hud.CreateBattleMsg("No match found.", ChatColor.BrightRed);
        }
    }
}
