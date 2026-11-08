using Microsoft.Xna.Framework;
using Orake.Client.Core.State;
using Orake.Client.Graphics;
using Orake.Common.Game;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.Ui.Windows;

/// <summary>
/// Trading with another player (VB6 <c>DrawTrade</c>, <c>DrawTradeItemDesc</c>, <c>DrawTheirTradeItemDesc</c>,
/// <c>Trade_MouseDown</c>/<c>MouseUp</c>/<c>DoubleClick</c>, and the window part of <c>HandleTrade</c>/<c>HandleCloseTrade</c>):
/// our offer on the left, theirs on the right, what each is worth, the accept status, and the accept (25) and
/// decline (26) buttons, which VB6 placed by screen position. Double-click one of our items to take it back.
/// Offering starts in the inventory (VB6 <c>Inventory_DoubleClick</c> while <c>InTrade</c>, <see cref="OfferItem"/>); an
/// inventory item dropped on the trade window is offered too.
/// </summary>
public sealed class TradeWindow : HudWindow
{
    /// <summary>VB6 <c>TradeTop</c>, <c>TradeLeft</c>, <c>TradeOffsetY</c>, <c>TradeOffsetX</c>, <c>TradeColumns</c>.</summary>
    public const int TradeTop = 10, TradeLeft = 12, TradeOffsetY = 3, TradeOffsetX = 3, TradeColumns = 5;

    /// <summary>VB6 buttons 25 (accept) and 26 (decline).</summary>
    public const int AcceptButton = 25, DeclineButton = 26;

    public TradeWindow(Hud hud)
        : base(hud, GuiWindowId.Trade)
    {
        var trade = Client.Trade;
        trade.TradeOpened += () =>
        {
            // VB6 HandleTrade: show the trade and the inventory.
            Hud.SetVisible(GuiWindowId.Trade, true);
            Hud.SetVisible(GuiWindowId.Inventory, true);
        };
        trade.TradeClosed += () => Hud.SetVisible(GuiWindowId.Trade, false);
    }

    /// <summary>VB6 <c>TradeStatus</c>: the text under the offers for an accept status.</summary>
    public static string StatusText(TradeStatus status) => status switch
    {
        TradeStatus.PartnerAccepted => "Other player has accepted.",
        TradeStatus.WaitingForPartner => "Waiting for other player to accept.",
        _ => string.Empty,
    };

    /// <summary>VB6 <c>DrawTrade</c>'s worth lines ("Your worth: n", "Their worth: n"; the plain number, no "g").</summary>
    public static (string Yours, string Theirs) WorthText(EconomyState economy) =>
        ("Your worth: " + economy.YourWorth.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "Their worth: " + economy.TheirWorth.ToString(System.Globalization.CultureInfo.InvariantCulture));

    /// <summary>
    /// The top-left of offer slot <paramref name="slot"/> as <c>DrawTrade</c> drew it: ours from (x + 29 + TradeLeft,
    /// y + 31 + TradeTop), theirs from (x + 257 + TradeLeft, y + 31 + TradeTop - 2). VB6 <c>IsTradeItem</c> tested their
    /// slots 12 pixels further right (from the window's middle + 29) and 2 lower; the drawn position is tested here.
    /// </summary>
    public static Point SlotPosition(GuiWindow area, int slot, bool yours) =>
        ItemGrid.SlotPosition(
            area.X + (yours ? 29 : 257) + TradeLeft,
            area.Y + 31 + TradeTop - (yours ? 0 : 2),
            TradeOffsetX,
            TradeOffsetY,
            TradeColumns,
            slot);

    /// <summary>
    /// VB6 <c>IsTradeItem</c>, returning the offer slot (1-based) whose item is under the point, or 0. (VB6 returned the
    /// item number, then used it both for the description and as the slot to take back; see <see cref="DoubleClick"/>.)
    /// </summary>
    public static int SlotAt(GuiWindow area, EconomyState economy, ItemState items, int x, int y, bool yours)
    {
        for (var i = 1; i <= MaxPlayerInventory; i++)
        {
            if (OfferedItem(economy, items, i, yours) is >= 1 and <= MaxItems && ItemGrid.IconContains(SlotPosition(area, i, yours), x, y))
            {
                return i;
            }
        }

        return 0;
    }

    /// <summary>The item number in an offer slot (ours is looked up in our inventory, VB6 <c>GetPlayerInvItemNum(TradeYourOffer(i).Num)</c>).</summary>
    public static int OfferedItem(EconomyState economy, ItemState items, int slot, bool yours)
    {
        if (!yours)
        {
            return economy.TheirOffer[slot].ItemNum;
        }

        var inventorySlot = economy.YourOffer[slot].InventorySlot;
        return inventorySlot is >= 1 and <= MaxPlayerInventory ? items.Inventory[inventorySlot].ItemNum : 0;
    }

    /// <summary>VB6 <c>DrawTrade</c>.</summary>
    public override void Draw()
    {
        var a = Area;
        var economy = State.Economy;

        // VB6 took the height from the width (480), sampling below the 384-pixel picture; drawn at the window's size here.
        WindowArt.Background(R, 27, a);
        for (var i = 1; i <= MaxPlayerInventory; i++)
        {
            if (State.Items.Item(OfferedItem(economy, State.Items, i, true)) is { } mine)
            {
                var at = SlotPosition(a, i, true);
                ItemGrid.DrawItem(R, mine, economy.YourOffer[i].Value, at.X, at.Y, 21);
            }

            if (State.Items.Item(economy.TheirOffer[i].ItemNum) is { } theirs)
            {
                var at = SlotPosition(a, i, false);
                ItemGrid.DrawItem(R, theirs, economy.TheirOffer[i].Value, at.X, at.Y, 21);
            }
        }

        foreach (var number in new[] { AcceptButton, DeclineButton })
        {
            var button = Layout.Buttons[number];
            Hud.DrawButton(number, button.X, button.Y);
        }

        var (yours, theirsWorth) = WorthText(economy);
        R.RenderText(yours, a.X + 21, a.Y + 299, VbColors.White);
        R.RenderText(theirsWorth, a.X + 250, a.Y + 299, VbColors.White);
        var status = StatusText(economy.TradeStatus);
        R.RenderText(status, a.X + GuiLayout.VbLong((a.Width / 2.0) - (R.TextWidth(status) / 2.0)), a.Y + 317, VbColors.Yellow);
    }

    /// <summary>
    /// VB6 <c>DrawTradeItemDesc</c> and <c>DrawTheirTradeItemDesc</c>, right of the window. VB6 showed plain items; the
    /// random stats are shown here (ours from our inventory, theirs as sent).
    /// </summary>
    public override void DrawOverlay()
    {
        var economy = State.Economy;
        var (x, y) = (Area.X + 480 + 10, Area.Y);
        var mine = SlotAt(Area, economy, State.Items, Mouse.X, Mouse.Y, true);
        if (mine > 0)
        {
            var inventorySlot = economy.YourOffer[mine].InventorySlot;
            Tooltips.DrawItemDesc(Hud, OfferedItem(economy, State.Items, mine, true), x, y, random: State.Items.RandomInventory[inventorySlot]);
        }

        var theirs = SlotAt(Area, economy, State.Items, Mouse.X, Mouse.Y, false);
        if (theirs > 0)
        {
            Tooltips.DrawItemDesc(Hud, economy.TheirOffer[theirs].ItemNum, x, y, random: economy.TheirOffer[theirs].Random);
        }
    }

    /// <summary>VB6 <c>Trade_MouseDown</c>: presses accept or decline.</summary>
    public override void MouseDown(MouseButton button)
    {
        foreach (var number in new[] { AcceptButton, DeclineButton })
        {
            var b = Layout.Buttons[number];
            if (b.Contains(b.X, b.Y, Mouse.X, Mouse.Y))
            {
                b.State = GuiButton.Clicked;
            }
        }
    }

    /// <summary>VB6 <c>Trade_MouseUp</c>: accepts or declines. An inventory item dropped here is offered (an addition).</summary>
    public override void MouseUp(MouseButton button)
    {
        if (Hud.DragInvSlot > 0)
        {
            OfferItem(Hud, Hud.DragInvSlot);
            Hud.DragInvSlot = 0;
        }

        foreach (var number in new[] { AcceptButton, DeclineButton })
        {
            var b = Layout.Buttons[number];
            if (b.Contains(b.X, b.Y, Mouse.X, Mouse.Y) && b.State == GuiButton.Clicked)
            {
                if (number == AcceptButton)
                {
                    Client.Trade.SendAcceptTrade();
                }
                else
                {
                    Client.Trade.SendDeclineTrade();
                }

                Hud.PlaySound(Hud.SoundButtonClick);
            }
        }

        Layout.ResetClickedButtons();
    }

    /// <summary>
    /// VB6 <c>Trade_DoubleClick</c>: takes one of our items back. VB6 sent the item's number as the offer slot, which
    /// only worked when they happened to match; the offer slot is sent here.
    /// </summary>
    public override void DoubleClick()
    {
        var slot = SlotAt(Area, State.Economy, State.Items, Mouse.X, Mouse.Y, true);
        if (slot > 0)
        {
            Client.Trade.SendUntradeItem(slot);
        }
    }

    /// <summary>
    /// VB6 <c>Inventory_DoubleClick</c> while <c>InTrade</c>: offers an inventory item. Nothing happens when it is
    /// already offered in full; a stack or currency asks how many, anything else is offered at once.
    /// </summary>
    public static void OfferItem(Hud hud, int inventorySlot)
    {
        var state = hud.Context.State;
        var economy = state.Economy;
        if (economy.InTrade <= 0 || inventorySlot is < 1 or > MaxPlayerInventory || state.Items.Item(state.Items.Inventory[inventorySlot].ItemNum) is not { } item)
        {
            return;
        }

        var stack = item.Type == (byte)ItemType.Currency || item.Stackable != 0;
        for (var i = 1; i <= MaxPlayerInventory; i++)
        {
            var offer = economy.YourOffer[i];
            if (offer.InventorySlot == inventorySlot && (!stack || offer.Value == state.Items.Inventory[inventorySlot].Value))
            {
                return;
            }
        }

        if (stack)
        {
            hud.AskCurrency(CurrencyMenu.Trade, "How many do you want to trade?", inventorySlot);
            return;
        }

        hud.Context.Client.Trade.SendTradeItem(inventorySlot, 0);
    }
}
