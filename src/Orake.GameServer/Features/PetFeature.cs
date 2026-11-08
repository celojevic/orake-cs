using Orake.Common.Networking;
using Orake.Common.Protocol;
using Orake.GameServer.Networking;
using Orake.GameServer.World;

namespace Orake.GameServer.Features;

/// <summary>
/// Pet packets (VB6 HandleRequestPets, HandlePetMove, HandleSetPetBehaviour, HandleReleasePet, HandlePetSpell) and
/// the pet's part in logout, map changes, respawning, NPC attacks and pet items. The pet editor is in
/// <see cref="ContentEditorFeature"/>.
/// </summary>
public sealed class PetFeature : IGameFeature
{
    private readonly PetService _pets;

    public PetFeature(PetService pets, WorldFeature world, ItemFeature items, Combat combat, NpcAi npcAi)
    {
        _pets = pets;

        // VB6 LeftGame and OnDeath: summoned pets go away.
        world.PlayerLeaving += session =>
        {
            if (session.TempPetNum > 0)
            {
                pets.Release(session);
            }
        };
        combat.Respawning += session =>
        {
            var pet = session.Character!.Pet;
            if (session.TempPetNum > 0 || (pet.Alive && pet.Health <= 0))
            {
                pets.Release(session);
            }
        };

        // VB6 PlayerWarp: a summoned pet is released on the old map and summoned afresh next to the owner.
        world.MapChanging += (session, _, _) =>
        {
            if (session.TempPetNum > 0)
            {
                session.PetToResummon = session.TempPetNum;
                pets.Release(session);
            }
        };
        world.MapChanged += (session, _) =>
        {
            if (session.PetToResummon > 0)
            {
                var petNum = session.PetToResummon;
                session.PetToResummon = 0;
                pets.Summon(session, petNum, session.Character!.X, session.Character.Y);
            }
        };

        npcAi.AttackPet = pets.TryNpcAttack;
        items.UsePetItem = pets.UseItem;
    }

    public void Register(ClientPacketRouter router)
    {
        router.Register(ClientPacket.RequestPets, (session, _) => _pets.SendDefinitions(session));
        router.Register(ClientPacket.PetMove, HandlePetMove);
        router.Register(ClientPacket.Setbehaviour, HandleSetBehaviour);
        router.Register(ClientPacket.ReleasePet, HandleReleasePet);
        router.Register(ClientPacket.PetSpell, HandlePetSpell);
    }

    private void HandlePetMove(ClientSession session, PacketReader reader)
    {
        var x = reader.ReadInt32();
        var y = reader.ReadInt32();
        if (!reader.HasFailed && session.IsPlaying)
        {
            _pets.Command(session, x, y);
        }
    }

    private void HandleSetBehaviour(ClientSession session, PacketReader reader)
    {
        var behaviour = reader.ReadInt32();
        if (!reader.HasFailed && session.IsPlaying)
        {
            _pets.SetBehaviour(session, behaviour);
        }
    }

    private void HandleReleasePet(ClientSession session, PacketReader reader)
    {
        if (session.IsPlaying && session.Character!.Pet.Alive)
        {
            _pets.Release(session);
        }
    }

    private void HandlePetSpell(ClientSession session, PacketReader reader)
    {
        var slot = reader.ReadInt32();
        if (!reader.HasFailed && session.IsPlaying)
        {
            _pets.Buffer(session, slot);
        }
    }
}
