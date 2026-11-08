using Orake.Client.Core.State;
using Orake.Common.Networking;
using Orake.Common.Protocol;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.Core.Features;

/// <summary>Trading items between two players.</summary>
public sealed class TradeFeature(GameClient client) : ClientFeature(client)
{
    /// <summary>
    /// A player asks to trade (VB6 <c>HandleTradeRequest</c>: a "Trade Request" dialogue whose buttons send
    /// <see cref="SendAcceptTradeRequest"/> or <see cref="SendDeclineTradeRequest"/>).
    /// </summary>
    public event Action<string>? TradeRequested;

    /// <summary>A trade started with the player in <see cref="EconomyState.InTrade"/> (VB6 shows the trade and inventory windows).</summary>
    public event Action? TradeOpened;

    /// <summary>The trade ended, completed or cancelled (VB6 hides the trade window).</summary>
    public event Action? TradeClosed;

    /// <summary>One side's offer changed (TradeUpdate).</summary>
    public event Action? TradeUpdated;

    /// <summary>The accept status changed (<see cref="EconomyState.TradeStatus"/>).</summary>
    public event Action<TradeStatus>? TradeStatusChanged;

    private EconomyState Economy => State.Economy;

    public override void Register()
    {
        Handle(ServerPacket.TradeRequest, r => TradeRequested?.Invoke(r.ReadString()));
        Handle(ServerPacket.Trade, HandleTrade);
        Handle(ServerPacket.CloseTrade, _ =>
        {
            Economy.ClearTrade();
            TradeClosed?.Invoke();
        });
        Handle(ServerPacket.TradeUpdate, HandleTradeUpdate);
        Handle(ServerPacket.TradeStatus, HandleTradeStatus);
    }

    // ---- Senders ----

    /// <summary>Asks our current player target to trade (VB6 <c>SendTradeRequest</c>; the target is set with CTarget).</summary>
    public void SendTradeRequest() => SendFlag(ClientPacket.TradeRequest);

    public void SendAcceptTradeRequest() => SendFlag(ClientPacket.AcceptTradeRequest);

    public void SendDeclineTradeRequest() => SendFlag(ClientPacket.DeclineTradeRequest);

    /// <summary>Accepts the current offers (VB6 <c>AcceptTrade</c>, an empty packet).</summary>
    public void SendAcceptTrade() => Send(Packet(ClientPacket.AcceptTrade, 4));

    /// <summary>Cancels the trade (VB6 <c>DeclineTrade</c>).</summary>
    public void SendDeclineTrade() => SendFlag(ClientPacket.DeclineTrade);

    /// <summary>Offers an inventory item (VB6 <c>TradeItem</c>).</summary>
    public void SendTradeItem(int inventorySlot, int amount)
    {
        var p = Packet(ClientPacket.TradeItem, 12);
        p.WriteInt32(inventorySlot);
        p.WriteInt32(amount);
        Send(p);
    }

    /// <summary>Takes an item back out of our offer, by offer slot (VB6 <c>UntradeItem</c>).</summary>
    public void SendUntradeItem(int tradeSlot)
    {
        var p = Packet(ClientPacket.UntradeItem, 8);
        p.WriteInt32(tradeSlot);
        Send(p);
    }

    private void SendFlag(ClientPacket id)
    {
        var p = Packet(id, 8);
        p.WriteByte(1);
        Send(p);
    }

    // ---- Handlers ----

    /// <summary>VB6 read only the partner's slot; the server also sends their name after it, which is ignored here too.</summary>
    private void HandleTrade(PacketReader r)
    {
        Economy.InTrade = r.ReadInt32();
        TradeOpened?.Invoke();
    }

    private void HandleTradeUpdate(PacketReader r)
    {
        var type = r.ReadByte();
        if (type == 0)
        {
            for (var i = 1; i <= MaxPlayerInventory; i++)
            {
                Economy.YourOffer[i] = new TradeOffer { InventorySlot = r.ReadInt32(), Value = r.ReadInt32() };
            }

            Economy.YourWorth = r.ReadInt32();
        }
        else if (type == 1)
        {
            for (var i = 1; i <= MaxPlayerInventory; i++)
            {
                Economy.TheirOffer[i] = new TheirTradeOffer
                {
                    ItemNum = r.ReadInt32(),
                    Value = r.ReadInt32(),
                    Random = ItemPackets.ReadRandomEquipmentOrder(r),
                };
            }

            Economy.TheirWorth = r.ReadInt32();
        }
        else
        {
            return;
        }

        TradeUpdated?.Invoke();
    }

    private void HandleTradeStatus(PacketReader r)
    {
        var status = r.ReadByte();
        if (status > (byte)TradeStatus.WaitingForPartner)
        {
            return; // VB6 ignored other values
        }

        Economy.TradeStatus = (TradeStatus)status;
        TradeStatusChanged?.Invoke(Economy.TradeStatus);
    }
}
