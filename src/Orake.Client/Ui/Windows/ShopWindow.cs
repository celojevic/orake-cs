using Orake.Client.Graphics;
using Orake.Client.Input;
using Orake.Common.Game;
using Orake.Common.Text;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.Ui.Windows;

/// <summary>
/// The shop (VB6 <c>DrawShop</c>, <c>DrawShopItemDesc</c>, <c>DrawItemCost</c>, <c>Shop_MouseDown</c>/<c>MouseUp</c>/
/// <c>DoubleClick</c>, <c>OpenShop</c>): the open shop's items in five columns, double-click to buy, and the exit
/// button (16). Opened by the core's <c>ShopOpened</c>. Selling starts in the inventory (VB6 <c>Inventory_MouseDown</c>
/// while <c>InShop</c>); an inventory item dropped on the shop is sold too (<see cref="SellItem"/>).
/// </summary>
public sealed class ShopWindow : HudWindow
{
    /// <summary>VB6 <c>ShopTop</c>, <c>ShopLeft</c>, <c>ShopOffsetY</c>, <c>ShopOffsetX</c>, <c>ShopColumns</c>.</summary>
    public const int ShopTop = 24, ShopLeft = 38, ShopOffsetY = 3, ShopOffsetX = 3, ShopColumns = 5;

    /// <summary>VB6 button 16: the shop's exit button.</summary>
    public const int ExitButton = 16;

    /// <summary>VB6 <c>DrawItemCost</c> window types.</summary>
    public const int CostInventory = 1, CostShop = 2, CostAuction = 3;

    public ShopWindow(Hud hud)
        : base(hud, GuiWindowId.Shop)
    {
        Client.ShopBank.ShopOpened += _ =>
        {
            // VB6 OpenShop: show the shop and the inventory.
            Hud.SetVisible(GuiWindowId.Shop, true);
            Hud.SetVisible(GuiWindowId.Inventory, true);
        };
    }

    private ShopDefinition? Shop => State.Economy.InShop is >= 1 and <= MaxShops ? State.Items.Shops[State.Economy.InShop] : null;

    /// <summary>VB6 <c>IsShopItem</c>: the shop slot (1-based) whose icon is under the point, or 0. Only slots holding an item count.</summary>
    public static int SlotAt(GuiWindow area, ShopDefinition? shop, int x, int y)
    {
        if (shop is null)
        {
            return 0;
        }

        for (var i = 1; i <= MaxTrades; i++)
        {
            if (shop.Trades[i].Item is >= 1 and <= MaxItems && ItemGrid.IconContains(SlotPosition(area, i), x, y))
            {
                return i;
            }
        }

        return 0;
    }

    /// <summary>The screen position of shop slot <paramref name="slot"/>.</summary>
    public static Microsoft.Xna.Framework.Point SlotPosition(GuiWindow area, int slot) =>
        ItemGrid.SlotPosition(area.X + ShopLeft, area.Y + ShopTop, ShopOffsetX, ShopOffsetY, ShopColumns, slot);

    /// <summary>VB6 <c>DrawShop</c>.</summary>
    public override void Draw()
    {
        var a = Area;
        WindowArt.Background(R, 20, a);
        if (Shop is { } shop)
        {
            for (var i = 1; i <= MaxTrades; i++)
            {
                var trade = shop.Trades[i];
                if (State.Items.Item(trade.Item) is { } item)
                {
                    var at = SlotPosition(a, i);
                    ItemGrid.DrawItem(R, item, trade.ItemValue, at.X, at.Y);
                }
            }
        }

        var exit = Layout.Buttons[ExitButton];
        Hud.DrawButton(ExitButton, a.X + exit.X, a.Y + exit.Y);
    }

    /// <summary>VB6 <c>DrawShopItemDesc</c>: the hovered item's description and its price, right of the shop.</summary>
    public override void DrawOverlay()
    {
        var slot = SlotAt(Area, Shop, Mouse.X, Mouse.Y);
        if (slot == 0 || Shop is not { } shop || State.Items.Item(shop.Trades[slot].Item) is not { } item)
        {
            return;
        }

        var x = Area.X + Area.Width + 10;
        Tooltips.DrawItemDesc(Hud, shop.Trades[slot].Item, x, Area.Y);
        var description = Layout[GuiWindowId.Description];
        var below = VbString.TrimToNull(item.Description).Length > 0 ? 94 : 10;
        DrawItemCost(Hud, CostShop, slot, x, Area.Y + description.Height + below);
    }

    /// <summary>
    /// VB6 <c>DrawItemCost</c>: GUI 24 with what the shop pays (<see cref="CostInventory"/>, inventory slot), asks
    /// (<see cref="CostShop"/>, shop slot) or the market asks (<see cref="CostAuction"/>, auction slot). Like VB6, the
    /// inventory and auction prices show gold's (item 1) icon and name; for a shop item the noted-icon look follows the
    /// item sold but the picture is the cost item's.
    /// </summary>
    public static void DrawItemCost(Hud hud, int windowType, int slotNum, int x, int y)
    {
        var state = hud.Context.State;
        var r = hud.Context.Renderer;
        if (slotNum == 0 || windowType <= 0)
        {
            return;
        }

        WindowArt.Background(r, 24, x, y, 190, 36);
        var shop = state.Economy.InShop is >= 1 and <= MaxShops ? state.Items.Shops[state.Economy.InShop] : null;
        int itemNum;
        int iconItem;
        string label;
        string price;
        switch (windowType)
        {
            case CostInventory:
                itemNum = slotNum is >= 1 and <= MaxPlayerInventory ? state.Items.Inventory[slotNum].ItemNum : 0;
                if (state.Items.Item(itemNum) is not { } sold)
                {
                    return;
                }

                iconItem = 1;
                label = "The shop will buy for";
                price = Vb.Str(sold.Price / 100.0 * (shop?.BuyRate ?? 0));
                break;
            case CostShop:
                if (shop is null || slotNum > MaxTrades)
                {
                    return;
                }

                itemNum = shop.Trades[slotNum].Item;
                iconItem = shop.Trades[slotNum].CostItem;
                label = "The shop will sell for";
                price = shop.Trades[slotNum].CostValue.ToString(System.Globalization.CultureInfo.InvariantCulture);
                break;
            case CostAuction:
                if (slotNum > MaxAuctions)
                {
                    return;
                }

                itemNum = state.Economy.Auctions[slotNum].Item;
                iconItem = 1;
                label = "The market will sell for";
                price = state.Economy.Auctions[slotNum].Price.ToString(System.Globalization.CultureInfo.InvariantCulture);
                break;
            default:
                return;
        }

        if (state.Items.Item(itemNum) is not { } item)
        {
            return;
        }

        if (state.Items.Item(iconItem) is { } icon && icon.Pic > 0)
        {
            if (item.Noted != 0 && item.Stackable != 0)
            {
                r.RenderTexture(MiscTexture.Note, x + 155, y + 2, 0, 0, 32, 32, 32, 32);
                r.RenderTexture(TextureSet.Item, icon.Pic, x + 155 + 4, y + 2 + 4, 0, 0, 24, 24, 32, 32, Tooltips.ItemTint(icon, Tooltips.NotedTransparency));
            }
            else
            {
                r.RenderTexture(TextureSet.Item, icon.Pic, x + 155, y + 2, 0, 0, 32, 32, 32, 32, Tooltips.ItemTint(icon));
            }
        }

        var iconName = state.Items.Item(iconItem) is { } named ? VbString.TrimToNull(named.Name) : string.Empty;
        r.RenderText(label, x + 4, y + 3, VbColors.DarkGrey);
        r.RenderText(price + " " + iconName, x + 4, y + 18, VbColors.White);
    }

    /// <summary>VB6 <c>Shop_MouseDown</c>: presses the exit button; Shift+Alt (the wiki keys) on an item opens its wiki page.</summary>
    public override void MouseDown(MouseButton button)
    {
        var a = Area;
        var exit = Layout.Buttons[ExitButton];
        if (exit.Contains(a.X + exit.X, a.Y + exit.Y, Mouse.X, Mouse.Y))
        {
            exit.State = GuiButton.Clicked;
        }

        var slot = SlotAt(a, Shop, Mouse.X, Mouse.Y);
        if (slot > 0 && WikiKeysDown(Hud) && State.Items.Item(Shop!.Trades[slot].Item) is { } item)
        {
            OpenItemWiki(Hud, item);
        }
    }

    /// <summary>
    /// VB6 <c>Shop_MouseUp</c>: the exit button closes the shop (and the amount box). An inventory item dragged here is
    /// offered for sale (an addition: VB6 sold from the inventory window only).
    /// </summary>
    public override void MouseUp(MouseButton button)
    {
        if (Hud.DragInvSlot > 0)
        {
            SellItem(Hud, Hud.DragInvSlot);
            Hud.DragInvSlot = 0;
        }

        var a = Area;
        var exit = Layout.Buttons[ExitButton];
        if (exit.Contains(a.X + exit.X, a.Y + exit.Y, Mouse.X, Mouse.Y) && exit.State == GuiButton.Clicked)
        {
            Client.ShopBank.SendCloseShop();
            Hud.SetVisible(GuiWindowId.Shop, false);
            Hud.SetVisible(GuiWindowId.Currency, false);
            Hud.InChat = false;
            Hud.PlaySound(Hud.SoundButtonClick);
        }

        Layout.ResetClickedButtons();
    }

    /// <summary>VB6 <c>Shop_DoubleClick</c>: buys the item.</summary>
    public override void DoubleClick()
    {
        var slot = SlotAt(Area, Shop, Mouse.X, Mouse.Y);
        if (slot > 0)
        {
            Client.ShopBank.SendBuyItem(slot);
        }
    }

    /// <summary>The shop was closed some other way (e.g. the server); VB6 kept <c>InShop</c> in step with the window.</summary>
    public override void Closed()
    {
        if (State.Economy.InShop > 0)
        {
            Client.ShopBank.SendCloseShop();
        }
    }

    /// <summary>
    /// VB6 <c>Inventory_MouseDown</c>/<c>Inventory_DoubleClick</c> while in a shop: asks how many of an inventory item to
    /// sell (when we have any).
    /// </summary>
    public static void SellItem(Hud hud, int inventorySlot)
    {
        var state = hud.Context.State;
        if (state.Economy.InShop > 0 && inventorySlot is >= 1 and <= MaxPlayerInventory && state.Items.Inventory[inventorySlot].Value > 0)
        {
            hud.AskCurrency(CurrencyMenu.Sell, "How many do you want to sell?", inventorySlot);
        }
    }

    /// <summary>VB6 <c>GetAsyncKeyState(Controls.WikiKey(1)) And GetAsyncKeyState(Controls.WikiKey(2))</c>.</summary>
    internal static bool WikiKeysDown(Hud hud) =>
        KeyBindings.IsDown(hud.Context.Input, hud.Keys.WikiKey[1]) && KeyBindings.IsDown(hud.Context.Input, hud.Keys.WikiKey[2]);

    /// <summary>VB6 <c>ItemGoToWiki</c>/<c>ShopGoToWiki</c> (spaces become underscores, as the world input does for resources).</summary>
    internal static void OpenItemWiki(Hud hud, ItemDefinition item) =>
        hud.OpenUrl("https://orake.fandom.com/wiki/" + VbString.TrimToNull(item.Name).Replace(' ', '_'));
}

/// <summary>VB6 number-to-string conversions.</summary>
internal static class Vb
{
    /// <summary>VB6's implicit Double-to-String (<c>CStr</c>): up to 15 significant digits, no trailing zeros.</summary>
    public static string Str(double value) => value.ToString("G15", System.Globalization.CultureInfo.InvariantCulture);
}
