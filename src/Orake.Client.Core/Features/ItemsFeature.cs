using Orake.Client.Core.State;
using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Persistence;
using Orake.Common.Protocol;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.Core.Features;

/// <summary>Item definitions, our inventory and equipment, other players' worn items, and items on the map.</summary>
public sealed class ItemsFeature(GameClient client) : ClientFeature(client)
{
    /// <summary>
    /// The inventory, the equipment or an item definition changed. VB6 closed the currency (drop amount) dialog and
    /// any item dialog here (<c>sDialogue</c>, <c>GUI_CURRENCY</c>, <c>tmpCurrencyItem</c>).
    /// </summary>
    public event Action? InventoryChanged;

    /// <summary>An item definition arrived (UpdateItem); VB6 saved it to <c>data files\items</c> here.</summary>
    public event Action<int>? ItemUpdated;

    private ItemState Items => State.Items;

    public override void Register()
    {
        Handle(ServerPacket.UpdateItem, HandleUpdateItem);
        Handle(ServerPacket.PlayerInv, HandlePlayerInv);
        Handle(ServerPacket.PlayerInvUpdate, HandlePlayerInvUpdate);
        Handle(ServerPacket.PlayerWornEq, HandlePlayerWornEq);
        Handle(ServerPacket.MapWornEq, HandleMapWornEq);
        Handle(ServerPacket.MapItemData, HandleMapItemData);
        Handle(ServerPacket.SpawnItem, HandleSpawnItem);
        Handle(ServerPacket.MapKey, HandleMapKey);

        // VB6 HandleCheckForMap called ClearMapItems.
        Client.World.MapChanging += Items.ClearMapItems;
    }

    // ---- Senders (VB6 modClientTCP, modGameLogic) ----

    /// <summary>Uses, equips or consumes the item in an inventory slot (VB6 <c>SendUseItem</c>).</summary>
    public void SendUseItem(int inventorySlot)
    {
        var p = Packet(ClientPacket.UseItem, 8);
        p.WriteInt32(inventorySlot);
        Send(p);
    }

    /// <summary>
    /// Drops an inventory item on our tile (VB6 <c>SendDropItem</c>). Like VB6, nothing is sent while a bank or shop
    /// is open, for an empty slot, or for a stack amount outside 1..the stack size.
    /// </summary>
    public void SendDropItem(int inventorySlot, int amount)
    {
        if (State.Economy.InBank || State.Economy.InShop > 0 || inventorySlot is < 1 or > MaxPlayerInventory)
        {
            return;
        }

        var slot = Items.Inventory[inventorySlot];
        if (Items.Item(slot.ItemNum) is not { } item)
        {
            return;
        }

        if ((item.Type == (byte)ItemType.Currency || item.Stackable != 0) && (amount < 1 || amount > slot.Value))
        {
            return;
        }

        var p = Packet(ClientPacket.MapDropItem, 12);
        p.WriteInt32(amount);
        p.WriteInt32(inventorySlot);
        Send(p);
    }

    /// <summary>Picks up the item on our tile (VB6 <c>CheckMapGetItem</c>; its 250 ms repeat limit is the front end's job).</summary>
    public void SendMapGetItem()
    {
        if (State.Me is { IsFrozen: true })
        {
            return;
        }

        var p = Packet(ClientPacket.MapGetItem, 8);
        p.WriteByte(1);
        Send(p);
    }

    /// <summary>Moves an inventory item to another slot (VB6 <c>SendChangeInvSlots</c>, packet CSwapInvSlots).</summary>
    public void SendChangeInvSlots(int oldSlot, int newSlot)
    {
        var p = Packet(ClientPacket.SwapInvSlots, 12);
        p.WriteInt32(oldSlot);
        p.WriteInt32(newSlot);
        Send(p);
    }

    /// <summary>Takes off a worn item (VB6 <c>SendUnequip</c>).</summary>
    public void SendUnequip(EquipmentSlot slot)
    {
        var p = Packet(ClientPacket.Unequip, 8);
        p.WriteInt32((int)slot);
        Send(p);
    }

    // ---- Handlers (VB6 modHandleData) ----

    private void HandleUpdateItem(PacketReader r)
    {
        var index = r.ReadInt32();
        if (index is < 1 or > MaxItems || ItemPackets.ReadRecord<ItemDefinition>(r) is not { } item)
        {
            return;
        }

        Items.Definitions[index] = item;
        ItemUpdated?.Invoke(index);
        InventoryChanged?.Invoke();
    }

    private void HandlePlayerInv(PacketReader r)
    {
        for (var i = 1; i <= MaxPlayerInventory; i++)
        {
            ReadInventorySlot(r, i);
        }

        InventoryChanged?.Invoke();
    }

    private void HandlePlayerInvUpdate(PacketReader r)
    {
        var slot = r.ReadInt32();
        if (slot is < 1 or > MaxPlayerInventory)
        {
            return;
        }

        ReadInventorySlot(r, slot);
        InventoryChanged?.Invoke();
    }

    private void ReadInventorySlot(PacketReader r, int slot)
    {
        Items.Inventory[slot] = new InventorySlot { ItemNum = r.ReadInt32(), Value = r.ReadInt32() };
        Items.RandomInventory[slot] = ItemPackets.ReadRandom(r);
    }

    private void HandlePlayerWornEq(PacketReader r)
    {
        var me = State.MyIndex is >= 1 and <= MaxPlayers ? State.MyIndex : 0;
        for (var slot = 1; slot <= EquipmentCount; slot++)
        {
            var itemNum = r.ReadInt32();
            if (me > 0)
            {
                Items.Equipment[me, slot] = itemNum;
            }
        }

        // Note: a different field order from the inventory packets.
        for (var slot = 1; slot <= EquipmentCount; slot++)
        {
            Items.RandomEquipment[slot] = ItemPackets.ReadRandomEquipmentOrder(r);
        }

        InventoryChanged?.Invoke();
    }

    private void HandleMapWornEq(PacketReader r)
    {
        var player = r.ReadInt32();
        if (player is < 1 or > MaxPlayers)
        {
            return;
        }

        for (var slot = 1; slot <= EquipmentCount; slot++)
        {
            Items.Equipment[player, slot] = r.ReadInt32();
        }
    }

    private void HandleMapItemData(PacketReader r)
    {
        for (var i = 1; i <= MaxMapItems; i++)
        {
            Items.MapItems[i] = ReadMapItem(r);
        }
    }

    /// <summary>VB6 didn't range-check the slot.</summary>
    private void HandleSpawnItem(PacketReader r)
    {
        var slot = r.ReadInt32();
        if (slot is >= 1 and <= MaxMapItems)
        {
            Items.MapItems[slot] = ReadMapItem(r);
        }
    }

    private static ClientMapItem ReadMapItem(PacketReader r) => new()
    {
        PlayerName = r.ReadString(),
        Num = r.ReadInt32(),
        Value = r.ReadInt32(),
        X = (byte)r.ReadInt32(),
        Y = (byte)r.ReadInt32(),
    };

    /// <summary>VB6 didn't range-check the event number.</summary>
    private void HandleMapKey(PacketReader r)
    {
        var value = r.ReadByte();
        var eventNum = r.ReadInt32();
        if (eventNum is >= 1 and <= MaxEvents)
        {
            Items.EventOpen[eventNum] = value;
        }
    }
}

/// <summary>Pieces of packets shared by the item, bank, trade and auction handlers.</summary>
internal static class ItemPackets
{
    /// <summary>Random item stats in the inventory/bank/auction order: prefix, suffix, rarity, stats, damage, speed.</summary>
    public static RandomItemStats ReadRandom(PacketReader r)
    {
        var rand = new RandomItemStats
        {
            Prefix = r.ReadFixedString(NameLength),
            Suffix = r.ReadFixedString(NameLength),
            Rarity = r.ReadInt32(),
        };
        for (var s = 1; s <= StatCount; s++)
        {
            rand.Stats[s] = r.ReadInt32();
        }

        rand.Damage = r.ReadInt32();
        rand.Speed = r.ReadInt32();
        return rand;
    }

    /// <summary>Random item stats in the worn-equipment/trade order: prefix, suffix, damage, speed, rarity, stats.</summary>
    public static RandomItemStats ReadRandomEquipmentOrder(PacketReader r)
    {
        var rand = new RandomItemStats
        {
            Prefix = r.ReadFixedString(NameLength),
            Suffix = r.ReadFixedString(NameLength),
            Damage = r.ReadInt32(),
            Speed = r.ReadInt32(),
            Rarity = r.ReadInt32(),
        };
        for (var s = 1; s <= StatCount; s++)
        {
            rand.Stats[s] = r.ReadInt32();
        }

        return rand;
    }

    /// <summary>
    /// A content record sent as its raw VB6 memory bytes (VB6 <c>CopyMemory ByVal VarPtr(Item(n)), data(0), LenB(Item(n))</c>);
    /// null when the packet is too short.
    /// </summary>
    public static T? ReadRecord<T>(PacketReader r) where T : class, IVb6Record, new()
    {
        var size = RecordSize<T>.Value;
        if (r.Remaining < size)
        {
            return null;
        }

        var data = new byte[size];
        for (var i = 0; i < size; i++)
        {
            data[i] = r.ReadByte();
        }

        return Vb6MemoryReader.Read<T>(data);
    }

    private static class RecordSize<T> where T : IVb6Record, new()
    {
        public static readonly int Value = Vb6MemoryWriter.SizeOf(new T());
    }
}
