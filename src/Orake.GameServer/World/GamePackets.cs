using Microsoft.Extensions.Options;
using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Persistence;
using Orake.Common.Protocol;
using Orake.Common.Text;
using Orake.GameServer.Content;
using Orake.GameServer.Networking;

namespace Orake.GameServer.World;

/// <summary>
/// Builders for packets sent to game clients (the VB6 <c>Send*</c> routines in modServerTCP). Byte layouts match
/// the VB6 server exactly; comments note where VB6 behaviour was changed.
/// </summary>
public sealed class GamePackets
{
    private readonly ClientSessions _sessions;
    private readonly GameContent _content;
    private readonly GameWorld _world;
    private readonly PlayerStats _stats;
    private readonly GameServerOptions _options;

    public GamePackets(ClientSessions sessions, GameContent content, GameWorld world, PlayerStats stats, IOptions<GameServerOptions> options)
    {
        _sessions = sessions;
        _content = content;
        _world = world;
        _stats = stats;
        _options = options.Value;
    }

    private static PacketWriter Packet(ServerPacket id, int capacity = 64) => PacketWriter.ForMessage(id, capacity);

    private static void To(ClientSession session, PacketWriter packet) => session.Connection.Send(packet);

    // ----- Messages -----

    public void PlayerMsg(ClientSession session, string message, ChatColor color)
    {
        var p = Packet(ServerPacket.PlayerMsg, message.Length + 12);
        p.WriteString(message);
        p.WriteInt32((int)color);
        To(session, p);
    }

    public void BattleMsg(ClientSession session, string message, ChatColor color)
    {
        var p = Packet(ServerPacket.BattleMsg, message.Length + 12);
        p.WriteString(message);
        p.WriteInt32((int)color);
        To(session, p);
    }

    public void GlobalMsg(string message, ChatColor color)
    {
        var p = Packet(ServerPacket.GlobalMsg, message.Length + 12);
        p.WriteString(message);
        p.WriteInt32((int)color);
        _sessions.SendToAll(p);
    }

    public void MapMsg(int map, string message, ChatColor color)
    {
        var p = Packet(ServerPacket.MapMsg, message.Length + 12);
        p.WriteString(message);
        p.WriteInt32((int)color);
        _sessions.SendToMap(map, p);
    }

    /// <summary>Chat from a player; channel 1 = map, 2 = global (VB6 <c>SayMsg_Map</c>/<c>SayMsg_Global</c>).</summary>
    public void SayMsg(ClientSession speaker, string message, bool global)
    {
        var p = Packet(ServerPacket.SayMsg, 15 + speaker.Name.Length + message.Length);
        p.WriteString(speaker.Name);
        p.WriteByte(speaker.Access);
        p.WriteByte(speaker.Account!.IsMember);
        p.WriteString(message);
        p.WriteByte(global ? (byte)2 : (byte)1);
        if (global)
        {
            _sessions.SendToAll(p);
        }
        else
        {
            _sessions.SendToMap(speaker.Map, p);
        }
    }

    public void ChatBubble(int map, int target, TargetType targetType, string message, ChatColor color)
    {
        var p = Packet(ServerPacket.ChatBubble, message.Length + 20);
        p.WriteInt32(target);
        p.WriteInt32((int)targetType);
        p.WriteString(message);
        p.WriteInt32((int)color);
        _sessions.SendToMap(map, p);
    }

    public void ActionMsg(int map, string message, ChatColor color, ActionMessageType type, int x, int y, ClientSession? onlyTo = null)
    {
        var p = Packet(ServerPacket.ActionMsg, message.Length + 24);
        p.WriteString(message);
        p.WriteInt32((int)color);
        p.WriteInt32((int)type);
        p.WriteInt32(x);
        p.WriteInt32(y);
        if (onlyTo is not null)
        {
            To(onlyTo, p);
        }
        else
        {
            _sessions.SendToMap(map, p);
        }
    }

    // ----- Login and character screen -----

    public void LoginOk(ClientSession session)
    {
        var p = Packet(ServerPacket.LoginOk, 12);
        p.WriteInt32(session.Slot);
        p.WriteInt32(_sessions.HighIndex);
        To(session, p);
    }

    /// <summary>All classes (SClassesData), or only starting classes for character creation (SNewCharClasses).</summary>
    public void Classes(ClientSession session, bool newCharacterOnly)
    {
        var p = Packet(newCharacterOnly ? ServerPacket.NewCharClasses : ServerPacket.ClassesData, 1024);
        for (var i = 1; i <= GameConstants.MaxClasses; i++)
        {
            var playerClass = _content.Classes[i];
            if (newCharacterOnly && playerClass.Next != 0)
            {
                continue;
            }

            p.WriteString(VbString.Trim(playerClass.Name));
            p.WriteInt32(PlayerStats.ClassMaxVital(playerClass, Common.Game.Vital.Hp));
            p.WriteInt32(PlayerStats.ClassMaxVital(playerClass, Common.Game.Vital.Mp));
            WriteSprites(p, playerClass.MaleSprites);
            WriteSprites(p, playerClass.FemaleSprites);
            for (var s = 1; s <= GameConstants.StatCount; s++)
            {
                p.WriteInt32(playerClass.Stats[s]);
            }
        }

        To(session, p);

        // VB6 sends the upper bound (count - 1) followed by every element.
        static void WriteSprites(PacketWriter p, int[] sprites)
        {
            p.WriteInt32(sprites.Length - 1);
            foreach (var sprite in sprites)
            {
                p.WriteInt32(sprite);
            }
        }
    }

    public void CharacterList(ClientSession session)
    {
        var p = Packet(ServerPacket.CharData, 128);
        for (var i = 1; i <= GameConstants.MaxPlayerCharacters; i++)
        {
            var c = session.Account!.Characters[i];
            p.WriteString(c.Name);
            p.WriteInt32(c.Level);
            p.WriteInt32(c.Class);
            p.WriteInt32(c.Sex);
            p.WriteInt32(c.Sprite);
        }

        To(session, p);
    }

    public void MenuWornEquipment(ClientSession session)
    {
        var p = Packet(ServerPacket.MenuWornEquipment, 184);
        for (var c = 1; c <= GameConstants.MaxPlayerCharacters; c++)
        {
            for (var slot = 1; slot <= GameConstants.EquipmentCount; slot++)
            {
                p.WriteInt32(session.Account!.Characters[c].Equipment[slot]);
            }
        }

        To(session, p);
    }

    public void InGame(ClientSession session)
    {
        var p = Packet(ServerPacket.InGame, 13);
        p.WriteByte(_options.PvP ? (byte)1 : (byte)0);
        p.WriteInt32(_world.Bless1Seconds);
        p.WriteInt32(_world.Bless2Seconds);
        To(session, p);
    }

    public void News(ClientSession session)
    {
        var p = Packet(ServerPacket.SendNews, 8);
        p.WriteString(string.Empty);
        To(session, p);
    }

    // ----- Content (cached by the client per revision) -----

    public void UpdatePlayerRevision(ClientSession session)
    {
        var p = Packet(ServerPacket.UpdatePlayerRevision, 24);
        for (var i = 1; i <= 9; i++)
        {
            p.WriteInt16(_world.DataRevisions[i]);
        }

        To(session, p);
    }

    private bool ClientHasCurrent(ClientSession session, DataRevision kind) =>
        session.ClientRevisions[(int)kind] == _world.DataRevisions[(int)kind];

    /// <summary>
    /// Sends every defined entry unless the client already has this revision. (VB6 checked the NPC revision
    /// before sending items, so changed items only reached clients when NPCs changed too.)
    /// </summary>
    public void AllContent(ClientSession session, bool forced = false)
    {
        SendRecords(session, DataRevision.Item, ServerPacket.UpdateItem, _content.Items, i => i.Name, forced);
        SendRecords(session, DataRevision.Animation, ServerPacket.UpdateAnimation, _content.Animations, a => a.Name, forced);
        SendRecords(session, DataRevision.Npc, ServerPacket.UpdateNpc, _content.Npcs, n => n.Name, forced);
        SendRecords(session, DataRevision.Shop, ServerPacket.UpdateShop, _content.Shops, s => s.Name, forced);
        SendRecords(session, DataRevision.Spell, ServerPacket.UpdateSpell, _content.Spells, s => s.Name, forced);
        SendRecords(session, DataRevision.Resource, ServerPacket.UpdateResource, _content.Resources, r => r.Name, forced);
    }

    public void ItemDefinitions(ClientSession session, bool forced) => SendRecords(session, DataRevision.Item, ServerPacket.UpdateItem, _content.Items, i => i.Name, forced);

    public void AnimationDefinitions(ClientSession session, bool forced) => SendRecords(session, DataRevision.Animation, ServerPacket.UpdateAnimation, _content.Animations, a => a.Name, forced);

    public void NpcDefinitions(ClientSession session, bool forced) => SendRecords(session, DataRevision.Npc, ServerPacket.UpdateNpc, _content.Npcs, n => n.Name, forced);

    public void ShopDefinitions(ClientSession session, bool forced) => SendRecords(session, DataRevision.Shop, ServerPacket.UpdateShop, _content.Shops, s => s.Name, forced);

    public void SpellDefinitions(ClientSession session, bool forced) => SendRecords(session, DataRevision.Spell, ServerPacket.UpdateSpell, _content.Spells, s => s.Name, forced);

    public void ResourceDefinitions(ClientSession session, bool forced) => SendRecords(session, DataRevision.Resource, ServerPacket.UpdateResource, _content.Resources, r => r.Name, forced);

    public void QuestsRecipesPets(ClientSession session, bool forced = false)
    {
        SendRecords(session, DataRevision.Quest, ServerPacket.UpdateQuest, _content.Quests, q => q.Name, forced);

        if (forced || !ClientHasCurrent(session, DataRevision.Recipe))
        {
            for (var i = 1; i < _content.Recipes.Length; i++)
            {
                if (VbString.TrimToNull(_content.Recipes[i].Name).Length > 0)
                {
                    Recipe(session, i);
                }
            }
        }

        SendRecords(session, DataRevision.Pet, ServerPacket.UpdatePet, _content.Pets, p => p.Name, forced);
    }

    /// <summary>A content record as its raw VB6 in-memory bytes (VB6 <c>CopyMemory ... LenB(record)</c>).</summary>
    public static PacketWriter RecordPacket(ServerPacket id, int index, IVb6Record record)
    {
        var data = Vb6MemoryWriter.Write(record);
        var p = Packet(id, data.Length + 9);
        p.WriteInt32(index);
        p.WriteBytes(data);
        return p;
    }

    private void SendRecords<T>(ClientSession session, DataRevision kind, ServerPacket id, T[] records, Func<T, string> name, bool forced)
        where T : IVb6Record
    {
        if (!forced && ClientHasCurrent(session, kind))
        {
            return;
        }

        for (var i = 1; i < records.Length; i++)
        {
            if (VbString.TrimToNull(name(records[i])).Length > 0)
            {
                To(session, RecordPacket(id, i, records[i]));
            }
        }
    }

    public void Recipe(ClientSession session, int index)
    {
        var r = _content.Recipes[index];
        var p = Packet(ServerPacket.UpdateRecipe, r.Name.Length + 49);
        p.WriteInt32(index);
        p.WriteString(r.Name);
        p.WriteInt32(r.Type);
        p.WriteInt32(r.ItemId);
        p.WriteInt32(r.ItemCount);
        p.WriteByte(r.TileRecipe);
        p.WriteInt32(r.SecondItem);
        p.WriteInt32(r.ResultItem);
        p.WriteInt32(r.ResultCount);
        p.WriteInt32(r.ToolRequired);
        p.WriteInt32(r.Exp);
        p.WriteInt32(r.LevelReq);
        To(session, p);
    }

    public void EventData(ClientSession session, int index) => To(session, EventDataPacket(index, _content.Events[index]));

    /// <summary>
    /// Whether an event is the same as a blank one, which a client that took <see cref="ServerPacket.EventStates"/>
    /// already has. A name of spaces counts as blank (unused events in the VB6 data have one).
    /// </summary>
    public bool IsEmptyEvent(int index)
    {
        var e = _content.Events[index];
        if (VbString.TrimToNull(e.Name).Length > 0)
        {
            return false;
        }

        var blank = new EventDefinition { Name = e.Name };
        return EventDataPacket(index, e).WrittenSpan.SequenceEqual(EventDataPacket(index, blank).WrittenSpan);
    }

    /// <summary>The character's map keys and event graphics that aren't 0, after which the client forgets its events.</summary>
    public void EventStates(ClientSession session)
    {
        var c = session.Character!;
        var count = 0;
        for (var e = 1; e <= GameConstants.MaxEvents; e++)
        {
            if (c.EventOpen[e] != 0 || c.EventGraphic[e] != 0)
            {
                count++;
            }
        }

        var p = Packet(ServerPacket.EventStates, 8 + count * 4);
        p.WriteInt32(count);
        for (var e = 1; e <= GameConstants.MaxEvents; e++)
        {
            if (c.EventOpen[e] != 0 || c.EventGraphic[e] != 0)
            {
                p.WriteInt16((short)e);
                p.WriteByte(c.EventOpen[e]);
                p.WriteByte(c.EventGraphic[e]);
            }
        }

        To(session, p);
    }

    private static PacketWriter EventDataPacket(int index, EventDefinition e)
    {
        var p = Packet(ServerPacket.EventData, 256);
        p.WriteInt32(index);
        p.WriteString(e.Name);
        p.WriteByte(e.CheckSwitch);
        p.WriteByte(e.CheckVariable);
        p.WriteByte(e.CheckHasItem);
        p.WriteInt32(e.SwitchIndex);
        p.WriteByte(e.SwitchCompare);
        p.WriteInt32(e.VariableIndex);
        p.WriteByte(e.VariableCompare);
        p.WriteInt32(e.VariableCondition);
        p.WriteInt32(e.HasItemIndex);

        var count = Math.Max(e.SubEvents.Length - 1, 0);
        p.WriteInt32(count);
        for (var i = 1; i <= count; i++)
        {
            var sub = e.SubEvents[i];
            p.WriteInt32(sub.Type);
            var textCount = Math.Max(sub.Text.Length - 1, 0);
            p.WriteInt32(textCount);
            for (var t = 1; t <= textCount; t++)
            {
                p.WriteString(sub.Text[t]);
            }

            var dataCount = Math.Max(sub.Data.Length - 1, 0);
            p.WriteInt32(dataCount);
            for (var d = 1; d <= dataCount; d++)
            {
                p.WriteInt32(sub.Data[d]);
            }
        }

        p.WriteByte(e.Trigger);
        p.WriteByte(e.WalkThrough);
        p.WriteByte(e.Animated);
        for (var g = 0; g <= 2; g++)
        {
            p.WriteInt32(e.Graphic[g]);
        }

        return p;
    }

    public void MapKey(ClientSession session, byte value, int eventNum) => EventFlag(session, ServerPacket.MapKey, value, eventNum);

    public void EventGraphic(ClientSession session, byte value, int eventNum) => EventFlag(session, ServerPacket.EventGraphic, value, eventNum);

    private static void EventFlag(ClientSession session, ServerPacket id, byte value, int eventNum)
    {
        var p = Packet(id, 9);
        p.WriteByte(value);
        p.WriteInt32(eventNum);
        To(session, p);
    }

    // ----- Player state -----

    public void Inventory(ClientSession session)
    {
        var c = session.Character!;
        var p = Packet(ServerPacket.PlayerInv, 4096);
        for (var i = 1; i <= GameConstants.MaxPlayerInventory; i++)
        {
            var rand = c.RandomInventory[i];
            p.WriteInt32(c.Inventory[i].ItemNum);
            p.WriteInt32(c.Inventory[i].Value);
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

        To(session, p);
    }

    public void InventoryUpdate(ClientSession session, int slot)
    {
        var c = session.Character!;
        var rand = c.RandomInventory[slot];
        var p = Packet(ServerPacket.PlayerInvUpdate, 128);
        p.WriteInt32(slot);
        p.WriteInt32(c.Inventory[slot].ItemNum);
        p.WriteInt32(c.Inventory[slot].Value);
        p.WriteString(rand.Prefix);
        p.WriteString(rand.Suffix);
        p.WriteInt32(rand.Rarity);
        for (var s = 1; s <= GameConstants.StatCount; s++)
        {
            p.WriteInt32(rand.Stats[s]);
        }

        p.WriteInt32(rand.Damage);
        p.WriteInt32(rand.Speed);
        To(session, p);
    }

    /// <summary>A sound for one player (VB6 <c>SendPlayerSound</c>); entity type: 1 animation, 2 item, 3 NPC, 4 resource, 5 spell.</summary>
    public void Sound(ClientSession session, int x, int y, int entityType, int entityNum)
    {
        var p = Packet(ServerPacket.Sound, 20);
        p.WriteInt32(x);
        p.WriteInt32(y);
        p.WriteInt32(entityType);
        p.WriteInt32(entityNum);
        To(session, p);
    }

    public void Animation(int map, int animation, int x, int y, TargetType lockType = TargetType.None, int lockIndex = 0, ClientSession? onlyTo = null)
    {
        var p = Packet(ServerPacket.Animation, 21);
        p.WriteInt32(animation);
        p.WriteInt32(x);
        p.WriteInt32(y);
        p.WriteByte((byte)lockType);
        p.WriteInt32(lockIndex);
        if (onlyTo is not null)
        {
            To(onlyTo, p);
        }
        else
        {
            _sessions.SendToMap(map, p);
        }
    }

    /// <summary>A buff slot (VB6 <c>SendBuffs</c>). VB6 skips type 0, so expiries are not sent to the client either.</summary>
    public void Buff(ClientSession session, int slot, BuffType type, int duration, int amount, int itemNum = 0, int spellNum = 0)
    {
        if (slot is < 1 or > GameConstants.MaxBuffs || type is <= BuffType.None or > BuffType.SubMDef)
        {
            return;
        }

        var p = Packet(ServerPacket.ApplyBuff, 28);
        p.WriteInt32(slot);
        p.WriteInt32((int)type);
        p.WriteInt32(duration);
        p.WriteInt32(amount);
        p.WriteInt32(itemNum);
        p.WriteInt32(spellNum);
        To(session, p);
    }

    public void WorldBless(ClientSession? to = null)
    {
        var p = Packet(ServerPacket.WorldBless, 12);
        p.WriteInt32(_world.Bless1Seconds);
        p.WriteInt32(_world.Bless2Seconds);
        if (to is not null)
        {
            To(to, p);
        }
        else
        {
            _sessions.SendToAll(p);
        }
    }

    public static void AskChangeName(ClientSession session) => To(session, Packet(ServerPacket.AskChangeName, 4));

    public void LogoutTimer(ClientSession session)
    {
        var p = Packet(ServerPacket.PlayerLogOutTimer, 12);
        p.WriteInt32(session.Slot);
        p.WriteInt32(session.Character!.TenSecondLogoutTimer);
        To(session, p);
    }

    public void WornEquipment(ClientSession session)
    {
        var c = session.Character!;
        var p = Packet(ServerPacket.PlayerWornEq, 2048);
        for (var slot = 1; slot <= GameConstants.EquipmentCount; slot++)
        {
            p.WriteInt32(c.Equipment[slot]);
        }

        // Note the different field order from the inventory packet.
        for (var slot = 1; slot <= GameConstants.EquipmentCount; slot++)
        {
            var rand = c.RandomEquipment[slot];
            p.WriteString(rand.Prefix);
            p.WriteString(rand.Suffix);
            p.WriteInt32(rand.Damage);
            p.WriteInt32(rand.Speed);
            p.WriteInt32(rand.Rarity);
            for (var s = 1; s <= GameConstants.StatCount; s++)
            {
                p.WriteInt32(rand.Stats[s]);
            }
        }

        To(session, p);
    }

    private PacketWriter MapEquipmentPacket(ClientSession player)
    {
        var p = Packet(ServerPacket.MapWornEq, 68);
        p.WriteInt32(player.Slot);
        for (var slot = 1; slot <= GameConstants.EquipmentCount; slot++)
        {
            p.WriteInt32(player.Character!.Equipment[slot]);
        }

        return p;
    }

    /// <summary>A player's visible equipment to everyone on their map.</summary>
    public void MapEquipment(ClientSession player) => _sessions.SendToMap(player.Map, MapEquipmentPacket(player));

    public void MapEquipmentTo(ClientSession player, ClientSession to) => To(to, MapEquipmentPacket(player));

    public void PlayerSpells(ClientSession session)
    {
        var c = session.Character!;
        var p = Packet(ServerPacket.Spells, 4 + (GameConstants.MaxPlayerSpells * 8));
        for (var i = 1; i <= GameConstants.MaxPlayerSpells; i++)
        {
            p.WriteInt32(c.Spells[i]);
            p.WriteInt32(c.SpellUses[i]);
        }

        To(session, p);
    }

    public void Hotbar(ClientSession session)
    {
        var c = session.Character!;
        var p = Packet(ServerPacket.Hotbar, 64);
        for (var i = 1; i <= GameConstants.MaxHotbar; i++)
        {
            p.WriteInt32(c.Hotbar[i].Slot);
            p.WriteByte(c.Hotbar[i].SlotType);
        }

        To(session, p);
    }

    /// <summary>
    /// The clock for one player on login (VB6 <c>SendClientTimeTo</c>). VB6 wrote second before minute here, but the
    /// client reads hours, minutes, seconds (as <see cref="ClientTimeToAll"/> sends them), so a new player's clock
    /// started with minutes and seconds swapped; the order is fixed. The deathmatch time is still left out.
    /// </summary>
    public void ClientTime(ClientSession session)
    {
        var p = Packet(ServerPacket.ClientTime, 8);
        p.WriteByte(_world.Hour);
        p.WriteByte(_world.Minute);
        p.WriteByte(_world.Second);
        p.WriteByte(_world.SecondsPerSecond);
        To(session, p);
    }

    /// <summary>
    /// The clock for everyone (VB6 <c>SendClientTime</c>), with the deathmatch seconds left.
    /// </summary>
    public void ClientTimeToAll(int matchSecondsLeft = 0)
    {
        var p = Packet(ServerPacket.ClientTime, 12);
        p.WriteByte(_world.Hour);
        p.WriteByte(_world.Minute);
        p.WriteByte(_world.Second);
        p.WriteByte(_world.SecondsPerSecond);
        p.WriteInt32(matchSecondsLeft);
        _sessions.SendToAll(p);
    }

    public void Threshold(ClientSession session)
    {
        var p = Packet(ServerPacket.Threshold, 5);
        p.WriteByte(session.Character!.Threshold);
        To(session, p);
    }

    public void MarketData(ClientSession session)
    {
        var p = Packet(ServerPacket.MarketData, 24 * 1024);
        var listings = _world.Market.Listings;
        for (var i = 1; i <= GameConstants.MaxMarketData; i++)
        {
            var listing = i < listings.Length ? listings[i] : new MarketListing();
            p.WriteByte(listing.Status);
            p.WriteInt32(listing.ItemNum);
            p.WriteInt32(listing.ItemAmount);
            p.WriteInt32(listing.Price);
            p.WriteString(VbString.Trim(listing.SellerName));
            p.WriteByte(listing.MarketSlot);
        }

        To(session, p);
    }

    /// <summary>A player's HP or MP, to everyone in game (VB6 sends vitals to all players).</summary>
    public void Vital(ClientSession player, Vital vital)
    {
        var p = Packet(vital == Common.Game.Vital.Hp ? ServerPacket.PlayerHp : ServerPacket.PlayerMp, 16);
        p.WriteInt32(player.Slot);
        p.WriteInt32(_stats.MaxVital(player, vital));
        p.WriteInt32(player.Character!.Vitals[(int)vital]);
        _sessions.SendToAll(p);
    }

    public void Experience(ClientSession session)
    {
        var c = session.Character!;
        var p = Packet(ServerPacket.PlayerEXP, 4 + (GameConstants.StatCount * 8));
        for (var s = 1; s <= GameConstants.StatCount; s++)
        {
            p.WriteInt32(c.StatExp[s]);
            p.WriteInt32(c.StatToNextLevel[s]);
        }

        To(session, p);
    }

    public void Stats(ClientSession session)
    {
        var p = Packet(ServerPacket.PlayerStats, 40 + (GameConstants.StatCount * 8));
        for (var s = 1; s <= GameConstants.StatCount; s++)
        {
            p.WriteInt32(_stats.Stat(session, (Stat)s, bonusOnly: true));
            p.WriteInt32(PlayerStats.RawStat(session, (Stat)s));
        }

        p.WriteInt32(_stats.Damage(session, Common.Game.Stat.Attack));
        p.WriteInt32(_stats.Damage(session, Common.Game.Stat.Archery));
        p.WriteInt32(_stats.PDef(session));
        p.WriteInt32(_stats.MDef(session));
        p.WriteInt32(_stats.RDef(session));
        p.WriteInt32(_stats.Block(session));
        p.WriteInt32(_stats.Crit(session));
        p.WriteInt32(_stats.Dodge(session));
        p.WriteInt32(_stats.Parry(session));
        To(session, p);
    }

    /// <summary>
    /// VB6 sends only the first 9 blocked names (it looped to MAX_DATA_REVISION by mistake). The client expects
    /// exactly 9, so the count is kept.
    /// </summary>
    public void PlayerBlock(ClientSession session)
    {
        var p = Packet(ServerPacket.PlayerBlock, 256);
        for (var i = 1; i <= 9; i++)
        {
            p.WriteString(session.Account!.BlockedPlayers[i]);
        }

        To(session, p);
    }

    public void Target(ClientSession session)
    {
        var p = Packet(ServerPacket.Target, 12);
        p.WriteInt32(session.Target);
        p.WriteInt32((int)session.TargetType);
        To(session, p);
    }

    public void SpecBar(ClientSession session)
    {
        var p = Packet(ServerPacket.SpecBar, 6);
        p.WriteByte(session.Character!.Spec);
        p.WriteByte(session.InSpec);
        To(session, p);
    }

    public void Flags(ClientSession player, int flag)
    {
        var p = Packet(ServerPacket.Flags, 12);
        p.WriteInt32(player.Slot);
        p.WriteInt32(flag);
        _sessions.SendToMap(player.Map, p);
    }

    public void CtfTeam(ClientSession player, byte team)
    {
        var p = Packet(ServerPacket.CtfTeam, 9);
        p.WriteInt32(player.Slot);
        p.WriteByte(team);
        _sessions.SendToAll(p);
    }

    public void CtfScore(ClientSession player, int redPoints, int bluePoints)
    {
        var p = Packet(ServerPacket.CTFScore, 16);
        p.WriteInt32(redPoints);
        p.WriteInt32(bluePoints);
        p.WriteInt32(player.InDeathMatch ? -1 : 0); // VB6 Boolean written as a Long
        _sessions.SendToMap(player.Map, p);
    }

    /// <summary>VB6 <c>UpdateFriendList</c>: each friend with the server they are on.</summary>
    public void FriendsList(ClientSession session, Func<string, int> findCharacterServer)
    {
        var c = session.Character!;
        var p = Packet(ServerPacket.FriendsList, 256);
        p.WriteInt32(c.AmountOfFriends);
        if (c.AmountOfFriends != 0)
        {
            for (var i = 1; i <= GameConstants.MaxPlayerFriends; i++)
            {
                var friend = VbString.TrimToNull(c.Friends[i]);
                if (friend.Length == 0)
                {
                    continue;
                }

                var server = findCharacterServer(friend);
                var label = server switch
                {
                    1 => " [PvE 1]",
                    2 => " [PvP 1]",
                    3 => " [PvE 2]",
                    4 => " [Dev 1]",
                    _ => null,
                };

                p.WriteByte(label is null ? (byte)0 : (byte)server);
                p.WriteString(label is null ? string.Empty : friend + label);
            }
        }

        To(session, p);
    }

    // ----- Players on maps -----

    /// <summary>A player's appearance and state (VB6 <c>PlayerData</c>).</summary>
    public PacketWriter PlayerData(ClientSession player)
    {
        var c = player.Character!;
        var p = Packet(ServerPacket.PlayerData, 256);
        p.WriteInt32(player.Slot);
        p.WriteString(player.Name);
        p.WriteByte((byte)PlayerStats.TotalLevel(player));
        p.WriteInt32(c.Sprite);
        p.WriteInt32(c.Map);
        p.WriteByte(c.X);
        p.WriteByte(c.Y);
        p.WriteByte(c.Dir);
        p.WriteByte(player.Access);
        p.WriteByte(c.PK);
        p.WriteInt32(c.Class);
        p.WriteInt32(c.TenSecondLogoutTimer);
        p.WriteInt32(c.KillCount);
        p.WriteInt32(c.ItemLeft);
        p.WriteInt32(c.ItemRight);
        for (var s = 1; s <= GameConstants.StatCount; s++)
        {
            p.WriteInt32(_stats.Stat(player, (Stat)s, bonusOnly: true));
            p.WriteInt32(PlayerStats.RawStat(player, (Stat)s));
        }

        // VB6 wrote nothing at all when a guild member's guild wasn't loaded, which corrupted the rest of the
        // packet; here "no guild" is sent instead.
        if (c.GuildFileId > 0 && player.Guild is { } guild)
        {
            p.WriteByte(1);
            p.WriteString(guild.Name);
            p.WriteString(guild.Tag);
            p.WriteInt32(guild.Color);
        }
        else
        {
            p.WriteByte(0);
        }

        p.WriteByte(player.DeathMatchTeamChoice);
        p.WriteByte(player.Account!.IsMember);
        p.WriteByte(c.Spec);

        if (c.Pet.Alive)
        {
            var pet = c.Pet;
            p.WriteByte(1);
            p.WriteString(pet.Name);
            p.WriteInt32(pet.Sprite);
            p.WriteInt32(pet.Health);
            p.WriteInt32(pet.Mana);
            p.WriteInt32(pet.Level);
            for (var s = 1; s <= GameConstants.StatCount; s++)
            {
                p.WriteByte((byte)Math.Clamp(pet.Stats[s], 0, 255));
            }

            for (var s = 1; s <= GameConstants.MaxPetSpells; s++)
            {
                p.WriteInt32(pet.Spells[s]);
            }

            p.WriteByte((byte)pet.X);
            p.WriteByte((byte)pet.Y);
            p.WriteByte((byte)pet.Dir);
            p.WriteInt32(pet.MaxHp);
            p.WriteInt32(pet.MaxMp);
            p.WriteInt32(pet.AttackBehaviour);
        }
        else
        {
            p.WriteByte(0);
        }

        // VB6 passed the Boolean straight to WriteByte, which overflows (runtime error) when True.
        p.WriteByte(player.Invisible ? (byte)1 : (byte)0);
        p.WriteByte(player.Account.IsFrozen);
        p.WriteByte(player.Transformed ? (byte)1 : (byte)0);
        return p;
    }

    /// <summary>Tells everyone else a player left (an empty SPlayerData).</summary>
    public void LeftGame(ClientSession player)
    {
        var p = Packet(ServerPacket.PlayerData, 28);
        p.WriteInt32(player.Slot);
        p.WriteString(string.Empty);
        p.WriteByte(0);
        p.WriteInt32(0);
        p.WriteInt32(0);
        for (var i = 0; i < 5; i++)
        {
            p.WriteByte(0);
        }

        _sessions.SendToAllBut(player, p);
    }

    public void PlayerXY(ClientSession session)
    {
        var c = session.Character!;
        var p = Packet(ServerPacket.PlayerXY, 7);
        p.WriteByte(c.X);
        p.WriteByte(c.Y);
        p.WriteByte(c.Dir);
        To(session, p);
    }

    public void PlayerXYToMap(ClientSession player)
    {
        var c = player.Character!;
        var p = Packet(ServerPacket.PlayerXYMap, 11);
        p.WriteInt32(player.Slot);
        p.WriteByte(c.X);
        p.WriteByte(c.Y);
        p.WriteByte(c.Dir);
        _sessions.SendToMap(c.Map, p);
    }

    public void PlayerMove(ClientSession player, MovementType movement, bool sendToSelf)
    {
        var c = player.Character!;
        var p = Packet(ServerPacket.PlayerMove, 12);
        p.WriteInt32(player.Slot);
        p.WriteByte(c.X);
        p.WriteByte(c.Y);
        p.WriteByte(c.Dir);
        p.WriteByte((byte)movement);
        if (sendToSelf)
        {
            _sessions.SendToMap(c.Map, p);
        }
        else
        {
            _sessions.SendToMapBut(player, c.Map, p);
        }
    }

    public void PlayerDir(ClientSession player)
    {
        var p = Packet(ServerPacket.PlayerDir, 9);
        p.WriteInt32(player.Slot);
        p.WriteByte(player.Character!.Dir);
        _sessions.SendToMapBut(player, player.Map, p);
    }

    public void LeaveMap(ClientSession player, int map)
    {
        var p = Packet(ServerPacket.Left, 8);
        p.WriteInt32(player.Slot);
        _sessions.SendToMapBut(player, map, p);
    }

    /// <summary>Whether a player is lying dead (VB6 <c>SendPlayerDead</c>).</summary>
    public PacketWriter PlayerDead(ClientSession player)
    {
        var p = Packet(ServerPacket.PlayerDead, 9);
        p.WriteInt32(player.Slot);
        p.WriteByte(player.InDeath ? (byte)1 : (byte)0);
        return p;
    }

    // ----- Maps -----

    public void CheckForMap(ClientSession session, int map, int originalMap)
    {
        var p = Packet(ServerPacket.CheckForMap, 16);
        p.WriteInt32(originalMap);
        p.WriteInt32(map);
        p.WriteInt32(_content.Maps[map].Revision);
        To(session, p);
    }

    public void MapData(ClientSession session, int map)
    {
        var cache = _world.MapCache(map);
        var p = Packet(ServerPacket.MapData, cache.Length + 4);
        p.WriteBytes(cache);
        To(session, p);
    }

    /// <summary>
    /// The map's resource nodes. VB6 sends entries 0..count (count + 1 entries, the first unused) and sent the same
    /// packet count + 1 times; once is enough.
    /// </summary>
    public void ResourceCache(ClientSession session) => To(session, ResourceCachePacket(session.Map));

    /// <summary>Sends the resource nodes to everyone on the map (VB6 <c>SendResourceCacheToMap</c>).</summary>
    public void ResourceCacheToMap(int map) => _sessions.SendToMap(map, ResourceCachePacket(map));

    private PacketWriter ResourceCachePacket(int map)
    {
        var resources = _world.Resources[map];
        var count = resources.Length - 1;
        var p = Packet(ServerPacket.ResourceCache, 8 + (resources.Length * 9));
        p.WriteInt32(count);
        if (count > 0)
        {
            foreach (var node in resources)
            {
                p.WriteByte(node.State);
                p.WriteInt32(node.X);
                p.WriteInt32(node.Y);
            }
        }

        return p;
    }

    public static void MapDone(ClientSession session) => To(session, Packet(ServerPacket.MapDone, 4));

    public static void Ping(ClientSession session) => To(session, Packet(ServerPacket.SendPing, 4));
}
