using Microsoft.Extensions.Logging;
using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Protocol;
using Orake.GameServer.Networking;
using Orake.GameServer.World;

namespace Orake.GameServer.Features;

/// <summary>
/// Banks (VB6 HandleDepositItem, HandleWithdrawItem, HandleChangeBankSlots, HandleSwapBankSlots, HandleCloseBank,
/// HandleSwitchBankTab, GiveBankItem, TakeBankItem, PlayerSwitchBankSlots, SendBank, SendSwitchBankTab and the bank
/// tiles in PlayerMove). <see cref="ClientSession.BankUsed"/> is the open tab: 1/3 regular bank, 2/4 member bank.
/// "Noted" deposits and withdrawals store or hand out the item's <c>NoteItem</c> instead of the item itself.
/// </summary>
public sealed class BankFeature : IGameFeature
{
    private readonly GamePackets _packets;
    private readonly Inventory _inventory;
    private readonly PlayerPersistence _persistence;
    private readonly ILogger _playerLog;

    public BankFeature(GamePackets packets, Inventory inventory, PlayerPersistence persistence, WorldFeature world, ILoggerFactory loggers)
    {
        _packets = packets;
        _inventory = inventory;
        _persistence = persistence;
        _playerLog = loggers.CreateLogger("Orake.PlayerLog");

        world.TileHandlers[TileType.Bank] = (session, _, _) => OpenBank(session, 1);
        world.TileHandlers[TileType.BankMember] = (session, _, _) => OpenBank(session, 2);
    }

    public void Register(ClientPacketRouter router)
    {
        router.Register(ClientPacket.DepositItem, HandleDepositItem);
        router.Register(ClientPacket.WithdrawItem, HandleWithdrawItem);
        router.Register(ClientPacket.ChangeBankSlots, (session, reader) => HandleSwapBankSlots(session, reader, checkDeath: false));
        router.Register(ClientPacket.SwapBankSlots, (session, reader) => HandleSwapBankSlots(session, reader, checkDeath: true));
        router.Register(ClientPacket.CloseBank, HandleCloseBank);
        router.Register(ClientPacket.SwitchBankTab, HandleSwitchBankTab);
    }

    private bool OpenBank(ClientSession session, int tab)
    {
        session.BankUsed = tab;
        SendBank(session);
        session.InBank = true;
        return true;
    }

    private static Bank OpenTab(ClientSession session) => session.Banks.Tabs[session.BankUsed];

    private static bool CanUseBank(ClientSession session) =>
        session.IsPlaying && session.InBank && session.BankUsed is >= 1 and <= GameConstants.MaxBankTabs;

    /// <summary>VB6 <c>SendBank</c>: the open tab's contents (the client opens its bank window on this).</summary>
    public void SendBank(ClientSession session)
    {
        if (session.BankUsed is < 1 or > GameConstants.MaxBankTabs)
        {
            return;
        }

        var bank = OpenTab(session);
        var p = ClientSessions.Packet(ServerPacket.Bank, 5 + (GameConstants.MaxBank * (28 + (2 * GameConstants.NameLength) + (GameConstants.StatCount * 4))));
        p.WriteByte((byte)session.BankUsed);
        for (var i = 1; i <= GameConstants.MaxBank; i++)
        {
            var rand = bank.RandomItems[i];
            p.WriteInt32(bank.Items[i].ItemNum);
            p.WriteInt32(bank.Items[i].Value);
            p.WriteString(rand.Prefix);
            p.WriteString(rand.Suffix);
            p.WriteInt32(rand.Rarity);
            for (var s = 1; s <= GameConstants.StatCount; s++)
            {
                p.WriteInt32(rand.Stats[s]);
            }

            p.WriteInt32(rand.Damage);
            p.WriteInt32(rand.Speed);
        }

        ClientSessions.SendTo(session, p);
    }

    private void Save(ClientSession session)
    {
        _persistence.SaveAccount(session);
        _persistence.SaveBanks(session);
    }

    // ---------------------------------------------------------------------------------------------
    // Depositing
    // ---------------------------------------------------------------------------------------------

    private void HandleDepositItem(ClientSession session, PacketReader reader)
    {
        if (session.InTrade > 0 || session.InShop > 0)
        {
            return;
        }

        var invSlot = reader.ReadInt32();
        var amount = reader.ReadInt32();
        var noted = reader.ReadInt32();
        if (!reader.HasFailed && invSlot is >= 1 and <= GameConstants.MaxPlayerInventory)
        {
            Deposit(session, invSlot, amount, noted);
        }
    }

    /// <summary>VB6 <c>GiveBankItem</c>.</summary>
    public void Deposit(ClientSession session, int invSlot, int amount, int noted)
    {
        if (!CanUseBank(session) || amount < 0 || noted is not (0 or 1))
        {
            return;
        }

        var c = session.Character!;
        var itemNum = c.Inventory[invSlot].ItemNum;
        if (!_inventory.IsValidItem(itemNum))
        {
            return;
        }

        var bankItem = noted == 1 ? _inventory.Item(itemNum).NoteItem : itemNum;
        if (!_inventory.IsValidItem(bankItem))
        {
            return;
        }

        var bank = OpenTab(session);
        var verb = noted == 1 ? "note deposited" : "deposited";
        if (amount > c.Inventory[invSlot].Value)
        {
            // Kept: asking for more than a stack holds deposits nothing. For other items it deposits that many
            // copies from the whole inventory.
            if (_inventory.IsStackable(itemNum))
            {
                return;
            }

            if (!DepositMany(session, bank, itemNum, bankItem, amount, verb))
            {
                return;
            }
        }
        else
        {
            DepositOne(session, bank, invSlot, itemNum, bankItem, amount, noted);
        }

        Save(session);
        SendBank(session);
        _packets.InventoryUpdate(session, invSlot);
    }

    private bool DepositMany(ClientSession session, Bank bank, int itemNum, int bankItem, int amount, string verb)
    {
        var c = session.Character!;
        var random = _inventory.Item(bankItem).Random != 0;
        var bankSlot = _inventory.FindOpenBankSlot(bank, bankItem);
        if (bankSlot == 0)
        {
            return false;
        }

        var remaining = amount;
        var count = 0;
        for (var i = 1; i <= GameConstants.MaxPlayerInventory && remaining > 0; i++)
        {
            if (c.Inventory[i].ItemNum != itemNum)
            {
                continue;
            }

            remaining--;
            if (random)
            {
                // VB6 put every copy into one bank slot: the first lost its random stats, the rest stacked onto it.
                // Each random item now gets its own slot with its stats.
                bankSlot = _inventory.FindOpenBankSlot(bank, bankItem);
                if (bankSlot == 0)
                {
                    break;
                }

                Inventory.CopyRandom(c.RandomInventory[i], bank.RandomItems[bankSlot]);
            }

            bank.Items[bankSlot].Value = bank.Items[bankSlot].ItemNum == bankItem ? bank.Items[bankSlot].Value + 1 : 1;
            bank.Items[bankSlot].ItemNum = bankItem;
            c.Inventory[i].ItemNum = 0;
            c.Inventory[i].Value = 0;
            Inventory.ClearRandom(c.RandomInventory[i]);
            _packets.InventoryUpdate(session, i);
            count++;
        }

        _playerLog.LogInformation("{Name} {Verb} {Count} {Item} to bank {Bank}, slot: {Slot}",
            session.Name, verb, count, _inventory.ItemName(itemNum), session.BankUsed, bankSlot);
        return true;
    }

    private void DepositOne(ClientSession session, Bank bank, int invSlot, int itemNum, int bankItem, int amount, int noted)
    {
        var c = session.Character!;
        var bankSlot = _inventory.FindOpenBankSlot(bank, bankItem);
        if (bankSlot == 0)
        {
            return;
        }

        var slot = bank.Items[bankSlot];
        if (_inventory.IsStackable(itemNum))
        {
            // VB6 deposited nothing for an amount of 0 but still took one item. It also let an existing stack
            // overflow when depositing noted items.
            if (amount == 0 || (slot.ItemNum == bankItem && (long)slot.Value + amount > int.MaxValue))
            {
                return;
            }

            _playerLog.LogInformation("{Name} {Verb} {Amount} {Item} to bank {Bank}, slot: {Slot}",
                session.Name, noted == 1 ? "unnote deposited" : "deposited", amount, _inventory.ItemName(itemNum), session.BankUsed, bankSlot);
            slot.Value = slot.ItemNum == bankItem ? slot.Value + amount : amount;
            slot.ItemNum = bankItem;
            _inventory.Take(session, itemNum, amount);
            return;
        }

        _playerLog.LogInformation("{Name} {Verb} {Item} to bank {Bank}, slot: {Slot}",
            session.Name, noted == 1 ? "note deposited" : "deposited", _inventory.ItemName(itemNum), session.BankUsed, bankSlot);
        if (slot.ItemNum == bankItem)
        {
            // Only non-random items share a bank slot (FindOpenBankSlot).
            slot.Value++;
        }
        else
        {
            Inventory.CopyRandom(c.RandomInventory[invSlot], bank.RandomItems[bankSlot]);
            slot.ItemNum = bankItem;
            slot.Value = 1;
        }

        c.Inventory[invSlot].ItemNum = 0;
        c.Inventory[invSlot].Value = 0;
        Inventory.ClearRandom(c.RandomInventory[invSlot]);
    }

    // ---------------------------------------------------------------------------------------------
    // Withdrawing
    // ---------------------------------------------------------------------------------------------

    private void HandleWithdrawItem(ClientSession session, PacketReader reader)
    {
        if (session.InTrade > 0 || session.InShop > 0)
        {
            return;
        }

        var bankSlot = reader.ReadInt32();
        var amount = reader.ReadInt32();
        var noted = reader.ReadInt32();
        if (!reader.HasFailed && bankSlot is >= 1 and <= GameConstants.MaxBank)
        {
            Withdraw(session, bankSlot, amount, noted);
        }
    }

    /// <summary>VB6 <c>TakeBankItem</c>.</summary>
    public void Withdraw(ClientSession session, int bankSlot, int amount, int noted)
    {
        if (!CanUseBank(session) || amount <= 0 || noted is not (0 or 1))
        {
            return;
        }

        var bank = OpenTab(session);
        var slot = bank.Items[bankSlot];
        amount = Math.Min(amount, slot.Value);
        var bankItem = slot.ItemNum;
        if (!_inventory.IsValidItem(bankItem))
        {
            return;
        }

        // VB6 looked for room for the bank item even when handing out its noted counterpart, so the noted item
        // could fail to fit and be lost.
        var giveItem = noted == 1 ? _inventory.Item(bankItem).NoteItem : bankItem;
        if (!_inventory.IsValidItem(giveItem) || _inventory.FindOpenSlot(session, giveItem) == 0)
        {
            return;
        }

        var c = session.Character!;
        var verb = noted == 1 ? "note withdrew" : "withdrew";
        if (_inventory.IsStackable(giveItem))
        {
            // VB6 let the inventory stack overflow.
            var held = c.Inventory[_inventory.FindOpenSlot(session, giveItem)];
            if (held.ItemNum == giveItem && (long)held.Value + amount > int.MaxValue)
            {
                return;
            }

            _inventory.Give(session, giveItem, amount);
            _playerLog.LogInformation("{Name} {Verb} {Amount} {Item} from bank {Bank}, slot: {Slot}",
                session.Name, verb, amount, _inventory.ItemName(giveItem), session.BankUsed, bankSlot);
            slot.Value -= amount;
            if (slot.Value <= 0)
            {
                slot.ItemNum = 0;
                slot.Value = 0;
            }
        }
        else
        {
            // One item per inventory slot until the amount is reached, the bank slot is empty or the inventory is full.
            var count = 0;
            for (var x = 1; x <= amount && slot.ItemNum != 0; x++)
            {
                var invSlot = _inventory.FindOpenSlot(session, giveItem);
                if (invSlot == 0)
                {
                    break;
                }

                // VB6 only copied random stats when a single item was withdrawn; withdrawing several lost them.
                Inventory.CopyRandom(bank.RandomItems[bankSlot], c.RandomInventory[invSlot]);
                _inventory.Give(session, giveItem, 0);
                count++;
                if (slot.Value > 1)
                {
                    slot.Value--;
                }
                else
                {
                    slot.ItemNum = 0;
                    slot.Value = 0;
                    Inventory.ClearRandom(bank.RandomItems[bankSlot]);
                }
            }

            _playerLog.LogInformation("{Name} {Verb} {Count} {Item} from bank {Bank}, slot: {Slot}",
                session.Name, verb, count, _inventory.ItemName(giveItem), session.BankUsed, bankSlot);
        }

        Save(session);
        SendBank(session);
    }

    // ---------------------------------------------------------------------------------------------
    // Slots, tabs and closing
    // ---------------------------------------------------------------------------------------------

    /// <summary>VB6 <c>HandleChangeBankSlots</c> / <c>HandleSwapBankSlots</c> (the latter also refuses the dead).</summary>
    private void HandleSwapBankSlots(ClientSession session, PacketReader reader, bool checkDeath)
    {
        if (session.InTrade > 0 || session.InShop > 0 || (checkDeath && session.InDeath))
        {
            return;
        }

        var oldSlot = reader.ReadInt32();
        var newSlot = reader.ReadInt32();
        if (reader.HasFailed || oldSlot is < 1 or > GameConstants.MaxBank || newSlot is < 1 or > GameConstants.MaxBank || !CanUseBank(session))
        {
            return;
        }

        var bank = OpenTab(session);
        (bank.Items[oldSlot].ItemNum, bank.Items[newSlot].ItemNum) = (bank.Items[newSlot].ItemNum, bank.Items[oldSlot].ItemNum);
        (bank.Items[oldSlot].Value, bank.Items[newSlot].Value) = (bank.Items[newSlot].Value, bank.Items[oldSlot].Value);
        var temp = new RandomItemStats();
        Inventory.CopyRandom(bank.RandomItems[newSlot], temp);
        Inventory.CopyRandom(bank.RandomItems[oldSlot], bank.RandomItems[newSlot]);
        Inventory.CopyRandom(temp, bank.RandomItems[oldSlot]);
        SendBank(session);
    }

    private void HandleCloseBank(ClientSession session, PacketReader reader)
    {
        Save(session);
        session.InBank = false;
        session.BankUsed = 0;
    }

    /// <summary>
    /// VB6 <c>HandleSwitchBankTab</c>/<c>SendSwitchBankTab</c>: the client sends the tab it shows and gets the other
    /// tab of the same bank (1 and 3; 2 and 4 for members).
    /// </summary>
    private void HandleSwitchBankTab(ClientSession session, PacketReader reader)
    {
        if (session.InShop > 0 || session.InTrade > 0 || !session.IsPlaying)
        {
            return;
        }

        Save(session);
        var tab = reader.ReadByte();
        if (reader.HasFailed || tab is < 1 or > GameConstants.MaxBankTabs)
        {
            return;
        }

        // VB6 answered any tab without checking that the player stood at a bank, or which bank: a regular bank could
        // open the member tabs, and non-members could open tab 4. Now only the open bank's tabs can be switched.
        if (!CanUseBank(session) || PlayerBanks.IsMemberTab(tab) != PlayerBanks.IsMemberTab(session.BankUsed))
        {
            return;
        }

        session.BankUsed = tab switch
        {
            1 => 3,
            3 => 1,
            _ when session.Account!.IsMember == 0 => 2,
            2 => 4,
            _ => 2,
        };
        SendBank(session);
    }
}
