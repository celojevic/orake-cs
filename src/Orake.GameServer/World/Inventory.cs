using Microsoft.Extensions.Logging;
using Orake.Common.Game;
using Orake.Common.Text;
using Orake.GameServer.Content;
using Orake.GameServer.Networking;

namespace Orake.GameServer.World;

/// <summary>
/// Inventory, equipment and map pickups/drops (VB6 GiveInvItem, TakeInvItem, FindOpenInvSlot, GivePlayerItems,
/// GivePlayerRandomItem, PlayerUnequipItem, PlayerMapGetItem, PlayerMapDropItem ...).
/// </summary>
public sealed class Inventory
{
    public const int RedFlag = 185;
    public const int BlueFlag = 186;
    private const int NoPickupMap = 131;

    private readonly GameContent _content;
    private readonly ClientSessions _sessions;
    private readonly GamePackets _packets;
    private readonly MapItemService _mapItems;
    private readonly ILogger _playerLog;

    public Inventory(GameContent content, ClientSessions sessions, GamePackets packets, MapItemService mapItems, ILoggerFactory loggers)
    {
        _content = content;
        _sessions = sessions;
        _packets = packets;
        _mapItems = mapItems;
        _playerLog = loggers.CreateLogger("Orake.PlayerLog");
    }

    public ItemDefinition Item(int itemNum) => _content.Items[itemNum];

    public bool IsValidItem(int itemNum) => itemNum >= 1 && itemNum < _content.Items.Length;

    /// <summary>Currency and stackable items share one slot and use its value as the amount.</summary>
    public bool IsStackable(int itemNum) =>
        IsValidItem(itemNum) && (_content.Items[itemNum].Type == (byte)ItemType.Currency || _content.Items[itemNum].Stackable != 0);

    public string ItemName(int itemNum) => IsValidItem(itemNum) ? VbString.Trim(_content.Items[itemNum].Name) : string.Empty;

    /// <summary>A stack of the same item if stackable, otherwise the first empty slot; 0 if full.</summary>
    public int FindOpenSlot(ClientSession session, int itemNum, int exceptSlot = 0)
    {
        if (!IsValidItem(itemNum) || !session.IsPlaying)
        {
            return 0;
        }

        var inv = session.Character!.Inventory;
        if (IsStackable(itemNum))
        {
            for (var i = 1; i <= GameConstants.MaxPlayerInventory; i++)
            {
                if (i != exceptSlot && inv[i].ItemNum == itemNum)
                {
                    return i;
                }
            }
        }

        for (var i = 1; i <= GameConstants.MaxPlayerInventory; i++)
        {
            if (i != exceptSlot && inv[i].ItemNum == 0)
            {
                return i;
            }
        }

        return 0;
    }

    public int FreeSlots(ClientSession session) => session.Character!.Inventory.Skip(1).Count(s => s.ItemNum == 0);

    /// <summary>The first slot holding the item, or 0.</summary>
    public int FindItem(ClientSession session, int itemNum) =>
        Array.FindIndex(session.Character!.Inventory, 1, s => s.ItemNum == itemNum) is var i and > 0 ? i : 0;

    /// <summary>VB6 <c>HasItem</c>: the stack amount for stackables, 1 for others, 0 if missing.</summary>
    public int HasItem(ClientSession session, int itemNum)
    {
        var slot = FindItem(session, itemNum);
        if (slot == 0 || !IsValidItem(itemNum))
        {
            return 0;
        }

        return IsStackable(itemNum) ? session.Character!.Inventory[slot].Value : 1;
    }

    /// <summary>VB6 <c>CountPlayerInvItem</c>: total across slots (a value of 0 counts as 1).</summary>
    public int CountItem(ClientSession session, int itemNum) =>
        session.Character!.Inventory.Skip(1).Where(s => s.ItemNum == itemNum).Sum(s => s.Value == 0 ? 1 : s.Value);

    public bool Give(ClientSession session, int itemNum, int amount, bool sendUpdate = true)
    {
        var slot = FindOpenSlot(session, itemNum);
        if (slot == 0)
        {
            _packets.BattleMsg(session, "Your inventory is full.", ChatColor.BrightRed);
            return false;
        }

        var s = session.Character!.Inventory[slot];
        s.ItemNum = itemNum;
        s.Value = IsStackable(itemNum) ? s.Value + amount : 1;
        if (sendUpdate)
        {
            _packets.InventoryUpdate(session, slot);
        }

        return true;
    }

    /// <summary>VB6 <c>TakeInvItem</c>: removes an amount (0 means 1) from the first stack of the item.</summary>
    public bool Take(ClientSession session, int itemNum, int amount)
    {
        if (!session.IsPlaying || !IsValidItem(itemNum))
        {
            return false;
        }

        if (amount == 0)
        {
            amount = 1;
        }

        var inv = session.Character!.Inventory;
        for (var i = 1; i <= GameConstants.MaxPlayerInventory; i++)
        {
            if (inv[i].ItemNum != itemNum)
            {
                continue;
            }

            if (IsStackable(itemNum) && amount < inv[i].Value)
            {
                inv[i].Value -= amount;
                _packets.InventoryUpdate(session, i);
                return false;
            }

            inv[i].ItemNum = 0;
            inv[i].Value = 0;
            _packets.InventoryUpdate(session, i);
            return true;
        }

        return false;
    }

    /// <summary>VB6 <c>GivePlayerItems</c>: adds to an existing stack or fills empty slots one item each.</summary>
    public void GiveMany(ClientSession session, int itemNum, int count)
    {
        var inv = session.Character!.Inventory;
        if (IsStackable(itemNum))
        {
            for (var i = 1; i <= GameConstants.MaxPlayerInventory; i++)
            {
                if (inv[i].ItemNum == itemNum)
                {
                    inv[i].Value += count;
                    _packets.InventoryUpdate(session, i);
                    return;
                }
            }
        }

        var given = 0;
        for (var i = 1; i <= GameConstants.MaxPlayerInventory && given < count; i++)
        {
            if (inv[i].ItemNum != 0)
            {
                continue;
            }

            inv[i].ItemNum = itemNum;
            given++;
            if (IsStackable(itemNum))
            {
                inv[i].Value = count;
                given = count;
            }

            _packets.InventoryUpdate(session, i);
        }
    }

    /// <summary>VB6 <c>TakePlayerItems</c>.</summary>
    public void TakeMany(ClientSession session, int itemNum, int count)
    {
        var inv = session.Character!.Inventory;
        if (IsStackable(itemNum))
        {
            for (var i = 1; i <= GameConstants.MaxPlayerInventory; i++)
            {
                if (inv[i].ItemNum == itemNum && inv[i].Value > count)
                {
                    inv[i].Value -= count;
                    _packets.InventoryUpdate(session, i);
                    return;
                }
            }
        }

        var taken = 0;
        for (var i = 1; i <= GameConstants.MaxPlayerInventory && taken < count; i++)
        {
            if (inv[i].ItemNum == itemNum)
            {
                inv[i].ItemNum = 0;
                taken++;
                _packets.InventoryUpdate(session, i);
            }
        }
    }

    public static void ClearRandom(RandomItemStats stats)
    {
        stats.Prefix = VbString.ToFixed(string.Empty, GameConstants.NameLength);
        stats.Suffix = VbString.ToFixed(string.Empty, GameConstants.NameLength);
        stats.Damage = 0;
        stats.Speed = 0;
        stats.Rarity = 0;
        Array.Clear(stats.Stats, 0, stats.Stats.Length);
    }

    public static void CopyRandom(RandomItemStats from, RandomItemStats to)
    {
        to.Prefix = from.Prefix;
        to.Suffix = from.Suffix;
        to.Damage = from.Damage;
        to.Speed = from.Speed;
        to.Rarity = from.Rarity;
        Array.Copy(from.Stats, to.Stats, from.Stats.Length);
    }

    /// <summary>VB6 <c>GivePlayerRandomItem</c>: rolls rarity and an enchantment for a random-stat item.</summary>
    public void RollRandomStats(ClientSession session, int itemNum, int slot)
    {
        if (!IsValidItem(itemNum) || _content.Items[itemNum].Random == 0)
        {
            return;
        }

        var item = _content.Items[itemNum];
        var roll = VbRandom.Rand(1, 100);
        (int rarity, double bonus, string prefix) = roll switch
        {
            >= 95 => (5, 0.5, "Epic "),
            >= 80 => (4, 0.35, "Rare "),
            >= 60 => (3, 0.2, "Unrare "),
            >= 20 => (2, 0.0, string.Empty),
            _ => (1, 0.0, "Broken "),
        };

        var type = rarity == 1 ? 14 : VbRandom.Rand(1, GameConstants.MaxRandomTypes); // 14 = RANDOM_BROKEN
        var level = item.ItemLevel;
        var statAmount = PlayerStats.CLng(level * bonus);
        statAmount = rarity switch
        {
            5 when statAmount < 4 => 4,
            4 when statAmount < 3 => 3,
            3 when statAmount < 2 => 2,
            _ => statAmount,
        };

        var r = session.Character!.RandomInventory[slot];
        r.Prefix = VbString.ToFixed(prefix, GameConstants.NameLength);
        r.Rarity = rarity;
        r.Damage = item.Data2;
        r.Speed = item.Speed;
        var boost = level + statAmount;

        string suffix;
        switch (type)
        {
            case 1:
                suffix = " of Speed";
                r.Speed = PlayerStats.CLng(item.Speed - (item.Speed * bonus));
                break;
            case 2:
                suffix = " of Damage";
                r.Damage = PlayerStats.CLng(item.Data2 + (item.Data2 * Math.Max(bonus, 1)));
                break;
            case 3: suffix = " of Warrior"; Set(Stat.Attack, Stat.Endurance); break;
            case 4: suffix = " of Archer"; Set(Stat.Archery, Stat.Endurance); break;
            case 5: suffix = " of Mage"; Set(Stat.Sorcery, Stat.Endurance); break;
            case 6: suffix = " of Jester"; Set(Stat.Sorcery, Stat.Archery); break;
            case 7: suffix = " of Battlemage"; Set(Stat.Attack, Stat.Sorcery); break;
            case 8: suffix = " of Rogue"; Set(Stat.Attack, Stat.Archery); break;
            case 9: suffix = " of Tower"; Set(Stat.Endurance); break;
            case 10: suffix = " of Survival"; Set(Stat.Fishing); break;
            case 11: suffix = " of Perfection"; Set(Stat.Mining); break;
            case 12: suffix = " of Coalmen"; Set(Stat.Mining, Stat.Crafting); break;
            case 13: suffix = " of Bowyer"; Set(Stat.Woodcutting); break;
            case 14:
                r.Prefix = VbString.ToFixed("Broken ", GameConstants.NameLength);
                suffix = string.Empty;
                r.Rarity = 1;
                r.Damage = PlayerStats.CLng(item.Data2 - (item.Data2 / 10.0));
                r.Speed = PlayerStats.CLng(item.Speed + (item.Speed / 10.0));
                break;
            case 15:
                suffix = " of Prism";
                for (var i = 0; i < 4; i++)
                {
                    r.Stats[VbRandom.Rand(1, GameConstants.StatCount)] = boost;
                }

                break;
            default: suffix = " of Cannon"; Set(Stat.Attack, Stat.Sorcery, Stat.Archery); break;
        }

        r.Suffix = VbString.ToFixed(suffix, GameConstants.NameLength);

        void Set(params Stat[] stats)
        {
            foreach (var stat in stats)
            {
                r.Stats[(int)stat] = boost;
            }
        }
    }

    public void SwapSlots(ClientSession session, int oldSlot, int newSlot)
    {
        var c = session.Character!;
        (c.Inventory[oldSlot].ItemNum, c.Inventory[newSlot].ItemNum) = (c.Inventory[newSlot].ItemNum, c.Inventory[oldSlot].ItemNum);
        (c.Inventory[oldSlot].Value, c.Inventory[newSlot].Value) = (c.Inventory[newSlot].Value, c.Inventory[oldSlot].Value);
        var temp = new RandomItemStats();
        CopyRandom(c.RandomInventory[newSlot], temp);
        CopyRandom(c.RandomInventory[oldSlot], c.RandomInventory[newSlot]);
        CopyRandom(temp, c.RandomInventory[oldSlot]);
        _packets.Inventory(session);
    }

    /// <summary>VB6 <c>PlayerUnequipItem</c>: moves equipment (and its random stats) back to the inventory.</summary>
    public void Unequip(ClientSession session, int equipmentSlot, bool andDrop = false)
    {
        var c = session.Character!;
        if (equipmentSlot is < 1 or > GameConstants.EquipmentCount)
        {
            return;
        }

        var itemNum = c.Equipment[equipmentSlot];
        var slot = FindOpenSlot(session, itemNum);
        if (slot == 0)
        {
            _packets.BattleMsg(session, "Your inventory is full.", ChatColor.BrightRed);
            return;
        }

        c.Inventory[slot].ItemNum = itemNum;
        c.Inventory[slot].Value = 0;
        CopyRandom(c.RandomEquipment[equipmentSlot], c.RandomInventory[slot]);

        if (_content.Items[itemNum].Type == (byte)ItemType.Weapon)
        {
            session.InSpec = 0;
            session.CurrentSpec = 0;
            session.SpecTimer = 0;
        }

        ClearRandom(c.RandomEquipment[equipmentSlot]);
        _packets.Sound(session, c.X, c.Y, 2, itemNum);
        c.Equipment[equipmentSlot] = 0;
        _packets.WornEquipment(session);
        _packets.MapEquipment(session);
        _packets.Stats(session);

        if (andDrop)
        {
            Drop(session, slot, 1);
        }

        _packets.Inventory(session);
        _packets.Vital(session, Vital.Hp);
        _packets.Vital(session, Vital.Mp);
        PartyVitals?.Invoke(session);
    }

    // ---------------------------------------------------------------------------------------------
    // Map items
    // ---------------------------------------------------------------------------------------------

    private bool CanPickUp(ClientSession session, MapItem item)
    {
        var c = session.Character!;
        if (c.Flag > 0)
        {
            return false;
        }

        if (item.ItemNum is BlueFlag or RedFlag)
        {
            if (!session.InDeathMatch)
            {
                _packets.PlayerMsg(session, "you are not in a Capture the Flag event.", ChatColor.BrightRed);
                return false;
            }

            var ownTeam = item.ItemNum == BlueFlag ? 2 : 1;
            if (session.DeathMatchTeamChoice == ownTeam)
            {
                _packets.PlayerMsg(session, "This is your own flag.", ChatColor.BrightBlue);
            }

            return true;
        }

        return item.Owner.Length == 0 || item.Owner == session.Name;
    }

    /// <summary>VB6 <c>PlayerMapGetItem</c>: picks up the topmost item under the player.</summary>
    public void PickUp(ClientSession session)
    {
        var c = session.Character;
        if (c is null || !session.IsPlaying || session.InDeath || c.Map <= 0 || c.Map == NoPickupMap)
        {
            return;
        }

        var items = _mapItems.On(c.Map);
        for (var i = GameConstants.MaxMapItems; i >= 1; i--)
        {
            var item = items[i];
            if (!IsValidItem(item.ItemNum) || item.X != c.X || item.Y != c.Y || !CanPickUp(session, item))
            {
                continue;
            }

            var slot = FindOpenSlot(session, item.ItemNum);
            if (slot == 0)
            {
                _packets.BattleMsg(session, "Your inventory is full.", ChatColor.BrightRed);
                return;
            }

            var itemNum = item.ItemNum;
            if (_content.Items[itemNum].Random != 0)
            {
                if (VbString.Trim(item.RandomStats.Prefix).Length > 0 || VbString.Trim(item.RandomStats.Suffix).Length > 0)
                {
                    CopyRandom(item.RandomStats, c.RandomInventory[slot]);
                }
                else
                {
                    RollRandomStats(session, itemNum, slot);
                }
            }

            c.Inventory[slot].ItemNum = itemNum;
            string message;
            if (IsStackable(itemNum))
            {
                c.Inventory[slot].Value = (int)Math.Min((long)c.Inventory[slot].Value + item.Value, int.MaxValue);
                message = $"{item.Value} {ItemName(itemNum)}";
            }
            else
            {
                c.Inventory[slot].Value = 0;
                message = ItemName(itemNum);
            }

            if (itemNum == BlueFlag || itemNum == RedFlag)
            {
                c.Flag = itemNum == BlueFlag ? 2 : 1;
                _packets.Flags(session, c.Flag);
            }

            item.Clear();
            _packets.InventoryUpdate(session, slot);
            _mapItems.SpawnInSlot(i, 0, 0, c.Map, 0, 0);
            _playerLog.LogInformation("{Name} picked up {Item} at ({X},{Y}) in map {Map}", session.Name, message, c.X, c.Y, c.Map);
            _packets.ActionMsg(c.Map, message, ChatColor.White, ActionMessageType.Scroll, c.X * 32, c.Y * 32);
            ItemGathered?.Invoke(session, itemNum);
            return;
        }
    }

    /// <summary>VB6 <c>PlayerMapDropItem</c>.</summary>
    public void Drop(ClientSession session, int slot, int amount, ClientSession? killer = null)
    {
        var c = session.Character;
        if (c is null || !session.IsPlaying || slot is < 1 or > GameConstants.MaxPlayerInventory
            || session.InBank || session.InShop > 0 || session.InTrade > 0)
        {
            return;
        }

        var itemNum = c.Inventory[slot].ItemNum;
        if (!IsValidItem(itemNum))
        {
            return;
        }

        var definition = _content.Items[itemNum];
        if (definition.Type is (byte)ItemType.Key or (byte)ItemType.Pet || definition.BindType > 0)
        {
            _packets.PlayerMsg(session, $"You can't drop a {ItemName(itemNum)}.", ChatColor.BrightRed);
            return;
        }

        var mapSlot = _mapItems.FindOpenSlot(c.Map);
        if (mapSlot == 0)
        {
            _packets.BattleMsg(session, "Too many items are already on the ground. Please move over and try again.", ChatColor.BrightRed);
            return;
        }

        var mapItem = _mapItems.On(c.Map)[mapSlot];
        mapItem.ItemNum = itemNum;
        mapItem.X = c.X;
        mapItem.Y = c.Y;
        mapItem.CanDespawn = true;
        CopyRandom(c.RandomInventory[slot], mapItem.RandomStats);

        var isFlag = itemNum is BlueFlag or RedFlag;
        if (isFlag)
        {
            _packets.Flags(session, 0);
            c.Flag = 0;
        }

        if (IsStackable(itemNum))
        {
            var dropped = Math.Min(amount, c.Inventory[slot].Value);
            mapItem.Value = dropped;
            _packets.PlayerMsg(session, $"You have dropped {dropped} {ItemName(itemNum)}.", ChatColor.Yellow);
            if (amount >= c.Inventory[slot].Value)
            {
                c.Inventory[slot].ItemNum = 0;
                c.Inventory[slot].Value = 0;
            }
            else
            {
                c.Inventory[slot].Value -= amount;
            }
        }
        else
        {
            mapItem.Value = 0;
            _packets.PlayerMsg(session, $"You have dropped {Grammar.WithArticle(ItemName(itemNum))}.", ChatColor.Yellow);
            c.Inventory[slot].ItemNum = 0;
            c.Inventory[slot].Value = 0;
            ClearRandom(c.RandomInventory[slot]);
        }

        _playerLog.LogInformation("{Name} dropped {Item} x{Amount} at ({X},{Y}) in map {Map}", session.Name, ItemName(itemNum), amount, c.X, c.Y, c.Map);
        _packets.InventoryUpdate(session, slot);
        // VB6 passed the inventory slot here instead of the item number.
        ItemGathered?.Invoke(session, itemNum);

        // As in VB6, the spawn uses the requested amount and resets the owner timer to 30 seconds.
        if (isFlag)
        {
            _mapItems.SpawnInSlot(mapSlot, itemNum, amount, c.Map, c.X, c.Y);
        }
        else
        {
            _mapItems.SpawnInSlot(mapSlot, itemNum, amount, c.Map, c.X, c.Y, (killer ?? session).Name, mapItem.CanDespawn);
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Bank helpers (also used by BankFeature)
    // ---------------------------------------------------------------------------------------------

    /// <summary>VB6 <c>FindOpenBankSlot</c> for a bank tab.</summary>
    public int FindOpenBankSlot(Bank bank, int itemNum)
    {
        if (!IsValidItem(itemNum))
        {
            return 0;
        }

        for (var i = 1; i <= GameConstants.MaxBank; i++)
        {
            if (bank.Items[i].ItemNum == itemNum && _content.Items[itemNum].Random == 0)
            {
                return i;
            }
        }

        for (var i = 1; i <= GameConstants.MaxBank; i++)
        {
            if (bank.Items[i].ItemNum == 0)
            {
                return i;
            }
        }

        return 0;
    }

    /// <summary>Party vitals after an equipment change (set by the party service).</summary>
    public Action<ClientSession>? PartyVitals { get; set; }

    /// <summary>An item was picked up or dropped: quest "gather" tasks (set by the quest service).</summary>
    public Action<ClientSession, int>? ItemGathered { get; set; }
}
