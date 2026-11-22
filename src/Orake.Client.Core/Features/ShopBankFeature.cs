using Orake.Client.Core.State;
using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Protocol;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.Core.Features;

/// <summary>Shop definitions, buying and selling at shops, and the bank.</summary>
public sealed class ShopBankFeature(GameClient client) : ClientFeature(client)
{
    /// <summary>A shop opened (VB6 <c>OpenShop</c>: shows the shop and the inventory window).</summary>
    public event Action<int>? ShopOpened;

    /// <summary>The server finished a purchase or sale and cleared the shop's buy/sell mode (VB6 <c>ShopAction = 0</c>).</summary>
    public event Action? ShopActionReset;

    /// <summary>A shop definition arrived (UpdateShop); VB6 saved it to <c>data files\shops</c> here.</summary>
    public event Action<int>? ShopUpdated;

    /// <summary>
    /// The bank contents arrived (VB6 <c>HandleBank</c>): show the bank and the inventory window, unless the market
    /// window is open (VB6 kept the market in front).
    /// </summary>
    public event Action? BankOpened;

    private EconomyState Economy => State.Economy;

    public override void Register()
    {
        ContentRecords.LoadCached(Client, DataRevision.Shop, State.Items.Shops);
        Handle(ServerPacket.UpdateShop, HandleUpdateShop);
        Handle(ServerPacket.OpenShop, HandleOpenShop);
        Handle(ServerPacket.ResetShopAction, _ =>
        {
            Economy.ShopAction = 0;
            ShopActionReset?.Invoke();
        });
        Handle(ServerPacket.Bank, HandleBank);
    }

    // ---- Shop senders ----

    /// <summary>Buys the item in a slot of the open shop (VB6 <c>BuyItem</c>).</summary>
    public void SendBuyItem(int shopSlot)
    {
        var p = Packet(ClientPacket.BuyItem, 8);
        p.WriteInt32(shopSlot);
        Send(p);
    }

    /// <summary>Sells an inventory item to the open shop (VB6 <c>SellItem</c>).</summary>
    public void SendSellItem(int inventorySlot, int amount = 0)
    {
        var p = Packet(ClientPacket.SellItem, 12);
        p.WriteInt32(inventorySlot);
        p.WriteInt32(amount);
        Send(p);
    }

    /// <summary>Closes the shop window (VB6 shop exit button in <c>modInput</c>, packet CCloseShop).</summary>
    public void SendCloseShop()
    {
        var p = Packet(ClientPacket.CloseShop, 8);
        p.WriteByte(1);
        Send(p);
        Economy.InShop = 0;
    }

    // ---- Bank senders ----

    /// <summary>Puts an inventory item in the open bank tab (VB6 <c>DepositItem</c>); <paramref name="noted"/> deposits as notes.</summary>
    public void SendDepositItem(int inventorySlot, int amount, bool noted = false)
    {
        var p = Packet(ClientPacket.DepositItem, 16);
        p.WriteInt32(inventorySlot);
        p.WriteInt32(amount);
        p.WriteInt32(noted ? 1 : 0);
        Send(p);
    }

    /// <summary>Takes an item out of the open bank tab (VB6 <c>WithdrawItem</c>); <paramref name="noted"/> withdraws as notes.</summary>
    public void SendWithdrawItem(int bankSlot, int amount, bool noted = false)
    {
        var p = Packet(ClientPacket.WithdrawItem, 16);
        p.WriteInt32(bankSlot);
        p.WriteInt32(amount);
        p.WriteInt32(noted ? 1 : 0);
        Send(p);
    }

    /// <summary>Closes the bank (VB6 <c>CloseBank</c>).</summary>
    public void SendCloseBank()
    {
        var p = Packet(ClientPacket.CloseBank, 8);
        p.WriteByte(1);
        Send(p);
        Economy.InBank = false;
    }

    /// <summary>Moves a bank item to another slot (VB6 <c>ChangeBankSlots</c>, packet CChangeBankSlots).</summary>
    public void SendChangeBankSlots(int oldSlot, int newSlot) => SendBankSlots(ClientPacket.ChangeBankSlots, oldSlot, newSlot);

    /// <summary>
    /// Moves a bank item to another slot (VB6 <c>SendChangeBankSlots</c>, packet CSwapBankSlots; the server refuses it
    /// while dead, unlike <see cref="SendChangeBankSlots"/>).
    /// </summary>
    public void SendSwapBankSlots(int oldSlot, int newSlot) => SendBankSlots(ClientPacket.SwapBankSlots, oldSlot, newSlot);

    /// <summary>
    /// Asks for the other tab of the open bank (VB6 <c>SendSwitchBankTab</c>, which sent <c>CurBankTab</c>): the
    /// server answers with tab 1 or 3 (2 or 4 at the member bank).
    /// </summary>
    public void SendSwitchBankTab(int? tab = null)
    {
        var p = Packet(ClientPacket.SwitchBankTab, 8);
        p.WriteByte((byte)(tab ?? Economy.BankTab));
        Send(p);
    }

    private void SendBankSlots(ClientPacket id, int oldSlot, int newSlot)
    {
        var p = Packet(id, 12);
        p.WriteInt32(oldSlot);
        p.WriteInt32(newSlot);
        Send(p);
    }

    // ---- Handlers ----

    private void HandleUpdateShop(PacketReader r)
    {
        var index = ContentRecords.Read(Client, r, DataRevision.Shop, State.Items.Shops);
        if (index == 0)
        {
            return;
        }

        ShopUpdated?.Invoke(index);
    }

    private void HandleOpenShop(PacketReader r)
    {
        var shop = r.ReadInt32();
        if (shop is < 1 or > MaxShops)
        {
            return;
        }

        Economy.InShop = shop;
        Economy.ShopAction = 0;
        ShopOpened?.Invoke(shop);
    }

    private void HandleBank(PacketReader r)
    {
        Economy.BankTab = r.ReadByte();
        var bank = new Bank();
        for (var i = 1; i <= MaxBank; i++)
        {
            bank.Items[i].ItemNum = r.ReadInt32();
            bank.Items[i].Value = r.ReadInt32();
            bank.RandomItems[i] = ItemPackets.ReadRandom(r);
        }

        Economy.Bank = bank;
        Economy.InBank = true;
        BankOpened?.Invoke();
    }
}
