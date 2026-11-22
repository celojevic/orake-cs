using Orake.Common.Game;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.Core.State;

/// <summary>The NPCs on our map (VB6 <c>MapNpc()</c> and <c>TempMapNpc()</c>) and <c>Npc_HighIndex</c>.</summary>
public sealed class MapNpcState
{
    public MapNpcState()
    {
        for (var i = 0; i < Slots.Length; i++)
        {
            Slots[i] = new MapNpc();
        }
    }

    /// <summary>The map NPC slots, 1-based.</summary>
    public MapNpc[] Slots { get; } = new MapNpc[MaxMapNpcs + 1];

    /// <summary>The highest used slot (VB6 <c>Npc_HighIndex</c>), for loops over the NPCs.</summary>
    public int HighIndex { get; set; }

    public MapNpc this[int slot] => Slots[slot];

    /// <summary>A slot from a packet, or null when out of range.</summary>
    public MapNpc? At(int slot) => slot is >= 1 and <= MaxMapNpcs ? Slots[slot] : null;

    /// <summary>VB6 <c>ClearMapNpc</c>.</summary>
    public void Clear(int slot) => Slots[slot] = new MapNpc();

    /// <summary>VB6 <c>ClearMapNpcs</c>.</summary>
    public void ClearAll()
    {
        for (var i = 1; i <= MaxMapNpcs; i++)
        {
            Clear(i);
        }
    }

    /// <summary>Recomputes <see cref="HighIndex"/> as VB6 MapDone and SpawnNpc did.</summary>
    public void UpdateHighIndex()
    {
        HighIndex = 0;
        for (var i = MaxMapNpcs; i >= 1; i--)
        {
            if (Slots[i].Num > 0)
            {
                HighIndex = i;
                return;
            }
        }
    }
}

/// <summary>An NPC on the map (VB6 client <c>MapNpcRec</c> plus <c>TempMapNpcRec</c>).</summary>
public sealed class MapNpc
{
    /// <summary>The NPC definition number, 0 when the slot is empty.</summary>
    public int Num;
    public int X;
    public int Y;
    public Direction Dir;

    /// <summary>HP and MP (index = <see cref="Vital"/>).</summary>
    public readonly int[] Vitals = new int[VitalCount + 1];

    // Movement and attack animation (VB6 TempMapNpc).
    public MovementType Moving;
    public int XOffset;
    public int YOffset;
    public bool Attacking;
    public long AttackTimer;

    public int Hp => Vitals[(int)Vital.Hp];

    public bool IsUsed => Num > 0;
}
