using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Protocol;
using Orake.Common.Text;
using Orake.GameServer.Content;
using Orake.GameServer.Networking;
using Orake.GameServer.World;

namespace Orake.GameServer.Features;

/// <summary>
/// Spell list and hotbar packets (VB6 HandleCast, HandleForgetSpell, HandleSwapSpellSlots, HandleHotbarChange,
/// HandleHotbarUse, HandleSpells, HandleRequestSpells, HandleCancelTransform).
/// </summary>
public sealed class SpellFeature : IGameFeature
{
    private readonly ClientSessions _sessions;
    private readonly GameContent _content;
    private readonly GamePackets _packets;
    private readonly SpellService _spells;
    private readonly ItemFeature _items;

    public SpellFeature(ClientSessions sessions, GameContent content, GamePackets packets, SpellService spells, ItemFeature items)
    {
        _sessions = sessions;
        _content = content;
        _packets = packets;
        _spells = spells;
        _items = items;
    }

    public void Register(ClientPacketRouter router)
    {
        router.Register(ClientPacket.Cast, HandleCast);
        router.Register(ClientPacket.ForgetSpell, HandleForgetSpell);
        router.Register(ClientPacket.SwapSpellSlots, HandleSwapSpellSlots);
        router.Register(ClientPacket.HotbarChange, HandleHotbarChange);
        router.Register(ClientPacket.HotbarUse, HandleHotbarUse);
        router.Register(ClientPacket.Spells, (session, _) =>
        {
            if (session.Character is not null)
            {
                _packets.PlayerSpells(session);
            }
        });
        router.Register(ClientPacket.RequestSpells, (session, _) => _packets.SpellDefinitions(session, forced: true));
        router.Register(ClientPacket.CancelTransform, HandleCancelTransform);
    }

    private static bool Busy(ClientSession s) => s.InTrade > 0 || s.InBank || s.InShop > 0;

    private void HandleCast(ClientSession session, PacketReader reader)
    {
        var slot = reader.ReadInt32();
        var invSlot = reader.ReadInt32();
        if (reader.HasFailed || session.Character is null)
        {
            return;
        }

        session.TempInvSlot = invSlot;
        if (slot is < 1 or > GameConstants.MaxPlayerSpells || session.InDeath || session.InSpec == 1)
        {
            return;
        }

        _spells.Buffer(session, slot);
    }

    private void HandleForgetSpell(ClientSession session, PacketReader reader)
    {
        var slot = reader.ReadInt32();
        if (reader.HasFailed || session.InDeath || session.Character is not { } c || slot is < 1 or > GameConstants.MaxPlayerSpells)
        {
            return;
        }

        if (session.SpellCooldowns[slot] > GameLoop.Now)
        {
            _packets.BattleMsg(session, "Cannot forget a spell which is cooling down!", ChatColor.BrightRed);
            return;
        }

        if (session.SpellBufferSpell == slot)
        {
            _packets.BattleMsg(session, "Cannot forget a spell which you are casting!", ChatColor.BrightRed);
            return;
        }

        c.Spells[slot] = 0;
        c.SpellUses[slot] = 0;
        _packets.PlayerSpells(session);
    }

    private void HandleSwapSpellSlots(ClientSession session, PacketReader reader)
    {
        if (Busy(session) || session.InDeath || session.Character is not { } c)
        {
            return;
        }

        if (session.SpellBufferSpell > 0)
        {
            _packets.BattleMsg(session, "You cannot swap spells whilst casting.", ChatColor.BrightRed);
            return;
        }

        var oldSlot = reader.ReadInt32();
        var newSlot = reader.ReadInt32();
        if (reader.HasFailed || oldSlot is < 1 or > GameConstants.MaxPlayerSpells || newSlot is < 1 or > GameConstants.MaxPlayerSpells)
        {
            return;
        }

        if (session.SpellCooldowns[oldSlot] > GameLoop.Now || session.SpellCooldowns[newSlot] > GameLoop.Now)
        {
            _packets.BattleMsg(session, "You cannot swap spells whilst they're cooling down.", ChatColor.BrightRed);
            return;
        }

        var spell = c.Spells[oldSlot];
        c.Spells[oldSlot] = c.Spells[newSlot];
        c.Spells[newSlot] = spell;
        var uses = c.SpellUses[oldSlot];
        c.SpellUses[oldSlot] = c.SpellUses[newSlot];
        c.SpellUses[newSlot] = uses;
        _packets.PlayerSpells(session);
    }

    private void HandleHotbarChange(ClientSession session, PacketReader reader)
    {
        if (Busy(session) || session.Character is not { } c)
        {
            return;
        }

        var type = reader.ReadInt32();
        var slot = reader.ReadInt32();
        var hotbarNum = reader.ReadInt32();
        if (reader.HasFailed || hotbarNum is < 1 or > GameConstants.MaxHotbar)
        {
            return;
        }

        var hotbar = c.Hotbar[hotbarNum];
        switch (type)
        {
            case 0:
                hotbar.Slot = 0;
                hotbar.SlotType = 0;
                break;
            case 1 when slot is >= 1 and <= GameConstants.MaxPlayerInventory && c.Inventory[slot].ItemNum is > 0 and var item
                && item < _content.Items.Length && VbString.TrimToNull(_content.Items[item].Name).Length > 0:
                hotbar.Slot = item;
                hotbar.SlotType = 1;
                break;
            case 2 when slot is >= 1 and <= GameConstants.MaxPlayerSpells && c.Spells[slot] is > 0 and var spell
                && spell < _content.Spells.Length && VbString.TrimToNull(_content.Spells[spell].Name).Length > 0:
                hotbar.Slot = spell;
                hotbar.SlotType = 2;
                break;
        }

        _packets.Hotbar(session);
    }

    private void HandleHotbarUse(ClientSession session, PacketReader reader)
    {
        var slot = reader.ReadInt32();
        if (reader.HasFailed || Busy(session) || session.Character is not { } c || slot is < 1 or > GameConstants.MaxHotbar)
        {
            return;
        }

        var hotbar = c.Hotbar[slot];
        switch (hotbar.SlotType)
        {
            case 1:
                for (var i = 1; i <= GameConstants.MaxPlayerInventory; i++)
                {
                    if (c.Inventory[i].ItemNum > 0 && c.Inventory[i].ItemNum == hotbar.Slot)
                    {
                        _items.UseItem(session, i);
                        return;
                    }
                }

                break;
            case 2:
                if (session.InSpec == 1)
                {
                    return;
                }

                for (var i = 1; i <= GameConstants.MaxPlayerSpells; i++)
                {
                    if (c.Spells[i] > 0 && c.Spells[i] == hotbar.Slot)
                    {
                        _spells.Buffer(session, i);
                        return;
                    }
                }

                break;
        }
    }

    private void HandleCancelTransform(ClientSession session, PacketReader reader)
    {
        if (session.Character is not { } c)
        {
            return;
        }

        c.Sprite = c.SpriteOld;
        session.Transformed = false;
        _sessions.SendToMap(c.Map, _packets.PlayerData(session));
    }
}
