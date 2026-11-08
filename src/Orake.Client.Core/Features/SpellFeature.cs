using Orake.Client.Core.State;
using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Protocol;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.Core.Features;

/// <summary>Spell definitions, our spell book, casting, cooldowns and the hotbar.</summary>
public sealed class SpellFeature(GameClient client) : ClientFeature(client)
{
    /// <summary>Hotbar slot type for an item (VB6 <c>Hotbar().sType</c>).</summary>
    public const byte HotbarItem = 1;

    /// <summary>Hotbar slot type for a spell.</summary>
    public const byte HotbarSpell = 2;

    /// <summary>A client-side refusal VB6 showed with <c>CreateBattleMsg</c> (e.g. "Spell has not cooled down yet!").</summary>
    public event Action<string>? Notice;

    /// <summary>An alchemy spell was cast: open the inventory so the player picks the item (VB6 <c>IsPickingAlch</c>).</summary>
    public event Action? PickAlchemyItem;

    private CombatState Combat => State.Combat;

    public override void Register()
    {
        ContentRecords.LoadCached(Client, DataRevision.Spell, State.Spells);

        Handle(ServerPacket.UpdateSpell, HandleUpdateSpell);
        Handle(ServerPacket.Spells, HandleSpells);
        Handle(ServerPacket.Cooldown, HandleCooldown);
        Handle(ServerPacket.ClearSpellBuffer, _ =>
        {
            Combat.SpellBuffer = 0;
            Combat.SpellBufferTimer = 0;
        });
        Handle(ServerPacket.Hotbar, HandleHotbar);
    }

    /// <summary>
    /// The timers VB6 checked every 25 ms in its game loop: ends finished cooldowns (<c>SpellCD</c>) and the cast lock
    /// (<c>SpellBuffer</c>). A front end calls this every frame.
    /// </summary>
    public void Update(long? now = null)
    {
        var tick = now ?? Environment.TickCount64;
        for (var slot = 1; slot <= MaxPlayerSpells; slot++)
        {
            var started = Combat.SpellCooldownStarted[slot];
            if (started > 0 && SpellOf(slot) is { } spell && started + (spell.CooldownTime * 1000L) < tick)
            {
                Combat.SpellCooldownStarted[slot] = 0;
            }
        }

        if (Combat.SpellBuffer > 0 && SpellOf(Combat.SpellBuffer) is { } casting
            && Combat.SpellBufferTimer + (casting.CastTime * 1000L) < tick)
        {
            Combat.SpellBuffer = 0;
            Combat.SpellBufferTimer = 0;
        }
    }

    /// <summary>The definition of the spell in a spell book slot, or null.</summary>
    public SpellDefinition? SpellOf(int slot) =>
        slot is >= 1 and <= MaxPlayerSpells && Combat.PlayerSpells[slot].Spell is >= 1 and <= MaxSpells and var n
            ? State.Spells[n]
            : null;

    // ---- Senders ----

    /// <summary>VB6 <c>CCast</c>: cast the spell in a slot; <paramref name="inventorySlot"/> is the item for alchemy.</summary>
    public void SendCast(int slot, int inventorySlot = 0)
    {
        var p = Packet(ClientPacket.Cast, 12);
        p.WriteInt32(slot);
        p.WriteInt32(inventorySlot);
        Send(p);
        Combat.SpellBuffer = slot;
        Combat.SpellBufferTimer = Environment.TickCount64;
    }

    /// <summary>
    /// VB6 <c>CastSpell</c>: the client-side checks (frozen, cooldown, MP, half a second after attacking, not while
    /// walking), then the cast. Alchemy spells first ask for an item (<see cref="PickAlchemyItem"/>, then
    /// <see cref="CastAlchemy"/>). Returns whether the cast was sent.
    /// </summary>
    public bool CastSpell(int slot)
    {
        if (slot is < 1 or > MaxPlayerSpells || State.Me is not { } me || me.IsFrozen)
        {
            return false;
        }

        if (Combat.IsCoolingDown(slot))
        {
            Notice?.Invoke("Spell has not cooled down yet!");
            return false;
        }

        if (SpellOf(slot) is not { } spell)
        {
            return false;
        }

        if (Combat.Players[State.MyIndex].Mp < spell.MpCost)
        {
            Notice?.Invoke($"Not enough MP to cast {spell.Name.Trim()}.");
            return false;
        }

        if (Environment.TickCount64 <= Combat.Players[State.MyIndex].AttackTimer + 500)
        {
            return false;
        }

        if (spell.Type == (byte)SpellType.Alchemy)
        {
            Notice?.Invoke("Select an item to turn into coins.");
            Combat.PickingAlchemySpellSlot = slot;
            PickAlchemyItem?.Invoke();
            return false;
        }

        if (me.Moving != 0)
        {
            Notice?.Invoke("Cannot cast while walking!");
            return false;
        }

        SendCast(slot);
        return true;
    }

    /// <summary>The item picked for a pending alchemy spell (VB6 <c>IsPickingAlch</c> in the inventory click handler).</summary>
    public void CastAlchemy(int inventorySlot)
    {
        if (Combat.PickingAlchemySpellSlot == 0)
        {
            return;
        }

        if (inventorySlot > 0)
        {
            SendCast(Combat.PickingAlchemySpellSlot, inventorySlot);
        }

        Combat.PickingAlchemySpellSlot = 0;
    }

    /// <summary>VB6 <c>ForgetSpell</c>.</summary>
    public void ForgetSpell(int slot)
    {
        if (Combat.Players[State.MyIndex].InDeath || slot is < 1 or > MaxPlayerSpells)
        {
            return;
        }

        if (Combat.IsCoolingDown(slot))
        {
            Notice?.Invoke("Cannot forget a spell which is cooling down!");
            return;
        }

        if (Combat.SpellBuffer == slot)
        {
            Notice?.Invoke("Cannot forget a spell which you are casting!");
            return;
        }

        if (Combat.PlayerSpells[slot].Spell == 0)
        {
            Notice?.Invoke("No spell here.");
            return;
        }

        var p = Packet(ClientPacket.ForgetSpell, 8);
        p.WriteInt32(slot);
        Send(p);
    }

    /// <summary>VB6 <c>CSpells</c> (opening the spell book): asks for our spell list.</summary>
    public void SendRequestSpells()
    {
        var p = Packet(ClientPacket.Spells, 8);
        p.WriteByte(1);
        Send(p);
    }

    /// <summary>VB6 <c>SendChangeSpellSlots</c>: drag a spell to another slot.</summary>
    public void SendChangeSpellSlots(int oldSlot, int newSlot)
    {
        var p = Packet(ClientPacket.SwapSpellSlots, 12);
        p.WriteInt32(oldSlot);
        p.WriteInt32(newSlot);
        Send(p);
    }

    /// <summary>
    /// VB6 <c>SendHotbarChange</c>: put an inventory slot (<see cref="HotbarItem"/>) or spell slot
    /// (<see cref="HotbarSpell"/>) on a hotbar slot; type 0 clears it.
    /// </summary>
    public void SendHotbarChange(int type, int slot, int hotbarSlot)
    {
        var p = Packet(ClientPacket.HotbarChange, 16);
        p.WriteInt32(type);
        p.WriteInt32(slot);
        p.WriteInt32(hotbarSlot);
        Send(p);
    }

    /// <summary>
    /// VB6 <c>SendHotbarUse</c>: a spell on the hotbar is cast from our spell book; anything else is sent to the server.
    /// </summary>
    /// <remarks>
    /// VB6 also refused pet whistles for five minutes after the last summon (<c>PetSpawnTimer</c>); that needs the item
    /// definitions and is left to the front end.
    /// </remarks>
    public void UseHotbar(int hotbarSlot)
    {
        if (hotbarSlot is < 1 or > MaxHotbar || Combat.Hotbar[hotbarSlot].Slot == 0)
        {
            return;
        }

        var entry = Combat.Hotbar[hotbarSlot];
        if (entry.SlotType == HotbarSpell)
        {
            for (var slot = 1; slot <= MaxPlayerSpells; slot++)
            {
                if (Combat.PlayerSpells[slot].Spell == entry.Slot)
                {
                    CastSpell(slot);
                    return;
                }
            }

            return;
        }

        SendHotbarUse(hotbarSlot);
    }

    /// <summary>The raw CHotbarUse packet.</summary>
    public void SendHotbarUse(int hotbarSlot)
    {
        var p = Packet(ClientPacket.HotbarUse, 8);
        p.WriteInt32(hotbarSlot);
        Send(p);
    }

    // ---- Handlers ----

    /// <summary>VB6 HandleUpdateSpell; after the last spell it asks for our spell list.</summary>
    private void HandleUpdateSpell(PacketReader r)
    {
        if (ContentRecords.Read(Client, r, DataRevision.Spell, State.Spells) == MaxSpells)
        {
            SendRequestSpells();
        }
    }

    private void HandleSpells(PacketReader r)
    {
        for (var i = 1; i <= MaxPlayerSpells; i++)
        {
            Combat.PlayerSpells[i].Spell = r.ReadInt32();
            Combat.PlayerSpells[i].Uses = r.ReadInt32();
        }
    }

    private void HandleCooldown(PacketReader r)
    {
        var slot = r.ReadInt32();
        if (slot is < 1 or > MaxPlayerSpells)
        {
            return;
        }

        Combat.SpellCooldownStarted[slot] = Environment.TickCount64;
    }

    private void HandleHotbar(PacketReader r)
    {
        for (var i = 1; i <= MaxHotbar; i++)
        {
            Combat.Hotbar[i].Slot = r.ReadInt32();
            Combat.Hotbar[i].SlotType = r.ReadByte();
        }
    }
}
