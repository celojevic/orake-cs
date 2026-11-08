using System.Globalization;
using Microsoft.Xna.Framework;
using Orake.Client.Graphics;
using Orake.Common.Game;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.Ui.Windows;

/// <summary>
/// The auction house (VB6 <c>DrawMarket</c>, <c>Market_MouseDown</c>/<c>MouseUp</c>, the <c>frmMain.lstAuctions</c>
/// list box with <c>ReloadMarket</c>/<c>lstAuctions_Click</c>; opened by <c>HandleOpenAuction</c>): the auctions, the
/// selected one's description and price, bid / remove-bid and the button to add an auction (<see cref="AddMarketWindow"/>).
/// </summary>
/// <remarks>
/// Changed from VB6: the list box is drawn in the window (rows of the default font, the wheel scrolls it); the
/// main menu music toggle check that VB6 copied into <c>Market_MouseUp</c> (buttons 48 and 49) is left out.
/// </remarks>
public sealed class MarketWindow : HudWindow
{
    private int _scroll;

    public MarketWindow(Hud hud) : base(hud, GuiWindowId.Market)
    {
        Client.Market.AuctionsUpdated += AuctionsUpdated;
    }

    /// <summary>VB6 <c>CurrentAuction</c>: the selected auction, 0 for none.</summary>
    public int CurrentAuction { get; set; }

    /// <summary>VB6 <c>lstAuctions</c>' rectangle: 10 pixels in from the window, 50 pixels shorter (VB6 <c>Form_Load</c>).</summary>
    private Rectangle ListBounds => new(Area.X + 10, Area.Y + 10, Area.Width - 20, Area.Height - 50);

    private int RowHeight => R.Fonts.Default.LineHeight;

    /// <summary>
    /// VB6 <c>ReloadMarket</c>: the list box line for an auction, or "Empty".
    /// </summary>
    public static string AuctionLine(Auction auction, Func<int, string> itemName) =>
        auction.Owner.Trim().Length > 0 && auction.Item != 0
            ? $"{itemName(auction.Item).Trim()} ({auction.Amount.ToString(CultureInfo.InvariantCulture)}) - {auction.Owner.Trim()}"
            : "Empty";

    /// <summary>VB6 <c>DrawMarket</c> and the list box.</summary>
    public override void Draw()
    {
        var a = Area;
        R.RenderTexture(TextureSet.Gui, 20, a.X, a.Y, 0, 0, a.Width, a.Height, a.Width, a.Height);
        DrawList();
        for (var i = 14; i <= 15; i++)
        {
            var button = Layout.Buttons[i];
            var picture = button.PicNum;
            if (i == 14 && IsMine(CurrentAuction))
            {
                picture = Layout.Buttons[40].PicNum;
            }

            DrawButton(i, picture, a.X + button.X, a.Y + button.Y);
        }

        if (CurrentAuction > 0 && State.Economy.Auctions[CurrentAuction] is { } auction && auction.Owner.Trim().Length > 0)
        {
            var x = a.X + a.Width - 450;
            Tooltips.DrawItemDesc(Hud, auction.Item, x, a.Y, random: auction.ItemRand);
            var description = State.Items.Item(auction.Item)?.Description ?? string.Empty;
            var y = a.Y + Layout[GuiWindowId.Description].Height + (description.Trim('\0', ' ').Length > 0 ? 94 : 10);
            DrawItemCost(CurrentAuction, x, y);
        }
    }

    /// <summary>VB6 <c>Market_MouseDown</c>, plus a click in the list box (VB6 <c>lstAuctions_Click</c>).</summary>
    public override void MouseDown(MouseButton button)
    {
        var a = Area;
        for (var i = 14; i <= 15; i++)
        {
            var b = Layout.Buttons[i];
            if (b.Contains(a.X + b.X, a.Y + b.Y, Mouse.X, Mouse.Y))
            {
                b.State = GuiButton.Clicked;
            }
        }

        var list = ListBounds;
        if (list.Contains(Mouse))
        {
            var index = _scroll + ((Mouse.Y - list.Y) / RowHeight) + 1;
            if (index is >= 1 and <= MaxAuctions && AuctionLine(State.Economy.Auctions[index], ItemName) != "Empty")
            {
                CurrentAuction = index;
            }
        }
    }

    /// <summary>VB6 <c>Market_MouseUp</c>: bid (or remove our own auction), or go to the add-auction window.</summary>
    public override void MouseUp(MouseButton button)
    {
        var a = Area;
        for (var i = 14; i <= 15; i++)
        {
            var b = Layout.Buttons[i];
            if (!b.Contains(a.X + b.X, a.Y + b.Y, Mouse.X, Mouse.Y) || b.State != GuiButton.Clicked)
            {
                continue;
            }

            if (i == 14 && CurrentAuction > 0)
            {
                if (IsMine(CurrentAuction))
                {
                    Client.Market.SendRemoveBid(CurrentAuction);
                }
                else
                {
                    Client.Market.SendBid(CurrentAuction);
                }
            }
            else if (i == 15)
            {
                Hud.SetVisible(GuiWindowId.Market, false);
                Hud.SetVisible(GuiWindowId.AddMarket, true);
                Hud.InChat = true;
            }

            Hud.PlaySound(Hud.SoundButtonClick);
        }
    }

    /// <summary>The wheel scrolls the list box.</summary>
    public override bool MouseScroll(bool down)
    {
        var rows = Math.Max(1, ListBounds.Height / RowHeight);
        _scroll = Math.Clamp(_scroll + (down ? 1 : -1), 0, Math.Max(0, MaxAuctions - rows));
        return false;
    }

    /// <summary>VB6 <c>HandleOpenAuction</c>: <c>ReloadMarket</c> (drops the selection), shows the window when asked.</summary>
    private void AuctionsUpdated(bool show)
    {
        CurrentAuction = 0;
        if (show)
        {
            Hud.SetVisible(GuiWindowId.Market, true);
        }

        Hud.Window<AddMarketWindow>()?.ResetSelection();
    }

    private bool IsMine(int auction) =>
        auction is >= 1 and <= MaxAuctions && State.Me is { } me
        && string.Equals(State.Economy.Auctions[auction].Owner.Trim(), me.Name.Trim(), StringComparison.OrdinalIgnoreCase);

    private string ItemName(int itemNum) => State.Items.Item(itemNum)?.Name ?? string.Empty;

    private void DrawList()
    {
        var list = ListBounds;
        R.Fill(list, Color.White);
        R.Outline(list, new Color(90, 90, 90));
        var rows = list.Height / RowHeight;
        for (var row = 0; row < rows; row++)
        {
            var index = _scroll + row + 1;
            if (index > MaxAuctions)
            {
                break;
            }

            var y = list.Y + (row * RowHeight);
            if (index == CurrentAuction)
            {
                R.Fill(new Rectangle(list.X + 1, y, list.Width - 2, RowHeight), new Color(0, 0, 128));
            }

            R.RenderText(AuctionLine(State.Economy.Auctions[index], ItemName), list.X + 3, y, index == CurrentAuction ? VbColors.White : VbColors.Black);
        }
    }

    /// <summary>The VB6 button loop with a substitute picture (button 14 shows button 40's picture for our own auction).</summary>
    private void DrawButton(int number, int picture, int x, int y)
    {
        var button = Layout.Buttons[number];
        var (w, h) = (button.Width, button.Height);
        if (button.State == GuiButton.Clicked)
        {
            R.RenderTexture(TextureSet.ButtonClicked, picture, x, y, 0, 0, w, h, w, h);
        }
        else if (MouseOver(x, y, w, h))
        {
            R.RenderTexture(TextureSet.ButtonHover, picture, x, y, 0, 0, w, h, w, h);
            Hud.HoverSound(number);
        }
        else
        {
            R.RenderTexture(TextureSet.Button, picture, x, y, 0, 0, w, h, w, h);
            Hud.HoverSoundEnded(number);
        }
    }

    /// <summary>
    /// VB6 <c>DrawItemCost</c> for an auction (window type 3). As in VB6, the cost is shown with item 1's picture and
    /// name (the currency).
    /// </summary>
    private void DrawItemCost(int auction, int x, int y)
    {
        var record = State.Economy.Auctions[auction];
        if (State.Items.Item(record.Item) is not { } item)
        {
            return;
        }

        R.RenderTexture(TextureSet.Gui, 24, x, y, 0, 0, 190, 36, 190, 36);
        if (State.Items.Item(1) is { } gold)
        {
            if (item.Noted != 0 && item.Stackable != 0)
            {
                R.RenderTexture(MiscTexture.Note, x + 155, y + 2, 0, 0, 32, 32, 32, 32);
                R.RenderTexture(TextureSet.Item, gold.Pic, x + 155 + 4, y + 2 + 4, 0, 0, 24, 24, 32, 32, Tooltips.ItemTint(gold, Tooltips.NotedTransparency));
            }
            else
            {
                R.RenderTexture(TextureSet.Item, gold.Pic, x + 155, y + 2, 0, 0, 32, 32, 32, 32, Tooltips.ItemTint(gold));
            }
        }

        R.RenderText("The market will sell for", x + 4, y + 3, VbColors.DarkGrey);
        R.RenderText($"{record.Price.ToString(CultureInfo.InvariantCulture)} {(State.Items.Item(1)?.Name ?? string.Empty).Trim()}", x + 4, y + 18, VbColors.White);
    }
}
