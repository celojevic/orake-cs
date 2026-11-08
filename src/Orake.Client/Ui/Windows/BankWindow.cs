using Microsoft.Xna.Framework;
using Orake.Client.Graphics;
using Orake.Common.Game;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.Ui.Windows;

/// <summary>
/// The bank (VB6 <c>DrawBank</c>, <c>DrawDragBankItem</c>, <c>DrawBankItemDesc</c>, <c>Bank_MouseDown</c>/<c>MouseUp</c>/
/// <c>DoubleClick</c>, its <c>HandleMouseScroll</c> case and <c>HandleBank</c>'s window part): eleven columns of the open
/// tab, drag to rearrange, double-click to take one out, right-click to take some out, "Deposit All", and the tab
/// strip on the right (also the mouse wheel) to switch tabs. Opened by the core's <c>BankOpened</c>.
/// <para>
/// Depositing starts in the inventory (VB6 <c>Inventory_MouseDown</c> while <c>InBank</c>); an inventory item dropped
/// on the bank is deposited too, and a bank item dropped on the inventory is withdrawn (additions: VB6 had neither drag).
/// </para>
/// </summary>
public sealed class BankWindow : HudWindow
{
    /// <summary>VB6 <c>BankTop</c>, <c>BankLeft</c>, <c>BankOffsetY</c>, <c>BankOffsetX</c>, <c>BankColumns</c>.</summary>
    public const int BankTop = 38, BankLeft = 42, BankOffsetY = 3, BankOffsetX = 4, BankColumns = 11;

    public BankWindow(Hud hud)
        : base(hud, GuiWindowId.Bank)
    {
        Client.ShopBank.BankOpened += () =>
        {
            // VB6 HandleBank: the market window stays in front; otherwise show the bank and the inventory, hide the pet.
            if (Hud.IsVisible(GuiWindowId.Market))
            {
                return;
            }

            Hud.SetVisible(GuiWindowId.Bank, true);
            Hud.SetVisible(GuiWindowId.Inventory, true);
            Hud.SetVisible(GuiWindowId.Pet, false);
        };
    }

    private Bank Bank => State.Economy.Bank;

    /// <summary>The screen position of bank slot <paramref name="slot"/>.</summary>
    public static Point SlotPosition(GuiWindow area, int slot) =>
        ItemGrid.SlotPosition(area.X + BankLeft, area.Y + BankTop, BankOffsetX, BankOffsetY, BankColumns, slot);

    /// <summary>
    /// VB6 <c>IsBankItem</c>: the bank slot (1-based) under the point, or 0. VB6's "skip empty slots" test could never
    /// be true, so empty slots are hit as well; kept (callers check the item).
    /// </summary>
    public static int SlotAt(GuiWindow area, int x, int y)
    {
        for (var i = 1; i <= MaxBank; i++)
        {
            if (ItemGrid.IconContains(SlotPosition(area, i), x, y))
            {
                return i;
            }
        }

        return 0;
    }

    /// <summary>The "Deposit All" text's click box (VB6 <c>Bank_MouseUp</c>): x 350 to 367 + its width, y 354 to 366.</summary>
    public static bool InDepositAll(GuiWindow area, int x, int y, int textWidth) =>
        x >= area.X + 350 && x <= area.X + 367 + textWidth && y >= area.Y + 354 && y <= area.Y + 366;

    /// <summary>The tab strip's click box (VB6 <c>Bank_MouseUp</c>): x 437 to 452, y 145 to 240.</summary>
    public static bool InTabSwitch(GuiWindow area, int x, int y) =>
        x >= area.X + 437 && x <= area.X + 452 && y >= area.Y + 145 && y <= area.Y + 240;

    /// <summary>VB6 <c>DrawBank</c>.</summary>
    public override void Draw()
    {
        var a = Area;
        WindowArt.Background(R, 26, a);
        R.RenderText("Deposit All", a.X + 367, a.Y + 354, VbColors.White);
        for (var i = 1; i <= MaxBank; i++)
        {
            if (Hud.DragBankSlot == i || State.Items.Item(Bank.Items[i].ItemNum) is not { } item)
            {
                continue;
            }

            var at = SlotPosition(a, i);
            ItemGrid.DrawItem(R, item, Bank.Items[i].Value, at.X, at.Y);
        }
    }

    /// <summary>VB6 <c>DrawDragBankItem</c> and <c>DrawBankItemDesc</c> (with the slot's random stats).</summary>
    public override void DrawOverlay()
    {
        if (Hud.DragBankSlot is >= 1 and <= MaxBank && State.Items.Item(Bank.Items[Hud.DragBankSlot].ItemNum) is { } dragged)
        {
            Tooltips.DrawItemIcon(R, dragged, Mouse.X - 16, Mouse.Y - 16);
        }

        var slot = SlotAt(Area, Mouse.X, Mouse.Y);
        if (slot > 0 && Bank.Items[slot].ItemNum > 0)
        {
            Tooltips.DrawItemDesc(Hud, Bank.Items[slot].ItemNum, Area.X + 480, Area.Y, random: Bank.RandomItems[slot]);
        }
    }

    /// <summary>VB6 <c>Bank_MouseDown</c>: left starts a drag (or opens the wiki with Shift+Alt), right asks how many to withdraw.</summary>
    public override void MouseDown(MouseButton button)
    {
        var slot = SlotAt(Area, Mouse.X, Mouse.Y);
        if (slot == 0)
        {
            return;
        }

        if (button == MouseButton.Left)
        {
            if (ShopWindow.WikiKeysDown(Hud))
            {
                if (State.Items.Item(Bank.Items[slot].ItemNum) is { } item)
                {
                    ShopWindow.OpenItemWiki(Hud, item);
                }

                return;
            }

            Hud.DragBankSlot = slot;
        }
        else if (Bank.Items[slot].ItemNum != 0)
        {
            Hud.AskCurrency(CurrencyMenu.Withdraw, "How many do you want to withdraw?", slot);
        }
    }

    /// <summary>
    /// VB6 <c>Bank_MouseUp</c>: drops a dragged bank item on another slot (and stops there when it isn't over one), then
    /// "Deposit All" and the tab strip. VB6's Deposit All sent every slot with player 0's amounts (nothing); here it
    /// deposits all of each item we carry.
    /// </summary>
    public override void MouseUp(MouseButton button)
    {
        if (Hud.DragInvSlot > 0)
        {
            DepositItem(Hud, Hud.DragInvSlot);
            Hud.DragInvSlot = 0;
        }

        if (Hud.DragBankSlot > 0)
        {
            var target = SlotAt(Area, Mouse.X, Mouse.Y);
            if (target == 0)
            {
                return;
            }

            Client.ShopBank.SendChangeBankSlots(Hud.DragBankSlot, target);
        }

        Hud.DragBankSlot = 0;
        var a = Area;
        if (InDepositAll(a, Mouse.X, Mouse.Y, R.TextWidth("Deposit All")))
        {
            for (var i = 1; i <= MaxPlayerInventory; i++)
            {
                var carried = State.Items.Inventory[i];
                if (carried.ItemNum > 0)
                {
                    Client.ShopBank.SendDepositItem(i, Math.Max(1, carried.Value));
                }
            }
        }

        if (InTabSwitch(a, Mouse.X, Mouse.Y))
        {
            Client.ShopBank.SendSwitchBankTab();
        }
    }

    /// <summary>VB6 <c>Bank_DoubleClick</c>: withdraws one, or asks how many to auction while the auction window is picking.</summary>
    public override void DoubleClick()
    {
        var slot = SlotAt(Area, Mouse.X, Mouse.Y);
        if (slot == 0 || Bank.Items[slot].ItemNum == 0)
        {
            return;
        }

        if (Hud.PickingAuction)
        {
            // VB6 also set CurrentAuctionValue = 1 and chatOn; the auction window owns those.
            Hud.AskCurrency(CurrencyMenu.AddAuction, "How many do you want to add to auction?", slot);
            return;
        }

        Client.ShopBank.SendWithdrawItem(slot, 1);
    }

    /// <summary>VB6 <c>HandleMouseScroll</c>, <c>GUI_BANK</c>: the wheel switches tabs, and goes on to the windows behind.</summary>
    public override bool MouseScroll(bool down)
    {
        Client.ShopBank.SendSwitchBankTab();
        return true;
    }

    /// <summary>
    /// A bank item released over the inventory window is withdrawn (an addition; the inventory's own mouse up ignores
    /// it). Runs before the HUD's mouse up, which clears the drag.
    /// </summary>
    public override void Update(double elapsedMs)
    {
        var slot = Hud.DragBankSlot;
        if (!Visible || slot == 0 || !Input.LeftReleased || Hud.HideGui || Area.Contains(Mouse.X, Mouse.Y))
        {
            return;
        }

        var inventory = Layout[GuiWindowId.Inventory];
        if (inventory.Visible && inventory.Contains(Mouse.X, Mouse.Y) && slot <= MaxBank
            && State.Items.Item(Bank.Items[slot].ItemNum) is { } item)
        {
            if ((item.Type == (byte)ItemType.Currency || item.Stackable != 0) && Bank.Items[slot].Value > 1)
            {
                Hud.AskCurrency(CurrencyMenu.Withdraw, "How many do you want to withdraw?", slot);
            }
            else
            {
                Client.ShopBank.SendWithdrawItem(slot, 1);
            }
        }
    }

    /// <summary>VB6 <c>CloseBank</c> when the window closes while the bank is open (walking away closes it in the core state).</summary>
    public override void Closed()
    {
        if (State.Economy.InBank)
        {
            Client.ShopBank.SendCloseBank();
        }
    }

    /// <summary>VB6 <c>Inventory_MouseDown</c> while <c>InBank</c>: asks how many of an inventory item to deposit.</summary>
    public static void DepositItem(Hud hud, int inventorySlot)
    {
        if (hud.Context.State.Economy.InBank && inventorySlot is >= 1 and <= MaxPlayerInventory)
        {
            hud.AskCurrency(CurrencyMenu.Deposit, "How many do you want to deposit?", inventorySlot);
        }
    }
}
