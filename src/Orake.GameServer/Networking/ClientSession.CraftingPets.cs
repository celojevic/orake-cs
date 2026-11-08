using Orake.Common.Game;

namespace Orake.GameServer.Networking;

/// <summary>Crafting and pet state (VB6 <c>tempplayer</c> SlotA/SlotB and the Pet* fields).</summary>
public sealed partial class ClientSession
{
    /// <summary>Inventory slots of the last item dragged onto a craft tile (SlotB is -1 for tile recipes).</summary>
    public int CraftSlotA;
    public int CraftSlotB;

    /// <summary>What the pet is targeting: a player slot, a map NPC slot, or (for pets) the owner's slot.</summary>
    public int PetTarget;
    public TargetType PetTargetType;
    /// <summary>VB6 <c>PetBehavior</c>: 0 = follow the owner, 1 = walk to <see cref="PetGoToX"/>/<see cref="PetGoToY"/>.</summary>
    public byte PetBehaviour;
    public int PetGoToX;
    public int PetGoToY;
    public int PetStunDuration;
    public long PetStunTimer;
    /// <summary>Pet spell slot being cast (0 = none), when the cast started, and at whom.</summary>
    public int PetSpellBufferSpell;
    public long PetSpellBufferTimer;
    public int PetSpellBufferTarget;
    public TargetType PetSpellBufferTargetType;
    /// <summary>When each pet spell slot can be cast again.</summary>
    public readonly long[] PetSpellCooldowns = new long[GameConstants.MaxPetSpells + 1];
    public long PetAttackTimer;
    /// <summary>The pet released when the owner left a map, summoned again on the new one.</summary>
    public int PetToResummon;
    public bool PetStopRegen;
    public long PetStopRegenTimer;
}
