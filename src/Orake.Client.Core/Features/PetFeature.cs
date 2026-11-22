using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Protocol;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.Core.Features;

/// <summary>Pet definitions and players' pets: moves, vitals, commands and pet spells (VB6 <c>modPets</c>).</summary>
public sealed class PetFeature(GameClient client) : ClientFeature(client)
{
    /// <summary>VB6 <c>PET_ATTACK_BEHAVIOUR_ATTACKONSIGHT</c>: the pet attacks every NPC around.</summary>
    public const int AttackOnSight = 1;

    /// <summary>VB6 <c>PET_ATTACK_BEHAVIOUR_GUARD</c>: the pet fights back when attacked.</summary>
    public const int Guard = 2;

    /// <summary>VB6 <c>PET_ATTACK_BEHAVIOUR_DONOTHING</c>: the pet never attacks and follows its owner.</summary>
    public const int DoNothing = 3;

    public override void Register()
    {
        ContentRecords.LoadCached(Client, DataRevision.Pet, State.Pets);

        Handle(ServerPacket.UpdatePet, r => ContentRecords.Read(Client, r, DataRevision.Pet, State.Pets));
        Handle(ServerPacket.PetMove, HandlePetMove);
        Handle(ServerPacket.PetDir, HandlePetDir);
        Handle(ServerPacket.PetVital, HandlePetVital);
        Handle(ServerPacket.ClearPetSpellBuffer, _ =>
        {
            State.Combat.PetSpellBuffer = 0;
            State.Combat.PetSpellBufferTimer = 0;
        });
    }

    // ---- Senders ----

    /// <summary>VB6 <c>PetMove</c>: send our pet to a tile (or at whatever is on it).</summary>
    public void SendPetMove(int x, int y)
    {
        var p = Packet(ClientPacket.PetMove, 12);
        p.WriteInt32(x);
        p.WriteInt32(y);
        Send(p);
    }

    /// <summary>VB6 <c>SendPetBehaviour</c> (<see cref="AttackOnSight"/>, <see cref="Guard"/> or <see cref="DoNothing"/>).</summary>
    public void SendPetBehaviour(int behaviour)
    {
        if (State.Me is { } me)
        {
            me.Pet.AttackBehaviour = behaviour;
        }

        var p = Packet(ClientPacket.Setbehaviour, 8);
        p.WriteInt32(behaviour);
        Send(p);
    }

    /// <summary>VB6 <c>CReleasePet</c> (the pet window's release button).</summary>
    public void SendReleasePet()
    {
        var p = Packet(ClientPacket.ReleasePet, 8);
        p.WriteByte(1);
        Send(p);
    }

    /// <summary>
    /// VB6 <c>Pets_DoubleClick</c>: our pet casts one of its four spells. VB6 also checked <c>PetSpellCD</c>, which
    /// nothing ever set, so that check is dropped.
    /// </summary>
    public void CastPetSpell(int petSpellSlot)
    {
        if (petSpellSlot is < 1 or > MaxPetSpells || State.Me is not { Pet.Alive: true })
        {
            return;
        }

        var p = Packet(ClientPacket.PetSpell, 8);
        p.WriteInt32(petSpellSlot);
        Send(p);
        State.Combat.PetSpellBuffer = petSpellSlot;
        State.Combat.PetSpellBufferTimer = Environment.TickCount64;
    }

    // ---- Handlers ----

    /// <summary>VB6 HandlePetMove: all longs, unlike NPC and player moves.</summary>
    private void HandlePetMove(PacketReader r)
    {
        if (PlayerAt(r.ReadInt32()) is not { } owner)
        {
            return;
        }

        var pet = owner.Pet;
        pet.X = r.ReadInt32();
        pet.Y = r.ReadInt32();
        pet.Dir = (Direction)r.ReadInt32();
        pet.Moving = (MovementType)r.ReadInt32();
        pet.XOffset = 0;
        pet.YOffset = 0;
        switch (pet.Dir)
        {
            case Direction.Up:
                pet.YOffset = WorldFeature.TileSize;
                break;
            case Direction.Down:
                pet.YOffset = -WorldFeature.TileSize;
                break;
            case Direction.Left:
                pet.XOffset = WorldFeature.TileSize;
                break;
            case Direction.Right:
                pet.XOffset = -WorldFeature.TileSize;
                break;
        }
    }

    /// <summary>VB6 HandlePetDir: only the direction changes (the walk animation carries on).</summary>
    private void HandlePetDir(PacketReader r)
    {
        if (PlayerAt(r.ReadInt32()) is not { } owner)
        {
            return;
        }

        owner.Pet.Dir = (Direction)r.ReadInt32();
    }

    private void HandlePetVital(PacketReader r)
    {
        if (PlayerAt(r.ReadInt32()) is not { } owner)
        {
            return;
        }

        var pet = owner.Pet;
        if (r.ReadInt32() == 1)
        {
            pet.MaxHp = r.ReadInt32();
            pet.Health = r.ReadInt32();
        }
        else
        {
            pet.MaxMp = r.ReadInt32();
            pet.Mana = r.ReadInt32();
        }
    }
}
