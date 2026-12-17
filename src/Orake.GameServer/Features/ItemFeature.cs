using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Protocol;
using Orake.Common.Storage;
using Orake.Common.Text;
using Orake.GameServer.Content;
using Orake.GameServer.Networking;
using Orake.GameServer.World;

namespace Orake.GameServer.Features;

/// <summary>
/// Using, equipping, moving, dropping and picking up items (VB6 UseItem, UseItemContainer, HandleChangeName,
/// HandleMapGetItem/DropItem, HandleSwapInvSlots, HandleUnequip, HandleCancelBuff).
/// </summary>
public sealed class ItemFeature : IGameFeature
{
    private readonly GameServerOptions _options;
    private readonly ClientSessions _sessions;
    private readonly GameContent _content;
    private readonly GameWorld _world;
    private readonly GamePackets _packets;
    private readonly Inventory _inventory;
    private readonly Progression _progression;
    private readonly PlayerStats _stats;
    private readonly PlayerPersistence _persistence;
    private readonly ICharacterNameRegistry _names;
    private readonly CharacterNameHolds _nameHolds;
    private readonly ILogger<ItemFeature> _logger;

    public ItemFeature(
        IOptions<GameServerOptions> options,
        ClientSessions sessions,
        GameContent content,
        GameWorld world,
        GamePackets packets,
        Inventory inventory,
        Progression progression,
        PlayerStats stats,
        PlayerPersistence persistence,
        ICharacterNameRegistry names,
        CharacterNameHolds nameHolds,
        ILogger<ItemFeature> logger)
    {
        _options = options.Value;
        _sessions = sessions;
        _content = content;
        _world = world;
        _packets = packets;
        _inventory = inventory;
        _progression = progression;
        _stats = stats;
        _persistence = persistence;
        _names = names;
        _nameHolds = nameHolds;
        _logger = logger;
    }

    public void Register(ClientPacketRouter router)
    {
        router.Register(ClientPacket.UseItem, HandleUseItem);
        router.Register(ClientPacket.MapGetItem, HandleMapGetItem);
        router.Register(ClientPacket.MapDropItem, HandleMapDropItem);
        router.Register(ClientPacket.SwapInvSlots, HandleSwapInvSlots);
        router.Register(ClientPacket.Unequip, HandleUnequip);
        router.Register(ClientPacket.ChangeName, HandleChangeNameAsync);
        router.Register(ClientPacket.CancelBuff, HandleCancelBuff);
    }

    private static bool IsBusy(ClientSession s) => s.InTrade > 0 || s.InBank || s.InShop > 0;

    private void HandleMapGetItem(ClientSession session, PacketReader reader)
    {
        if (!IsBusy(session))
        {
            _inventory.PickUp(session);
        }
    }

    private void HandleMapDropItem(ClientSession session, PacketReader reader)
    {
        var amount = reader.ReadInt32();
        var slot = reader.ReadInt32();
        if (IsBusy(session) || !session.IsPlaying || slot is < 1 or > GameConstants.MaxPlayerInventory)
        {
            return;
        }

        var inv = session.Character!.Inventory[slot];
        if (!_inventory.IsValidItem(inv.ItemNum))
        {
            return;
        }

        if (_inventory.IsStackable(inv.ItemNum) && (amount < 1 || amount > inv.Value))
        {
            return;
        }

        if (amount <= inv.Value)
        {
            _inventory.Drop(session, slot, amount);
        }
    }

    private void HandleSwapInvSlots(ClientSession session, PacketReader reader)
    {
        var oldSlot = reader.ReadInt32();
        var newSlot = reader.ReadInt32();
        if (IsBusy(session) || session.InDeath || !session.IsPlaying
            || oldSlot is < 1 or > GameConstants.MaxPlayerInventory || newSlot is < 1 or > GameConstants.MaxPlayerInventory)
        {
            return;
        }

        _inventory.SwapSlots(session, oldSlot, newSlot);
    }

    private void HandleUnequip(ClientSession session, PacketReader reader)
    {
        var slot = reader.ReadInt32();
        if (!IsBusy(session) && session.IsPlaying)
        {
            _inventory.Unequip(session, slot);
        }
    }

    private void HandleCancelBuff(ClientSession session, PacketReader reader)
    {
        var slot = reader.ReadByte();
        if (session.Character is null || slot is < 1 or > GameConstants.MaxBuffs)
        {
            return;
        }

        session.Buffs[slot] = BuffType.None;
        session.BuffTimers[slot] = 0;
        session.BuffValues[slot] = 0;
    }

    private void HandleUseItem(ClientSession session, PacketReader reader)
    {
        var slot = reader.ReadInt32();
        if (!IsBusy(session) && slot is >= 1 and <= GameConstants.MaxPlayerInventory)
        {
            UseItem(session, slot);
        }
    }

    // ---------------------------------------------------------------------------------------------
    // UseItem
    // ---------------------------------------------------------------------------------------------

    /// <summary>VB6 <c>UseItem</c>.</summary>
    public void UseItem(ClientSession session, int slot)
    {
        var c = session.Character;
        if (c is null || !session.IsPlaying || session.InDeath || session.InTrade > 0 || session.Account!.IsFrozen == 1)
        {
            return;
        }

        var itemNum = c.Inventory[slot].ItemNum;
        if (!_inventory.IsValidItem(itemNum))
        {
            return;
        }

        var item = _content.Items[itemNum];
        if (session.Access < (byte)AccessLevel.Mapper && item.IsMember > 0 && session.Account.IsMember == 0)
        {
            _packets.BattleMsg(session, "This is a members-only item and can not be used without membership.", ChatColor.BrightRed);
            return;
        }

        switch ((ItemType)item.Type)
        {
            case ItemType.Container:
                UseContainer(session, itemNum);
                break;
            case ItemType.ChangeName:
                if (MeetsRequirements(session, item, "use", classVerb: "equip"))
                {
                    session.TempInvSlot = slot;
                    GamePackets.AskChangeName(session);
                }

                break;
            case ItemType.Cosmetic:
                EquipCosmetic(session, slot, itemNum);
                break;
            case ItemType.Armor: Equip(session, slot, itemNum, EquipmentSlot.Armor, EquipStyle.Grammar); break;
            case ItemType.Ring: Equip(session, slot, itemNum, EquipmentSlot.Ring, EquipStyle.Grammar); break;
            case ItemType.Legs: Equip(session, slot, itemNum, EquipmentSlot.Legs, EquipStyle.Plain); break;
            case ItemType.Boots: Equip(session, slot, itemNum, EquipmentSlot.Boots, EquipStyle.Plain); break;
            case ItemType.Weapon: Equip(session, slot, itemNum, EquipmentSlot.Weapon, EquipStyle.Silent); break;
            case ItemType.Helmet: Equip(session, slot, itemNum, EquipmentSlot.Helmet, EquipStyle.Silent); break;
            case ItemType.Shield: Equip(session, slot, itemNum, EquipmentSlot.Shield, EquipStyle.SilentStatsFirst); break;
            case ItemType.Aura: Equip(session, slot, itemNum, EquipmentSlot.Aura, EquipStyle.SilentStatsFirst); break;
            case ItemType.CostumeRing: Equip(session, slot, itemNum, EquipmentSlot.CostumeRing, EquipStyle.SilentStatsFirst); break;
            case ItemType.CostumeArmor: Equip(session, slot, itemNum, EquipmentSlot.CostumeArmor, EquipStyle.SilentStatsFirst); break;
            case ItemType.CostumeLegs: Equip(session, slot, itemNum, EquipmentSlot.CostumeLegs, EquipStyle.SilentStatsFirst); break;
            case ItemType.CostumeRing2: Equip(session, slot, itemNum, EquipmentSlot.CostumeRing2, EquipStyle.SilentStatsFirst); break;
            case ItemType.Necklace: Equip(session, slot, itemNum, EquipmentSlot.Necklace, EquipStyle.SilentStatsFirst); break;
            case ItemType.Gloves: Equip(session, slot, itemNum, EquipmentSlot.Gloves, EquipStyle.SilentStatsFirst); break;
            case ItemType.Consume:
                Consume(session, slot, itemNum);
                break;
            case ItemType.Key:
                // The VB6 door-opening code was removed long ago; using a key only plays its sound.
                if (MeetsRequirements(session, item, "use", classVerb: "equip"))
                {
                    _packets.Sound(session, c.X, c.Y, 2, itemNum);
                }

                break;
            case ItemType.Spell:
                LearnSpell(session, itemNum);
                break;
            case ItemType.Pet:
            case ItemType.PetStats:
                UsePetItem?.Invoke(session, itemNum);
                break;
        }
    }

    /// <summary>Stat, level, class and access requirements, with VB6's messages.</summary>
    private bool MeetsRequirements(ClientSession session, ItemDefinition item, string verb, string classVerb)
    {
        for (var s = 1; s <= GameConstants.StatCount; s++)
        {
            if (PlayerStats.RawStat(session, (Stat)s) < item.StatReq[s])
            {
                _packets.BattleMsg(session, $"You do not meet the stat requirements to {verb} this item.", ChatColor.BrightRed);
                return false;
            }
        }

        if (PlayerStats.TotalLevel(session) < item.LevelReq)
        {
            _packets.BattleMsg(session, $"You do not meet the level requirement to {verb} this item.", ChatColor.BrightRed);
            return false;
        }

        var playerClass = session.Character!.Class;
        if (playerClass is >= 1 and <= GameConstants.MaxClasses && item.ClassReq[playerClass] > 0)
        {
            _packets.BattleMsg(session, $"You do not meet the class requirement to {classVerb} this item.", ChatColor.BrightRed);
            return false;
        }

        if (session.Access < item.AccessReq)
        {
            _packets.BattleMsg(session, $"You do not meet the access requirement to {verb} this item.", ChatColor.BrightRed);
            return false;
        }

        return true;
    }

    /// <summary>The small differences between VB6's per-slot copies of the equip code.</summary>
    private enum EquipStyle
    {
        /// <summary>"You equip a Sword" (armor, ring).</summary>
        Grammar,
        /// <summary>"You equip Sword" (legs, boots).</summary>
        Plain,
        /// <summary>No message (weapon, helmet).</summary>
        Silent,
        /// <summary>No message; stats sent right away and equipment updates after the vitals (shield, aura, costumes, necklace, gloves).</summary>
        SilentStatsFirst,
    }

    private void Equip(ClientSession session, int slot, int itemNum, EquipmentSlot equipmentSlot, EquipStyle style)
    {
        var c = session.Character!;
        var item = _content.Items[itemNum];
        if (!MeetsRequirements(session, item, "equip", classVerb: "equip"))
        {
            return;
        }

        // Two-handed weapons and shields exclude each other.
        if (equipmentSlot == EquipmentSlot.Weapon && item.IsTwoHanded > 0 && c.Equipment[(int)EquipmentSlot.Shield] > 0)
        {
            if (_inventory.FindOpenSlot(session, c.Equipment[(int)EquipmentSlot.Shield]) == 0)
            {
                _packets.BattleMsg(session, "This is two-handed weapon. You need a free inventory slot to unequip the items in your hands.", ChatColor.BrightRed);
                return;
            }

            _inventory.Unequip(session, (int)EquipmentSlot.Shield);
        }

        if (equipmentSlot == EquipmentSlot.Shield)
        {
            var weapon = c.Equipment[(int)EquipmentSlot.Weapon];
            if (weapon > 0 && _content.Items[weapon].IsTwoHanded > 0)
            {
                _packets.BattleMsg(session, "You have a two-handed weapon equipped! Please unequip it first.", ChatColor.BrightRed);
                return;
            }
        }

        if (!_options.PvP && item.IsPvpArmor != 0)
        {
            _packets.BattleMsg(session, "You only can wear this on a PVP server.", ChatColor.BrightRed);
            return;
        }

        var oldItem = c.Equipment[(int)equipmentSlot];
        var oldStats = new RandomItemStats();
        Inventory.CopyRandom(c.RandomEquipment[(int)equipmentSlot], oldStats);

        c.Equipment[(int)equipmentSlot] = itemNum;
        Inventory.CopyRandom(c.RandomInventory[slot], c.RandomEquipment[(int)equipmentSlot]);
        var name = VbString.Trim(item.Name);
        switch (style)
        {
            case EquipStyle.Grammar:
                _packets.BattleMsg(session, "You equip " + Grammar.WithArticle(name), ChatColor.BrightGreen);
                break;
            case EquipStyle.Plain:
                _packets.BattleMsg(session, "You equip " + name, ChatColor.BrightGreen);
                break;
            case EquipStyle.SilentStatsFirst:
                _packets.Stats(session);
                break;
        }

        c.Inventory[slot].ItemNum = 0;
        c.Inventory[slot].Value = 0;
        Inventory.ClearRandom(c.RandomInventory[slot]);

        if (oldItem > 0)
        {
            var free = _inventory.FindOpenSlot(session, oldItem);
            if (free > 0)
            {
                c.Inventory[free].ItemNum = oldItem;
                c.Inventory[free].Value = 0;
                Inventory.CopyRandom(oldStats, c.RandomInventory[free]);
            }
        }

        if (style == EquipStyle.SilentStatsFirst)
        {
            _packets.Vital(session, Vital.Hp);
            _packets.Vital(session, Vital.Mp);
            _packets.WornEquipment(session);
            _packets.MapEquipment(session);
            _packets.Inventory(session);
        }
        else
        {
            _packets.WornEquipment(session);
            _packets.MapEquipment(session);
            _packets.Inventory(session);
            _packets.Stats(session);
            _packets.Vital(session, Vital.Hp);
            _packets.Vital(session, Vital.Mp);
        }

        _inventory.PartyVitals?.Invoke(session);
        _packets.Sound(session, c.X, c.Y, 2, itemNum);
        session.ItemUseTimer = GameLoop.Now;
    }

    /// <summary>
    /// Cosmetics only require enough kills, and (as in VB6) don't carry random stats. VB6's Select Case listed
    /// cosmetics twice; only the first branch could ever run, and that is the one ported.
    /// </summary>
    private void EquipCosmetic(ClientSession session, int slot, int itemNum)
    {
        var c = session.Character!;
        var item = _content.Items[itemNum];
        if (c.KillCount < item.StatReq[(int)Stat.Kills])
        {
            _packets.BattleMsg(session, "You do not meet the stat requirements to equip this item.", ChatColor.BrightRed);
            return;
        }

        if (!_options.PvP && item.IsPvpArmor != 0)
        {
            _packets.BattleMsg(session, "You only can wear this on a PVP server.", ChatColor.BrightRed);
            return;
        }

        var oldItem = c.Equipment[(int)EquipmentSlot.Cosmetic];
        c.Equipment[(int)EquipmentSlot.Cosmetic] = itemNum;
        _packets.BattleMsg(session, "You equip " + Grammar.WithArticle(VbString.Trim(item.Name)), ChatColor.BrightGreen);
        c.Inventory[slot].ItemNum = 0;
        c.Inventory[slot].Value = 0;
        Inventory.ClearRandom(c.RandomInventory[slot]);

        if (oldItem > 0 && _inventory.FindOpenSlot(session, oldItem) is var free and > 0)
        {
            c.Inventory[free].ItemNum = oldItem;
            c.Inventory[free].Value = 0;
        }

        _packets.WornEquipment(session);
        _packets.MapEquipment(session);
        _packets.Inventory(session);
        _packets.Sound(session, c.X, c.Y, 2, itemNum);
        session.ItemUseTimer = GameLoop.Now;
    }

    private void Consume(ClientSession session, int slot, int itemNum)
    {
        var c = session.Character!;
        var item = _content.Items[itemNum];
        if (!MeetsRequirements(session, item, "use", classVerb: "equip"))
        {
            return;
        }

        bool didHeal = false, didBuff = false, didConsume = false;

        // Badge icons shown next to the player.
        if (item.ItemIcon > 0)
        {
            var changed = item.ItemIcon switch
            {
                1 when c.ItemLeft != item.Pic => SetBadge(left: true, right: false),
                2 when c.ItemRight != item.Pic => SetBadge(left: false, right: true),
                3 when c.ItemLeft != item.Pic && c.ItemRight != item.Pic => SetBadge(left: true, right: true),
                _ => false,
            };

            if (changed)
            {
                _sessions.SendToMap(c.Map, _packets.PlayerData(session));
            }

            didConsume = true;
        }

        if (item.CustomType is 1 or 2 && (_world.WorldBless || _world.WorldBless2))
        {
            _packets.BattleMsg(session, "A World Blessing is already active.", ChatColor.BrightRed);
            return;
        }

        if (item.CustomType > 0)
        {
            didConsume = true;
        }

        if (item.AddHp > 0)
        {
            if (session.HpPot != 0)
            {
                _packets.PlayerMsg(session, "Cannot consume yet.", ChatColor.BrightRed);
                return;
            }

            // VB6 added without a cap, so potions could overheal; HP is capped at the maximum here.
            _progression.SetVital(session, Vital.Hp, c.Vitals[(int)Vital.Hp] + item.AddHp);
            _packets.ActionMsg(c.Map, "+" + item.AddHp, ChatColor.BrightGreen, ActionMessageType.Scroll, c.X * 32, c.Y * 32);
            _packets.Vital(session, Vital.Hp);
            session.HpPot = itemNum;
            didHeal = true;
        }

        if (item.AddMp > 0)
        {
            if (session.MpPot != 0)
            {
                _packets.PlayerMsg(session, "Cannot consume yet.", ChatColor.BrightRed);
                return;
            }

            _progression.SetVital(session, Vital.Mp, c.Vitals[(int)Vital.Mp] + item.AddMp);
            _packets.ActionMsg(c.Map, "+" + item.AddMp, ChatColor.BrightBlue, ActionMessageType.Scroll, c.X * 32, c.Y * 32);
            _packets.Vital(session, Vital.Mp);
            session.MpPot = itemNum;
            didHeal = true;
        }

        if (item.AddExp > 0 && item.ExpStat is >= 1 and <= GameConstants.StatCount)
        {
            _progression.GiveExperience(session, (Stat)item.ExpStat, item.AddExp);
            didConsume = true;
        }

        foreach (var (buff, value, duration) in new[] { (item.Buff1, item.Buff1Value, item.Buff1Duration), (item.Buff2, item.Buff2Value, item.Buff2Duration) })
        {
            if (buff <= 0 || duration <= 0 || value <= 0)
            {
                continue;
            }

            if (Progression.FindOpenBuffSlot(session) == 0)
            {
                _packets.BattleMsg(session, "You already have too many buffs.", ChatColor.BrightRed);
                break;
            }

            _progression.ApplyBuff(session, (BuffType)buff, duration, value, itemNum);
            didBuff = true;
        }

        switch (item.CustomType)
        {
            case 1:
                _world.WorldBless = true;
                _world.Bless1Seconds = item.CustomData * 60;
                _packets.WorldBless();
                break;
            case 2:
                _world.WorldBless2 = true;
                _world.Bless2Seconds = item.CustomData * 60;
                _packets.WorldBless();
                break;
            case 3:
                if (session.Account!.IsMember != 0)
                {
                    _packets.PlayerMsg(session, "You must wait until your membership has expired to activate it again!", ChatColor.BrightRed);
                    return;
                }

                var (days, label) = item.CustomData switch
                {
                    0 => (31, "one month"),
                    1 => (93, "three months"),
                    2 => (186, "six months"),
                    3 => (365, "one year"),
                    _ => (0, string.Empty),
                };

                if (days > 0)
                {
                    session.Account.DateCount = VbString.ToFixed(
                        DateTime.Today.AddDays(days).ToString("M/d/yyyy", CultureInfo.InvariantCulture), GameConstants.NameLength);
                    session.Account.IsMember = 1;
                    _persistence.SaveAccount(session);
                    _packets.PlayerMsg(session, $"You have been granted {label} of membership access. Thanks for your support!", ChatColor.BrightCyan);
                }

                break;
        }

        _packets.Sound(session, c.X, c.Y, 2, itemNum);
        session.ItemUseTimer = GameLoop.Now;

        if (didHeal || didBuff || didConsume)
        {
            if (item.ItemIcon <= 0)
            {
                _inventory.Take(session, itemNum, 1);
            }

            if (item.ConsumeItem != 0)
            {
                _inventory.Give(session, item.ConsumeItem, 1);
            }
        }

        bool SetBadge(bool left, bool right)
        {
            if (left)
            {
                c.ItemLeft = item.Pic;
            }

            if (right)
            {
                c.ItemRight = item.Pic;
            }

            return true;
        }
    }

    private void LearnSpell(ClientSession session, int itemNum)
    {
        var c = session.Character!;
        var item = _content.Items[itemNum];
        if (!MeetsRequirements(session, item, "use", classVerb: "equip"))
        {
            return;
        }

        var spellNum = item.Data1;
        if (spellNum > 0 && spellNum < _content.Spells.Length)
        {
            var spell = _content.Spells[spellNum];
            var free = Array.FindIndex(c.Spells, 1, s => s == 0);
            if (c.Class is >= 1 and <= GameConstants.MaxClasses && spell.ClassReq[c.Class] != 0)
            {
                // VB6 passed the whole ClassReq array to GetClassName here, a runtime error; the message is simpler.
                _packets.BattleMsg(session, "This spell can not be learned by your class.", ChatColor.BrightRed);
            }
            else if (spell.LevelReq > PlayerStats.TotalLevel(session))
            {
                _packets.BattleMsg(session, $"You must be level {spell.LevelReq} to learn this skill.", ChatColor.BrightRed);
            }
            else if (free < 1)
            {
                _packets.BattleMsg(session, "You cannot learn any more skills.", ChatColor.BrightRed);
            }
            else if (c.Spells.Skip(1).Contains(spellNum))
            {
                _packets.BattleMsg(session, "You already have knowledge of this skill.", ChatColor.BrightRed);
            }
            else
            {
                c.Spells[free] = spellNum;
                // VB6 checked Item(spellNum).CastSpell (an item, looked up by spell number) before the animation.
                if (_inventory.IsValidItem(spellNum) && _content.Items[spellNum].CastSpell == 0)
                {
                    _packets.Animation(c.Map, item.Animation, 0, 0, TargetType.Player, session.Slot);
                }

                _inventory.Take(session, itemNum, 0);
                _packets.BattleMsg(session, $"You feel the rush of knowledge fill your mind. You can now use {VbString.Trim(spell.Name)}.", ChatColor.BrightGreen);
            }
        }

        _packets.Sound(session, c.X, c.Y, 2, itemNum);
        session.ItemUseTimer = GameLoop.Now;
    }

    // ---------------------------------------------------------------------------------------------
    // Containers
    // ---------------------------------------------------------------------------------------------

    /// <summary>VB6 <c>UseItemContainer</c>: opens a box, optionally consuming a key item.</summary>
    private void UseContainer(ClientSession session, int itemNum)
    {
        var item = _content.Items[itemNum];
        var free = _inventory.FreeSlots(session);
        if (free < 1)
        {
            _packets.PlayerMsg(session, "You have no free inventory slots! Make room in your inventory!", ChatColor.BrightRed);
            return;
        }

        if (item.ConsumeItem > 0 && _inventory.CountItem(session, item.ConsumeItem) < item.Data2)
        {
            _packets.PlayerMsg(session, $"You need {item.Data2} {_inventory.ItemName(item.ConsumeItem)} to unlock {VbString.Trim(item.Name)}!", ChatColor.BrightRed);
            return;
        }

        if (item.Data1 > 0)
        {
            if (free < item.Data1)
            {
                _packets.PlayerMsg(session, "You have no free inventory slots! Make room in your inventory!", ChatColor.BrightRed);
                return;
            }

            var rewards = item.ContainerType >= 1 ? PickByChance(item) : PickLegacy(session, item, free);
            if (rewards is null)
            {
                if (item.ContainerType >= 1)
                {
                    _packets.PlayerMsg(session, "Please report this to a GM: Container error.", ChatColor.BrightRed);
                }

                return;
            }

            GiveRewards(session, item, rewards);
        }
        else
        {
            var needed = 0;
            foreach (var entry in item.Container.Skip(1).Where(e => e.ItemNum > 0))
            {
                needed += _inventory.IsStackable(entry.ItemNum) ? 1 : entry.Value;
            }

            if (free < needed)
            {
                _packets.PlayerMsg(session, $"You have no free inventory slots! You'll need {needed} free inventory slots!", ChatColor.BrightRed);
                return;
            }

            GiveRewards(session, item, item.Container.Skip(1).Where(e => e.ItemNum > 0).ToList());
        }

        if (item.ConsumeItem > 0 && item.Data2 > 0)
        {
            _inventory.Take(session, item.ConsumeItem, item.Data2);
        }

        _inventory.Take(session, itemNum, 1);
    }

    private void GiveRewards(ClientSession session, ItemDefinition container, List<ContainerEntry> rewards)
    {
        _packets.PlayerMsg(session, $"You open up {VbString.Trim(container.Name)}.", ChatColor.Yellow);
        foreach (var reward in rewards)
        {
            _packets.PlayerMsg(session, $"{_inventory.ItemName(reward.ItemNum)} x{reward.Value} received!", ChatColor.Yellow);
            _inventory.GiveMany(session, reward.ItemNum, reward.Value);
        }
    }

    /// <summary>
    /// VB6 <c>SelectRandomContainerItem</c> (ContainerType >= 1): each entry has a 1-in-Chance roll, repeated in
    /// rounds until Data1 entries are picked (at most 1000 rounds).
    /// </summary>
    private List<ContainerEntry>? PickByChance(ItemDefinition container)
    {
        var wanted = container.Data1;
        var candidates = container.Container.Skip(1).Where(e => e.ItemNum > 0).ToList();
        if (candidates.Count + 1 < wanted)
        {
            return null;
        }

        var picked = new List<ContainerEntry>();
        var taken = new bool[candidates.Count];
        for (var round = 0; round < 1000 && picked.Count < Math.Min(wanted, candidates.Count); round++)
        {
            for (var i = 0; i < candidates.Count && picked.Count < Math.Min(wanted, candidates.Count); i++)
            {
                if (!taken[i] && VbRandom.OneIn(candidates[i].Chance) == 1)
                {
                    taken[i] = true;
                    picked.Add(candidates[i]);
                }
            }
        }

        return picked;
    }

    /// <summary>
    /// VB6 <c>OldSelectRandomContainerItem</c> (ContainerType 0): entries passing their 1-in-Chance roll form a pool;
    /// rare ones (Chance &gt; 20) are picked first, then common ones, Data1 rewards in total. (VB6 re-counted the rare
    /// entries without resetting the count, so it could pick already-emptied slots and hand out "item 0".)
    /// </summary>
    private List<ContainerEntry>? PickLegacy(ClientSession session, ItemDefinition container, int freeSlots)
    {
        var pool = container.Container.Skip(1)
            .Where(e => e.ItemNum > 0 && VbRandom.OneIn(e.Chance) == 1)
            .Select(e => new ContainerEntry { ItemNum = e.ItemNum, Value = e.Value, Chance = e.Chance })
            .ToList();

        if (pool.Count < container.Data1)
        {
            _packets.PlayerMsg(session, "Please report this to a GM: Container error.", ChatColor.BrightRed);
            return null;
        }

        var rewards = new List<ContainerEntry>();
        var slotsNeeded = 0;
        for (var i = 0; i < container.Data1 && pool.Count > 0; i++)
        {
            var rare = pool.Where(e => e.Chance > 20).ToList();
            var source = rare.Count > 0 ? rare : pool;
            var pick = source[VbRandom.Rand(0, source.Count - 1)];
            pool.Remove(pick);
            rewards.Add(pick);
            slotsNeeded += _inventory.IsStackable(pick.ItemNum) ? 1 : pick.Value;
        }

        if (freeSlots < slotsNeeded)
        {
            _packets.PlayerMsg(session, $"You have no free inventory slots! You'll need {slotsNeeded} free inventory slots!", ChatColor.BrightRed);
            return null;
        }

        return rewards;
    }

    // ---------------------------------------------------------------------------------------------
    // Name change
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// The slot noted for the rename holds a name change item. VB6 trusted the slot, which any Cast packet sets: a
    /// forged pair of packets renamed for free (an empty slot) or for any item.
    /// </summary>
    private bool HoldsNameChangeItem(ClientSession session)
    {
        if (!session.IsPlaying || session.TempInvSlot is < 1 or > GameConstants.MaxPlayerInventory)
        {
            return false;
        }

        var itemNum = session.Character!.Inventory[session.TempInvSlot].ItemNum;
        return _inventory.IsValidItem(itemNum) && _content.Items[itemNum].Type == (byte)ItemType.ChangeName;
    }

    private async Task HandleChangeNameAsync(ClientSession session, PacketReader reader)
    {
        var newName = reader.ReadString();
        if (!HoldsNameChangeItem(session) || newName.Length == 0)
        {
            return;
        }

        var trimmed = VbString.TrimToNull(newName);
        if (trimmed.Length is < 3 or > 12)
        {
            _packets.PlayerMsg(session, "Character name must be at least three characters in length and cannot exceed 12 characters!", ChatColor.BrightRed);
            return;
        }

        if (!AccountFeature.IsValidName(VbString.Trim(newName)))
        {
            _packets.PlayerMsg(session, "Invalid name. Only letters, numbers, spaces, and underscores are allowed in names.", ChatColor.BrightRed);
            return;
        }

        // Held from the check until it is in the list of names: a character made, or another rename, at this moment
        // can't get the same name (see CharacterNameHolds).
        if (!_nameHolds.TryHold(newName))
        {
            _packets.PlayerMsg(session, "Sorry, but that name is in use!", ChatColor.BrightRed);
            return;
        }

        Character c;
        string oldName;
        try
        {
            var taken = await _names.IsTakenAsync(newName) || _sessions.Playing.Any(s => string.Equals(s.Name, newName, StringComparison.OrdinalIgnoreCase));
            if (!_sessions.IsCurrent(session) || !HoldsNameChangeItem(session))
            {
                return; // gone, or the item was used or moved meanwhile
            }

            if (taken)
            {
                _packets.PlayerMsg(session, "Sorry, but that name is in use!", ChatColor.BrightRed);
                return;
            }

            c = session.Character!;
            _inventory.Take(session, c.Inventory[session.TempInvSlot].ItemNum, 1);
            session.TempInvSlot = 0;
            oldName = session.Name;
            if (oldName.Length > 0)
            {
                await _names.RemoveAsync(oldName);
            }

            await _names.AddAsync(newName);
        }
        finally
        {
            _nameHolds.Release(newName);
        }

        if (!_sessions.IsCurrent(session))
        {
            return;
        }

        c.Name = VbString.ToFixed(newName, GameConstants.AccountLength);
        _persistence.SaveAccount(session);
        _sessions.SendToMap(c.Map, _packets.PlayerData(session));
        _packets.PlayerMsg(session, $"Your new name is now {newName}!", ChatColor.Yellow);
        _logger.LogInformation("{Old} renamed to {New}", oldName, newName);
    }

    /// <summary>Using a pet or pet-stat item: (player, item number). Set by the pet service.</summary>
    public Action<ClientSession, int>? UsePetItem { get; set; }
}
