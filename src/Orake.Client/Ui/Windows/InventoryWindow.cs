using System.Globalization;
using Orake.Client.Graphics;
using Orake.Client.Input;
using Orake.Common.Game;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.Ui.Windows;

/// <summary>
/// The inventory panel (VB6 <c>DrawInventory</c>, <c>Inventory_MouseDown</c>/<c>MouseUp</c>/<c>DoubleClick</c>,
/// <c>DrawDragItem</c>, <c>DrawInventoryItemDesc</c> with <c>DrawItemCost</c>): 35 slots in seven columns. Items are
/// dragged to other slots, the hotbar, the map, the bank or a trade (those windows read <see cref="Hud.DragInvSlot"/>);
/// a click in a shop or bank asks how many to sell or deposit (<see cref="CurrencyWindow"/>); a double click uses,
/// sells, deposits, offers or alchemizes the item.
/// </summary>
public sealed class InventoryWindow : HudWindow
{
    /// <summary>VB6 <c>InvTop</c>, <c>InvLeft</c>, <c>InvOffsetY</c>, <c>InvOffsetX</c>, <c>InvColumns</c>.</summary>
    public const int InvTop = 26, InvLeft = 5, InvOffsetY = 3, InvOffsetX = 3, InvColumns = 7;

    /// <summary>VB6 <c>PIC_X</c>/<c>PIC_Y</c>: the slot picture size used by the hit tests.</summary>
    public const int PicSize = 32;

    public InventoryWindow(Hud hud)
        : base(hud, GuiWindowId.Inventory)
    {
        // VB6 CastSpell opened the inventory for an alchemy spell (IsPickingAlch).
        hud.Context.Client.Spells.PickAlchemyItem += () => hud.SetVisible(GuiWindowId.Inventory, true);
    }

    /// <summary>
    /// Raised by a double click while the market trade window is open (VB6 set <c>Market1ItemNum</c>, or
    /// <c>Market2ItemNum</c> for members): the inventory slot and its item number.
    /// </summary>
    public event Action<int, int>? MarketItemPicked;

    /// <summary>The top-left corner of slot <paramref name="slot"/> in a window at (<paramref name="left"/>, <paramref name="top"/>).</summary>
    public static (int X, int Y) SlotPosition(int left, int top, int slot) =>
        (left + InvLeft + ((InvOffsetX + 32) * ((slot - 1) % InvColumns)), top + InvTop + ((InvOffsetY + 32) * ((slot - 1) / InvColumns)));

    /// <summary>
    /// VB6 <c>IsInvItem</c>: the slot whose 32x32 picture (both edges inclusive) is under the point, or 0. Unless
    /// <paramref name="emptySlot"/>, only slots holding an item (<paramref name="hasItem"/>) count.
    /// </summary>
    public static int SlotAt(GuiWindow area, int x, int y, Func<int, bool> hasItem, bool emptySlot = false)
    {
        for (var i = 1; i <= MaxPlayerInventory; i++)
        {
            if (!emptySlot && !hasItem(i))
            {
                continue;
            }

            var (left, top) = SlotPosition(area.X, area.Y, i);
            if (x >= left && x <= left + PicSize && y >= top && y <= top + PicSize)
            {
                return i;
            }
        }

        return 0;
    }

    /// <summary>
    /// VB6 <c>Inventory_MouseUp</c>'s rule: a dragged item is moved to the slot it is dropped on, unless a trade, the
    /// bank or a shop is open. Returns the target slot, or 0 for no move.
    /// </summary>
    public static int DropTarget(int dragSlot, int targetSlot, bool inTrade, bool inBank, bool inShop) =>
        dragSlot > 0 && targetSlot > 0 && !inTrade && !inBank && !inShop ? targetSlot : 0;

    /// <summary>VB6 <c>DrawInventory</c>'s stack colour: white below a million, yellow below ten million, then bright green.</summary>
    public static int StackColour(int amount) => amount switch
    {
        < 1_000_000 => VbColors.White,
        < 10_000_000 => VbColors.Yellow,
        _ => VbColors.BrightGreen,
    };

    /// <summary>VB6 <c>IsInvItem(GlobalX, GlobalY, emptySlot)</c>.</summary>
    public int SlotUnderMouse(bool emptySlot = false) => SlotAt(Area, Mouse.X, Mouse.Y, HasItem, emptySlot);

    /// <summary>VB6 <c>DrawInventory</c>.</summary>
    public override void Draw()
    {
        var (x, y, width, height) = (Area.X, Area.Y, Area.Width, Area.Height);
        R.RenderTexture(TextureSet.Gui, 5, x, y, 0, 0, width, height, width, height);
        R.RenderText("Inventory", x + (width / 2f) - (R.TextWidth("Inventory") / 2f), y + 5, VbColors.White);

        var items = State.Items;
        for (var i = 1; i <= MaxPlayerInventory; i++)
        {
            var slot = items.Inventory[i];
            if (items.Item(slot.ItemNum) is not { } item || item.Pic <= 0 || IsOffered(i) || Hud.DragInvSlot == i)
            {
                continue;
            }

            var (left, top) = SlotPosition(x, y, i);
            Tooltips.DrawItemIcon(R, item, left, top);
            if (slot.Value > 1)
            {
                R.RenderText(Tooltips.ConvertCurrency(slot.Value), left - 4, top + 21, StackColour(slot.Value));
            }
        }
    }

    /// <summary>VB6 <c>DrawDragItem</c> and <c>DrawInventoryItemDesc</c> (with <c>DrawItemCost</c> while in a shop).</summary>
    public override void DrawOverlay()
    {
        var items = State.Items;
        if (Hud.DragInvSlot > 0)
        {
            if (items.Item(items.Inventory[Hud.DragInvSlot].ItemNum) is { } dragged)
            {
                Tooltips.DrawItemIcon(R, dragged, Mouse.X - 16, Mouse.Y - 16);
            }

            return;
        }

        var invSlot = SlotUnderMouse();
        if (invSlot == 0 || items.Item(items.Inventory[invSlot].ItemNum) is not { } item)
        {
            return;
        }

        var description = Layout[GuiWindowId.Description];
        var x = Area.X - description.Width - 10;
        Tooltips.DrawItemDesc(Hud, items.Inventory[invSlot].ItemNum, x, Area.Y - Layout[GuiWindowId.Menu].Height, random: items.RandomInventory[invSlot]);
        if (State.Economy.InShop > 0)
        {
            var hasDescription = item.Description.Trim().TrimEnd('\0').Length > 0;
            DrawItemCost(invSlot, x, Area.Y + description.Height + (hasDescription ? 94 : 10));
        }
    }

    /// <summary>VB6 <c>Inventory_MouseDown</c>.</summary>
    public override void MouseDown(MouseButton button)
    {
        var invNum = SlotUnderMouse();
        if (invNum == 0)
        {
            return;
        }

        var economy = State.Economy;
        var slot = State.Items.Inventory[invNum];
        if (button == MouseButton.Left)
        {
            var keys = Hud.Keys;
            if (KeyBindings.IsDown(Input, keys.WikiKey[1]) && KeyBindings.IsDown(Input, keys.WikiKey[2]))
            {
                // VB6 looked the item up for player "Index" (never set, so 0); our own slot is meant.
                if (State.Items.Item(slot.ItemNum) is { } wikiItem)
                {
                    Hud.OpenUrl("https://orake.fandom.com/wiki/" + wikiItem.Name.Trim());
                }

                return;
            }

            if (economy.InTrade > 0)
            {
                return;
            }

            if (economy.InShop > 0 && slot.Value > 0)
            {
                OpenCurrency(CurrencyMenu.Sell, invNum);
                return;
            }

            if (economy.InBank)
            {
                OpenCurrency(CurrencyMenu.Deposit, invNum);
                return;
            }

            Hud.DragInvSlot = invNum;
        }
        else if (button == MouseButton.Right && !economy.InBank && economy.InShop == 0 && economy.InTrade == 0)
        {
            if (IsStackable(slot.ItemNum))
            {
                if (slot.Value > 0)
                {
                    OpenCurrency(CurrencyMenu.Drop, invNum);
                }
            }
            else
            {
                Client.Items.SendDropItem(invNum, 0);
            }
        }
    }

    /// <summary>
    /// VB6 <c>Inventory_MouseUp</c>: a dragged item dropped on a slot moves there. (VB6 kept the drag when it was
    /// dropped between two slots, so the HUD then dropped the item on the map tile under the window; the drag ends
    /// here instead.)
    /// </summary>
    public override void MouseUp(MouseButton button)
    {
        var economy = State.Economy;
        if (economy.InTrade > 0 || economy.InBank || economy.InShop > 0)
        {
            return;
        }

        var target = DropTarget(Hud.DragInvSlot, SlotUnderMouse(emptySlot: true), false, false, false);
        if (target > 0)
        {
            Client.Items.SendChangeInvSlots(Hud.DragInvSlot, target);
        }

        Hud.DragInvSlot = 0;
    }

    /// <summary>
    /// VB6 <c>Inventory_DoubleClick</c>: picks the item for the market trade window, sells it in a shop, alchemizes it
    /// for a pending alchemy spell, deposits it in the bank, offers it in a trade, or uses it.
    /// </summary>
    public override void DoubleClick()
    {
        Hud.DragInvSlot = 0;
        var invNum = SlotUnderMouse();
        if (invNum == 0)
        {
            return;
        }

        var items = State.Items;
        var economy = State.Economy;
        var itemNum = items.Inventory[invNum].ItemNum;
        if (Hud.IsVisible(GuiWindowId.MarketTrade))
        {
            MarketItemPicked?.Invoke(invNum, itemNum);
            return;
        }

        if (economy.InShop > 0)
        {
            OpenCurrency(CurrencyMenu.Sell, invNum);
            return;
        }

        if (State.Combat.PickingAlchemySpellSlot > 0)
        {
            if (items.Item(itemNum) is { } alchemyItem)
            {
                // VB6 asked with a MsgBox; the dialogue box asks here (yes casts, no stops picking).
                Hud.Window<DialogueWindow>()?.Show("NOTICE", $"Are you sure you want to alchemize {alchemyItem.Name.Trim()}?", DialogueType.Alchemize, true, invNum);
            }

            return;
        }

        if (economy.InBank)
        {
            Client.ShopBank.SendDepositItem(invNum, 1);
            return;
        }

        if (economy.InTrade > 0)
        {
            OfferInTrade(invNum);
            return;
        }

        if (items.Item(itemNum) is not { } item || item.Type == (byte)ItemType.None)
        {
            return;
        }

        if (item.Type == (byte)ItemType.Pet && !Hud.World.TryStartPetSpawn())
        {
            return;
        }

        if (State.Me is { IsFrozen: true })
        {
            return;
        }

        Client.Items.SendUseItem(invNum);
    }

    /// <summary>VB6 <c>DrawItemCost</c> case 1: what the shop pays for the hovered item.</summary>
    private void DrawItemCost(int invSlot, int x, int y)
    {
        var items = State.Items;
        if (items.Item(items.Inventory[invSlot].ItemNum) is not { } item || items.Item(1) is not { } gold)
        {
            return;
        }

        R.RenderTexture(TextureSet.Gui, 24, x, y, 0, 0, 190, 36, 190, 36);

        // VB6 drew the gold icon on a note when the hovered item was noted; kept.
        if (gold.Pic > 0)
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

        var shop = State.Economy.InShop is >= 1 and <= MaxShops ? items.Shops[State.Economy.InShop] : null;
        var price = item.Price / 100.0 * (shop?.BuyRate ?? 0);
        R.RenderText("The shop will buy for", x + 4, y + 3, VbColors.DarkGrey);
        R.RenderText(price.ToString(CultureInfo.InvariantCulture) + " " + gold.Name.Trim(), x + 4, y + 18, VbColors.White);
    }

    /// <summary>VB6 <c>Inventory_DoubleClick</c>'s trade branch.</summary>
    private void OfferInTrade(int invNum)
    {
        var items = State.Items;
        var economy = State.Economy;
        for (var i = 1; i <= MaxPlayerInventory; i++)
        {
            var offer = economy.YourOffer[i];
            if (offer.InventorySlot != invNum)
            {
                continue;
            }

            // Already offered: only a stack that isn't offered in full can be offered again.
            if (!IsStackable(items.Inventory[invNum].ItemNum) || offer.Value == items.Inventory[invNum].Value)
            {
                return;
            }
        }

        if (IsStackable(items.Inventory[invNum].ItemNum))
        {
            OpenCurrency(CurrencyMenu.Trade, invNum);
            return;
        }

        Client.Trade.SendTradeItem(invNum, 0);
    }

    private void OpenCurrency(CurrencyMenu menu, int invNum) => Hud.Window<CurrencyWindow>()?.Open(menu, invNum);

    /// <summary>VB6 <c>Item().Type = ITEM_TYPE_CURRENCY Or Item().Stackable</c>.</summary>
    private bool IsStackable(int itemNum) =>
        State.Items.Item(itemNum) is { } item && (item.Type == (byte)ItemType.Currency || item.Stackable != 0);

    private bool HasItem(int slot) => State.Items.Inventory[slot].ItemNum is >= 1 and <= MaxItems;

    /// <summary>VB6 <c>DrawInventory</c> skipped the slots offered in a trade.</summary>
    private bool IsOffered(int slot)
    {
        var economy = State.Economy;
        if (economy.InTrade <= 0)
        {
            return false;
        }

        for (var x = 1; x <= MaxPlayerInventory; x++)
        {
            if (economy.YourOffer[x].InventorySlot == slot)
            {
                return true;
            }
        }

        return false;
    }
}
