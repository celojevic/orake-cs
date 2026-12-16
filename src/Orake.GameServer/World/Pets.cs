using Orake.Common.Game;
using Orake.Common.Protocol;
using Orake.Common.Text;
using Orake.GameServer.Content;
using Orake.GameServer.Features;
using Orake.GameServer.Networking;

namespace Orake.GameServer.World;

/// <summary>
/// Player pets (VB6 modPets, the pet half of UpdateMapLogic and the pet spell buffer in the 25 ms loop): summoning
/// and releasing, the half-second pet AI (targeting, walking, attacking), pet combat against NPCs, players and other
/// pets, NPCs attacking pets, and pet spells. A pet lives in <see cref="Character.Pet"/> and is always on its owner's
/// map; other systems refer to it by the owner's slot.
/// </summary>
public sealed class PetService : IGameTicker
{
    private const int AiInterval = 500;

    /// <summary>VB6 PET_BEHAVIOUR_*: what the pet does when it has no target.</summary>
    public const byte FollowBehaviour = 0, GoToBehaviour = 1;

    /// <summary>VB6 PET_ATTACK_BEHAVIOUR_*.</summary>
    public const int AttackOnSight = 1, Guard = 2, DoNothing = 3;

    private const int DeathAnimation = 10;

    private readonly ClientSessions _sessions;
    private readonly GameContent _content;
    private readonly GamePackets _packets;
    private readonly PlayerStats _stats;
    private readonly Progression _progression;
    private readonly NpcService _npcs;
    private readonly MapItemService _mapItems;
    private readonly Inventory _inventory;
    private readonly Combat _combat;
    private readonly SpellService _spells;
    private long _nextAi;

    public PetService(
        ClientSessions sessions,
        GameContent content,
        GamePackets packets,
        PlayerStats stats,
        Progression progression,
        NpcService npcs,
        MapItemService mapItems,
        Inventory inventory,
        Combat combat,
        SpellService spells)
    {
        _sessions = sessions;
        _content = content;
        _packets = packets;
        _stats = stats;
        _progression = progression;
        _npcs = npcs;
        _mapItems = mapItems;
        _inventory = inventory;
        _combat = combat;
        _spells = spells;
    }

    private SpellDefinition? Spell(int num) => num > 0 && num < _content.Spells.Length ? _content.Spells[num] : null;

    private static PlayerPet PetOf(ClientSession owner) => owner.Character!.Pet;

    private static string PetName(ClientSession owner) => VbString.Trim(owner.Character!.Pet.Name);

    private static bool HasLivePet(ClientSession? s) => s is { IsPlaying: true, Character.Pet.Alive: true };

    private static bool Roll(int rate) => VbRandom.Rand(1, 100) <= rate;

    // ---------------------------------------------------------------------------------------------
    // Packets
    // ---------------------------------------------------------------------------------------------

    /// <summary>VB6 <c>SendPetVital</c>: (owner, 1 = HP / 2 = MP, max, current) to the map.</summary>
    public void SendVital(ClientSession owner, Vital vital)
    {
        var pet = PetOf(owner);
        var p = ClientSessions.Packet(ServerPacket.PetVital, 20);
        p.WriteInt32(owner.Slot);
        p.WriteInt32(vital == Vital.Hp ? 1 : 2);
        p.WriteInt32(vital == Vital.Hp ? pet.MaxHp : pet.MaxMp);
        p.WriteInt32(vital == Vital.Hp ? pet.Health : pet.Mana);
        _sessions.SendToMap(owner.Map, p);
    }

    public static void SendClearSpellBuffer(ClientSession owner) =>
        ClientSessions.SendTo(owner, ClientSessions.Packet(ServerPacket.ClearPetSpellBuffer, 4));

    /// <summary>VB6 <c>SendPets(Index, True)</c>: every named pet definition.</summary>
    public void SendDefinitions(ClientSession session)
    {
        for (var i = 1; i < _content.Pets.Length && i <= GameConstants.MaxPets; i++)
        {
            if (VbString.TrimToNull(_content.Pets[i].Name).Length > 0)
            {
                ClientSessions.SendTo(session, GamePackets.RecordPacket(ServerPacket.UpdatePet, i, _content.Pets[i]));
            }
        }
    }

    private void SendPlayerData(ClientSession owner) => _sessions.SendToMap(owner.Map, _packets.PlayerData(owner));

    /// <summary>The "attack" swing for a pet: SAttack with 1 instead of 0.</summary>
    private void AttackAnimation(ClientSession owner)
    {
        var p = ClientSessions.Packet(ServerPacket.Attack, 12);
        p.WriteInt32(owner.Slot);
        p.WriteInt32(1);
        _sessions.SendToMap(owner.Map, p);
    }

    private void Blood(int map, int x, int y)
    {
        var p = ClientSessions.Packet(ServerPacket.Blood, 12);
        p.WriteInt32(x);
        p.WriteInt32(y);
        _sessions.SendToMap(map, p);
    }

    /// <summary>VB6 <c>SendMapSound</c>; entity type 3 = NPC, 5 = spell.</summary>
    private void MapSound(int map, int x, int y, int entityType, int entityNum)
    {
        var p = ClientSessions.Packet(ServerPacket.Sound, 20);
        p.WriteInt32(x);
        p.WriteInt32(y);
        p.WriteInt32(entityType);
        p.WriteInt32(entityNum);
        _sessions.SendToMap(map, p);
    }

    private void ActionMsgAt(int map, string message, ChatColor color, int x, int y) =>
        _packets.ActionMsg(map, message, color, ActionMessageType.Scroll, x * 32, y * 32);

    // ---------------------------------------------------------------------------------------------
    // Summoning and releasing
    // ---------------------------------------------------------------------------------------------

    /// <summary>VB6 <c>SummonPet</c>: replaces any current pet with a fresh copy of the definition.</summary>
    public void Summon(ClientSession owner, int petNum, int x = 0, int y = 0)
    {
        if (owner.Character is not { } c || petNum < 1 || petNum >= _content.Pets.Length)
        {
            return;
        }

        var definition = _content.Pets[petNum];
        var pet = c.Pet;
        owner.TempPetNum = petNum;

        // As in VB6 the message only shows when a living pet is replaced.
        if (pet.Health > 0)
        {
            var name = VbString.Trim(pet.Name).Length == 0 ? VbString.Trim(definition.Name) : VbString.Trim(pet.Name);
            _packets.PlayerMsg(owner, $"You have summoned a {name}.", ChatColor.BrightRed);
        }

        pet.Name = definition.Name;
        pet.Sprite = definition.Sprite;
        for (var i = 1; i <= GameConstants.MaxPetSpells; i++)
        {
            pet.Spells[i] = definition.Spells[i];
        }

        if (definition.StatType == 2)
        {
            pet.Health = _stats.MaxVital(owner, Vital.Hp);
            pet.Mana = _stats.MaxVital(owner, Vital.Mp);
            pet.Level = PlayerStats.TotalLevel(owner);
            pet.MaxHp = pet.Health;
            pet.MaxMp = pet.Mana;
            pet.AdoptiveStats = true;
        }
        else
        {
            pet.Health = definition.Health;
            pet.Mana = definition.Mana;
            pet.Level = definition.Level;
            pet.MaxHp = definition.Health;
            pet.MaxMp = definition.Mana;
        }

        pet.Range = definition.Range;
        pet.X = x > 0 ? x : c.X;
        pet.Y = y > 0 ? y : c.Y;
        pet.Alive = true;
        pet.AttackBehaviour = Guard;

        // VB6 copied the stats (definition or owner's) and then zeroed them all, so pets fight with 0 stats.
        Array.Clear(pet.Stats, 0, pet.Stats.Length);
        SendPlayerData(owner);
    }

    /// <summary>VB6 <c>ReleasePet</c>.</summary>
    public void Release(ClientSession owner)
    {
        if (owner.Character is not { } c)
        {
            return;
        }

        var pet = c.Pet;
        pet.Alive = false;
        pet.AttackBehaviour = 0;
        pet.Dir = 0;
        pet.Health = 0;
        pet.Level = 0;
        pet.Mana = 0;
        pet.MaxHp = 0;
        pet.MaxMp = 0;
        pet.Name = VbString.NewFixed(GameConstants.NameLength);
        pet.Sprite = 0;
        pet.X = 0;
        pet.Y = 0;
        pet.Range = 0;
        owner.PetTarget = 0;
        owner.PetTargetType = TargetType.None;
        owner.TempPetNum = 0;
        for (var i = 1; i <= GameConstants.MaxPetSpells; i++)
        {
            pet.Spells[i] = 0;
        }

        SendPlayerData(owner);
    }

    // ---------------------------------------------------------------------------------------------
    // Pet AI (VB6 UpdateMapLogic, every half second) and the pet spell buffer (VB6 tmr25)
    // ---------------------------------------------------------------------------------------------

    public void Tick(long now)
    {
        foreach (var owner in _sessions.Playing.Where(s => s.Character!.Pet.Alive && s.PetSpellBufferSpell > 0).ToList())
        {
            // VB6 read the cast time from the owner's own spell slot instead of the pet's, so a pet spell in a slot
            // where the owner had no spell never went off and froze the pet (a buffered pet can't move or attack).
            var slot = owner.PetSpellBufferSpell;
            if (slot > GameConstants.MaxPetSpells || Spell(PetOf(owner).Spells[slot]) is not { } spell)
            {
                owner.PetSpellBufferSpell = 0;
                continue;
            }

            if (now > owner.PetSpellBufferTimer + (spell.CastTime * 1000L))
            {
                Cast(owner, slot, owner.PetSpellBufferTarget, owner.PetSpellBufferTargetType);
                owner.PetSpellBufferSpell = 0;
                owner.PetSpellBufferTimer = 0;
                owner.PetSpellBufferTarget = 0;
                owner.PetSpellBufferTargetType = TargetType.None;
            }
        }

        if (now < _nextAi)
        {
            return;
        }

        _nextAi = now + AiInterval;
        foreach (var owner in _sessions.Playing.OrderBy(s => s.Slot).ToList())
        {
            if (owner.IsPlaying && owner.Character!.Pet.Alive)
            {
                UpdatePet(owner, now);
            }
        }
    }

    private void UpdatePet(ClientSession owner, long now)
    {
        var pet = PetOf(owner);
        var map = owner.Map;
        if (pet.AttackBehaviour != DoNothing && owner.PetStunDuration <= 0)
        {
            FindTarget(owner);
        }

        if (owner.PetStunDuration > 0 && now > owner.PetStunTimer + (owner.PetStunDuration * 1000L))
        {
            owner.PetStunDuration = 0;
            owner.PetStunTimer = 0;
        }

        // Walking.
        (int X, int Y)? goal = null;
        if (pet.AttackBehaviour != DoNothing && owner.PetTarget > 0)
        {
            switch (owner.PetTargetType)
            {
                case TargetType.Player:
                    if (_sessions[owner.PetTarget] is { IsPlaying: true } player && player.Map == map)
                    {
                        if (player != owner)
                        {
                            goal = (player.Character!.X, player.Character.Y);
                        }
                    }
                    else
                    {
                        ClearTarget(owner);
                    }

                    break;
                case TargetType.Npc:
                    if (owner.PetTarget <= GameConstants.MaxMapNpcs && _npcs.On(map)[owner.PetTarget] is { IsAlive: true } npc)
                    {
                        goal = (npc.X, npc.Y);
                    }
                    else
                    {
                        ClearTarget(owner);
                    }

                    break;
                case TargetType.Pet:
                    // VB6 kept the target when its owner had logged out, leaving the pet stuck on it.
                    if (_sessions[owner.PetTarget] is { } other && HasLivePet(other) && other.Map == map)
                    {
                        goal = (other.Character!.Pet.X, other.Character.Pet.Y);
                    }
                    else
                    {
                        ClearTarget(owner);
                    }

                    break;
            }
        }

        if (goal is { } g)
        {
            TryWalk(owner, g.X, g.Y);
        }
        else if (owner.PetBehaviour == GoToBehaviour)
        {
            if (pet.X != owner.PetGoToX || pet.Y != owner.PetGoToY)
            {
                WalkOrWander(owner, owner.PetGoToX, owner.PetGoToY);
            }
        }
        else if (owner.PetBehaviour == FollowBehaviour && !IsNextToOwner(owner))
        {
            WalkOrWander(owner, owner.Character!.X, owner.Character.Y);
        }

        // Attacking.
        if (owner.PetTarget <= 0)
        {
            return;
        }

        switch (owner.PetTargetType)
        {
            case TargetType.Player:
                if (_sessions[owner.PetTarget] is { IsPlaying: true } victim && victim.Map == map)
                {
                    if (victim != owner)
                    {
                        TryAttackPlayer(owner, victim);
                    }
                }
                else
                {
                    ClearTarget(owner);
                }

                break;
            case TargetType.Npc:
                if (owner.PetTarget <= GameConstants.MaxMapNpcs && _npcs.On(map)[owner.PetTarget].IsAlive)
                {
                    TryAttackNpc(owner, owner.PetTarget);
                }
                else
                {
                    ClearTarget(owner);
                }

                break;
            case TargetType.Pet:
                if (_sessions[owner.PetTarget] is { } other && HasLivePet(other) && other.Map == map)
                {
                    TryAttackPet(owner, other);
                }
                else
                {
                    ClearTarget(owner);
                }

                break;
        }
    }

    private static void ClearTarget(ClientSession owner)
    {
        owner.PetTarget = 0;
        owner.PetTargetType = TargetType.None;
    }

    /// <summary>
    /// The "attack on sight" search. Kept from VB6: these pets only look for other players' pets, never for players
    /// (VB6 tested the pet's own Alive flag, which is always true here, so its "target the player" branch never ran),
    /// and a pet following its owner keeps looking for pets but not for NPCs.
    /// </summary>
    private void FindTarget(ClientSession owner)
    {
        var pet = PetOf(owner);
        var map = owner.Map;
        for (var i = 1; i <= _sessions.HighIndex; i++)
        {
            if (_sessions[i] is not { Character: not null } other)
            {
                continue;
            }

            if (owner.PetTargetType != TargetType.None && !(owner.PetTargetType == TargetType.Player && owner.PetTarget == owner.Slot))
            {
                break;
            }

            // VB6 also "saw" the pet of players who had none (it sits at 0,0); only live pets count here.
            if (other != owner && other.IsPlaying && other.Map == map && other.Access <= (byte)AccessLevel.Monitor && other.Character.Pet.Alive
                && Math.Abs(pet.X - other.Character.Pet.X) <= pet.Range && Math.Abs(pet.Y - other.Character.Pet.Y) <= pet.Range
                && pet.AttackBehaviour == AttackOnSight)
            {
                owner.PetTargetType = TargetType.Pet;
                owner.PetTarget = i;
            }
        }

        if (owner.PetTargetType != TargetType.None)
        {
            return;
        }

        var npcs = _npcs.On(map);
        for (var i = 1; i <= GameConstants.MaxMapNpcs && owner.PetTargetType == TargetType.None; i++)
        {
            var npc = npcs[i];
            if (Math.Abs(pet.X - npc.X) <= pet.Range && Math.Abs(pet.Y - npc.Y) <= pet.Range && pet.AttackBehaviour == AttackOnSight
                && npc.IsAlive && !IsPeaceful(npc.Num))
            {
                owner.PetTargetType = TargetType.Npc;
                owner.PetTarget = i;
            }
        }
    }

    private bool IsPeaceful(int npcNum) =>
        (NpcBehaviour)_content.Npcs[npcNum].Behaviour is NpcBehaviour.Friendly or NpcBehaviour.Shopkeeper or NpcBehaviour.DeathmatchTrainer;

    /// <summary>VB6 <c>IsPetByPlayer</c>: the pet is on a tile next to its owner.</summary>
    private static bool IsNextToOwner(ClientSession owner)
    {
        var c = owner.Character!;
        var pet = c.Pet;
        return c.X == pet.X ? c.Y == pet.Y + 1 || c.Y == pet.Y - 1 : c.Y == pet.Y && (c.X == pet.X - 1 || c.X == pet.X + 1);
    }

    /// <summary>Walks towards a spot; if that fails, sometimes steps in a random direction.</summary>
    private void WalkOrWander(ClientSession owner, int x, int y)
    {
        if (TryWalk(owner, x, y) || VbRandom.Int(4) != 1)
        {
            return;
        }

        var dir = (Direction)VbRandom.Int(4);
        if (CanMove(owner, dir) && owner.PetStunDuration == 0)
        {
            Move(owner, dir, MovementType.Walking);
        }
    }

    private readonly Direction[][] WalkOrders =
    [
        [Direction.Up, Direction.Down, Direction.Left, Direction.Right],
        [Direction.Right, Direction.Left, Direction.Down, Direction.Up],
        [Direction.Down, Direction.Up, Direction.Right, Direction.Left],
        [Direction.Left, Direction.Right, Direction.Up, Direction.Down],
    ];

    /// <summary>
    /// VB6 <c>PetTryWalk</c>: one step towards the target in a random order of directions (one roll in five does
    /// not try at all); next to the target the pet just turns to face it. True if it moved or faced the target.
    /// </summary>
    private bool TryWalk(ClientSession owner, int targetX, int targetY)
    {
        var pet = PetOf(owner);
        var order = VbRandom.Int(5);
        var moved = false;
        if (owner.PetStunDuration == 0 && order < WalkOrders.Length)
        {
            foreach (var dir in WalkOrders[order])
            {
                var wanted = dir switch
                {
                    Direction.Up => pet.Y > targetY,
                    Direction.Down => pet.Y < targetY,
                    Direction.Left => pet.X > targetX,
                    _ => pet.X < targetX,
                };
                if (wanted && CanMove(owner, dir))
                {
                    Move(owner, dir, MovementType.Walking);
                    moved = true;
                    break;
                }
            }
        }

        if (!moved)
        {
            Direction? face = null;
            if (pet.X - 1 == targetX && pet.Y == targetY)
            {
                face = Direction.Left;
            }
            else if (pet.X + 1 == targetX && pet.Y == targetY)
            {
                face = Direction.Right;
            }
            else if (pet.X == targetX && pet.Y - 1 == targetY)
            {
                face = Direction.Up;
            }
            else if (pet.X == targetX && pet.Y + 1 == targetY)
            {
                face = Direction.Down;
            }

            if (face is { } f)
            {
                if (pet.Dir != (int)f)
                {
                    Turn(owner, f);
                }

                moved = true;
            }
        }

        if (!moved && VbRandom.Int(2) == 1)
        {
            var dir = (Direction)VbRandom.Int(4);
            if (CanMove(owner, dir) && owner.PetStunDuration == 0)
            {
                Move(owner, dir, MovementType.Walking);
            }
        }

        return moved;
    }

    /// <summary>
    /// VB6 <c>CanPetMove</c>, with its edge rules kept (pets never step onto row/column 0, and some directions also
    /// avoid the last row/column). VB6 checked for a player one tile up and to the right when moving up; the tile
    /// above is checked instead.
    /// </summary>
    private bool CanMove(ClientSession owner, Direction dir)
    {
        var pet = PetOf(owner);
        var map = _content.Maps[owner.Map];
        int x = pet.X, y = pet.Y;
        if (owner.PetSpellBufferSpell > 0)
        {
            return false;
        }

        var inBounds = dir switch
        {
            Direction.Up => y - 1 > 0 && y - 1 < map.MaxY && x < map.MaxX && x > 0,
            Direction.Down => y + 1 <= map.MaxY && y > 0 && x < map.MaxX && x > 0,
            Direction.Left => x - 1 > 0 && x <= map.MaxX && y <= map.MaxY && y > 0,
            _ => x + 1 <= map.MaxX && x > 0 && y > 0 && y < map.MaxY,
        };
        if (!inBounds)
        {
            return false;
        }

        var (nx, ny) = dir switch
        {
            Direction.Up => (x, y - 1),
            Direction.Down => (x, y + 1),
            Direction.Left => (x - 1, y),
            _ => (x + 1, y),
        };

        if ((TileType)map.Tiles[nx, ny].Type is not (TileType.Walkable or TileType.Item or TileType.NpcSpawn or TileType.NpcAvoid))
        {
            return false;
        }

        foreach (var other in _sessions.PlayingOnMap(owner.Map))
        {
            var oc = other.Character!;
            if ((oc.X == nx && oc.Y == ny) || (oc.Pet.Alive && oc.Pet.X == nx && oc.Pet.Y == ny))
            {
                return false;
            }
        }

        if (_npcs.On(owner.Map).Skip(1).Any(n => n.IsAlive && n.X == nx && n.Y == ny))
        {
            return false;
        }

        return !WorldFeature.IsDirBlocked(map.Tiles[x, y].DirBlock, (byte)dir);
    }

    /// <summary>VB6 <c>PetMove</c>.</summary>
    private void Move(ClientSession owner, Direction dir, MovementType movement)
    {
        var pet = PetOf(owner);
        pet.Dir = (int)dir;
        switch (dir)
        {
            case Direction.Up: pet.Y--; break;
            case Direction.Down: pet.Y++; break;
            case Direction.Left: pet.X--; break;
            default: pet.X++; break;
        }

        var p = ClientSessions.Packet(ServerPacket.PetMove, 24);
        p.WriteInt32(owner.Slot);
        p.WriteInt32(pet.X);
        p.WriteInt32(pet.Y);
        p.WriteInt32(pet.Dir);
        p.WriteInt32((int)movement);
        _sessions.SendToMap(owner.Map, p);
    }

    /// <summary>VB6 <c>PetDir</c>.</summary>
    private void Turn(ClientSession owner, Direction dir)
    {
        if (owner.PetSpellBufferSpell > 0)
        {
            return;
        }

        PetOf(owner).Dir = (int)dir;
        var p = ClientSessions.Packet(ServerPacket.PetDir, 12);
        p.WriteInt32(owner.Slot);
        p.WriteInt32((int)dir);
        _sessions.SendToMap(owner.Map, p);
    }

    // ---------------------------------------------------------------------------------------------
    // Rolls
    // ---------------------------------------------------------------------------------------------

    /// <summary>VB6 <c>GetPetDamage</c>: attack stat plus level / 5.</summary>
    private static int Damage(ClientSession owner)
    {
        var pet = PetOf(owner);
        return PlayerStats.CLng(pet.Stats[(int)Stat.Attack] + (pet.Level / 5.0));
    }

    private static bool PetCrits(ClientSession owner) => Roll(PlayerStats.CLng(PetOf(owner).Stats[(int)Stat.Attack] / 52.08));

    private static bool PetDodges(ClientSession owner) => Roll(PlayerStats.CLng(PetOf(owner).Stats[(int)Stat.Endurance] / 83.3));

    private bool NpcDodges(int npcNum) => Roll(PlayerStats.CLng(_content.Npcs[npcNum].Stats[(int)Stat.Endurance] / 8.0));

    private int NpcBlockAmount(int npcNum) => Roll(PlayerStats.CLng(_content.Npcs[npcNum].Stats[(int)Stat.Endurance] * 0.25)) ? -1 : 0;

    private bool NpcCrits(int npcNum) => Roll(PlayerStats.CLng(_content.Npcs[npcNum].Stats[(int)Stat.Attack] / 25.0));

    /// <summary>Same tile check as VB6's melee checks: the victim is on the tile the attacker faces.</summary>
    private static bool Faces(int dir, int x, int y, int victimX, int victimY) => (Direction)dir switch
    {
        Direction.Up => victimY + 1 == y && victimX == x,
        Direction.Down => victimY - 1 == y && victimX == x,
        Direction.Left => victimY == y && victimX + 1 == x,
        Direction.Right => victimY == y && victimX - 1 == x,
        _ => false,
    };

    /// <summary>Outside "none" and "single" maps, only player killers can be attacked.</summary>
    private bool MoralForbids(ClientSession attacker, ClientSession victimOwner)
    {
        var moral = (MapMoral)_content.Maps[attacker.Map].Moral;
        return moral is not (MapMoral.None or MapMoral.Single) && victimOwner.Character!.PK == 0;
    }

    // ---------------------------------------------------------------------------------------------
    // Pet attacks NPC
    // ---------------------------------------------------------------------------------------------

    /// <summary>VB6 <c>CanPetAttackNpc</c>.</summary>
    private bool CanAttackNpc(ClientSession owner, int slot, bool isSpell)
    {
        if (!HasLivePet(owner) || slot is < 1 or > GameConstants.MaxMapNpcs)
        {
            return false;
        }

        var npc = _npcs.On(owner.Map)[slot];
        if (!npc.IsAlive || npc.Vitals[(int)Vital.Hp] <= 0 || (owner.PetSpellBufferSpell > 0 && !isSpell))
        {
            return false;
        }

        var definition = _content.Npcs[npc.Num];
        for (var s = 1; s <= GameConstants.StatCount; s++)
        {
            if (PlayerStats.RawStat(owner, (Stat)s) < definition.StatReq[s])
            {
                return false;
            }
        }

        if (isSpell && !IsPeaceful(npc.Num))
        {
            return true;
        }

        var pet = PetOf(owner);
        return GameLoop.Now > owner.PetAttackTimer + 1000 && Faces(pet.Dir, pet.X, pet.Y, npc.X, npc.Y) && !IsPeaceful(npc.Num);
    }

    /// <summary>VB6 <c>TryPetAttackNpc</c>.</summary>
    private void TryAttackNpc(ClientSession owner, int slot)
    {
        if (!CanAttackNpc(owner, slot, isSpell: false))
        {
            return;
        }

        var map = owner.Map;
        var npc = _npcs.On(map)[slot];
        if (NpcDodges(npc.Num))
        {
            ActionMsgAt(map, "Dodge!", ChatColor.Pink, npc.X, npc.Y);
            return;
        }

        var damage = Damage(owner) - NpcBlockAmount(npc.Num);
        damage = VbRandom.Rand(1, damage);
        if (PetCrits(owner))
        {
            damage = PlayerStats.CLng(damage * 1.5);

            // Shown over the owner, as in VB6.
            ActionMsgAt(map, "Critical!", ChatColor.BrightCyan, owner.Character!.X, owner.Character.Y);
        }

        if (damage > 0)
        {
            AttackNpc(owner, slot, damage);
        }
        else
        {
            _packets.PlayerMsg(owner, "Your pet's attack does nothing.", ChatColor.BrightRed);
        }
    }

    /// <summary>VB6 <c>PetAttackNpc</c>. Pet kills give no experience, rage or boss announcement.</summary>
    private void AttackNpc(ClientSession owner, int slot, int damage, int spellNum = 0)
    {
        if (!HasLivePet(owner) || slot is < 1 or > GameConstants.MaxMapNpcs || damage < 0)
        {
            return;
        }

        var map = owner.Map;
        var npc = _npcs.On(map)[slot];
        if (!npc.IsAlive)
        {
            return;
        }

        var npcNum = npc.Num;
        var definition = _content.Npcs[npcNum];
        if (spellNum == 0)
        {
            AttackAnimation(owner);
        }

        owner.PetStopRegen = true;
        owner.PetStopRegenTimer = GameLoop.Now;

        if (damage >= npc.Vitals[(int)Vital.Hp])
        {
            ActionMsgAt(map, "-" + npc.Vitals[(int)Vital.Hp], ChatColor.BrightRed, npc.X, npc.Y);
            Blood(map, npc.X, npc.Y);
            if (spellNum > 0)
            {
                MapSound(map, npc.X, npc.Y, 5, spellNum);
            }

            KillNpc(owner, map, slot, definition);
        }
        else
        {
            npc.Vitals[(int)Vital.Hp] -= damage;
            ActionMsgAt(map, "-" + damage, ChatColor.BrightRed, npc.X, npc.Y);
            Blood(map, npc.X, npc.Y);
            if (spellNum > 0)
            {
                MapSound(map, npc.X, npc.Y, 5, spellNum);
            }

            npc.TargetType = TargetType.Pet;
            npc.Target = owner.Slot;
            if ((NpcBehaviour)definition.Behaviour == NpcBehaviour.Guard)
            {
                foreach (var guard in _npcs.On(map).Skip(1).Where(n => n.Num == npc.Num))
                {
                    guard.Target = owner.Slot;
                    guard.TargetType = TargetType.Pet;
                }
            }

            npc.StopRegen = true;
            npc.StopRegenTimer = GameLoop.Now;
            if (Spell(spellNum) is { } spell)
            {
                if (spell.StunDuration > 0)
                {
                    npc.StunDuration = spell.StunDuration;
                    npc.StunTimer = GameLoop.Now;
                }

                if (spell.Duration > 0)
                {
                    OverTimeEffect.Add(npc.Dots, spellNum, owner.Slot, TargetType.Player, Stat.Sorcery, GameLoop.Now);
                }
            }

            _npcs.SendVitals(map, slot);
        }

        if (spellNum == 0)
        {
            owner.PetAttackTimer = GameLoop.Now;
        }
    }

    /// <summary>The kill half of VB6 <c>PetAttackNpc</c>: drops for the owner (or a random party member), events, stage 2.</summary>
    private void KillNpc(ClientSession owner, int map, int slot, NpcDefinition definition)
    {
        var npc = _npcs.On(map)[slot];
        var npcNum = npc.Num;
        var party = _combat.PartyOf?.Invoke(owner);
        for (var n = 1; n <= GameConstants.MaxNpcDrops; n++)
        {
            if (definition.DropItem[n] <= 0)
            {
                continue;
            }

            var winner = party is { Count: > 0 } ? party[VbRandom.Rand(1, party.Count) - 1] : owner;
            if (Random.Shared.NextDouble() <= definition.DropChance[n] * DropChanceMultiplier(winner))
            {
                _mapItems.Spawn(definition.DropItem[n], definition.DropItemValue[n], map, npc.X, npc.Y, winner.Name);
                if (party is { Count: > 0 })
                {
                    _combat.PartyMessage?.Invoke(owner, $"{winner.Name} Won {_inventory.ItemName(definition.DropItem[n])}!", ChatColor.Red);
                }
            }
        }

        _packets.Animation(map, DeathAnimation, npc.X, npc.Y);
        _combat.NpcTriggerEvent?.Invoke(owner, definition.TriggerEvent);

        if (definition.Stage2Npc2 is > 0 and <= GameConstants.MaxMapNpcs && !_npcs.On(map)[definition.Stage2Npc2].IsAlive)
        {
            _npcs.Spawn(definition.Stage2Npc2, map, autoSpawn: true);
        }

        if (definition.Stage2Npc > 0 && definition.Stage2Npc < _content.Npcs.Length)
        {
            npc.Num = definition.Stage2Npc;
            npc.Vitals[(int)Vital.Hp] = _content.Npcs[definition.Stage2Npc].Hp;
            _npcs.SendSpawn(map, slot);
            _npcs.SendVitals(map, slot);
        }
        else
        {
            _npcs.Remove(map, slot, startRespawnTimer: true);
            foreach (var player in _sessions.PlayingOnMap(map))
            {
                if (player.PetTargetType == TargetType.Npc && player.PetTarget == slot)
                {
                    ClearTarget(player);
                }
            }
        }

        // VB6 ran the quest "slay" check twice when the NPC turned into its stage 2; once here.
        _combat.NpcKilled?.Invoke(owner, npcNum);
    }

    /// <summary>VB6 <c>GetPlayerDropChanceMulti</c> (same as player kills).</summary>
    private double DropChanceMultiplier(ClientSession s)
    {
        static bool Lucky(int ring) => ring is 217 or 218;
        var ring = s.Character!.Equipment[(int)EquipmentSlot.Ring];
        if (!Lucky(ring))
        {
            return 1;
        }

        var partyBonus = (_combat.PartyOf?.Invoke(s) ?? [])
            .Count(m => m != s && m.Map == s.Map && Lucky(m.Character!.Equipment[(int)EquipmentSlot.Ring])) * 0.005;
        return (ring == 217 ? 1.02 : 1.04) + partyBonus;
    }

    // ---------------------------------------------------------------------------------------------
    // NPC attacks pet
    // ---------------------------------------------------------------------------------------------

    /// <summary>VB6 <c>TryNpcAttackPet</c>: run by the NPC AI for NPCs whose target is a pet.</summary>
    public void TryNpcAttack(int map, int slot, ClientSession owner)
    {
        if (!CanNpcAttack(map, slot, owner))
        {
            return;
        }

        var npc = _npcs.On(map)[slot];
        var pet = PetOf(owner);
        if (PetDodges(owner))
        {
            ActionMsgAt(map, "Dodge!", ChatColor.Pink, pet.X, pet.Y);
            return;
        }

        var damage = VbRandom.Rand(1, _npcs.Damage(npc.Num));

        // VB6 rolled the crit with the owner's slot as the NPC number (fixed for players the same way).
        if (NpcCrits(npc.Num))
        {
            damage = PlayerStats.CLng(damage * 1.5);
            ActionMsgAt(map, "Critical!", ChatColor.BrightCyan, npc.X, npc.Y);
        }

        if (damage > 0)
        {
            NpcAttack(map, slot, owner, damage);
        }
    }

    /// <summary>VB6 <c>CanNpcAttackPet</c>: adjacent, one attack a second, not while the owner loads a map.</summary>
    private bool CanNpcAttack(int map, int slot, ClientSession owner)
    {
        var npc = _npcs.On(map)[slot];
        if (!HasLivePet(owner) || !npc.IsAlive || npc.Vitals[(int)Vital.Hp] <= 0 || GameLoop.Now < npc.AttackTimer + 1000 || owner.GettingMap)
        {
            return false;
        }

        npc.AttackTimer = GameLoop.Now;
        var pet = PetOf(owner);
        return NpcService.IsOneBlockAway(pet.X, pet.Y, npc.X, npc.Y);
    }

    /// <summary>VB6 <c>NpcAttackPet</c>. Pets have no defence; the owner's regeneration pauses as in VB6.</summary>
    private void NpcAttack(int map, int slot, ClientSession owner, int damage)
    {
        var npc = _npcs.On(map)[slot];
        var definition = _content.Npcs[npc.Num];
        var pet = PetOf(owner);
        var attack = ClientSessions.Packet(ServerPacket.NpcAttack, 8);
        attack.WriteInt32(slot);
        _sessions.SendToMap(map, attack);
        if (damage <= 0)
        {
            return;
        }

        npc.StopRegen = true;
        npc.StopRegenTimer = GameLoop.Now;
        ActionMsgAt(map, "-" + damage, ChatColor.BrightRed, pet.X, pet.Y);
        MapSound(map, pet.X, pet.Y, 3, npc.Num);
        _packets.Animation(map, definition.Animation, pet.X, pet.Y, TargetType.Pet, owner.Slot);
        Blood(map, pet.X, pet.Y);

        if (damage >= pet.Health)
        {
            _packets.PlayerMsg(owner, $"Your {PetName(owner)} was killed by a {VbString.Trim(definition.Name)}.", ChatColor.BrightRed);
            Release(owner);

            // With the pet dead, the NPC goes for the owner.
            npc.Target = owner.Slot;
            npc.TargetType = TargetType.Player;
            return;
        }

        pet.Health -= damage;
        SendVital(owner, Vital.Hp);
        owner.StopRegen = true;
        owner.StopRegenTimer = GameLoop.Now;
    }

    // ---------------------------------------------------------------------------------------------
    // Pet attacks player
    // ---------------------------------------------------------------------------------------------

    /// <summary>VB6 <c>CanPetAttackPlayer</c>.</summary>
    private bool CanAttackPlayer(ClientSession owner, ClientSession victim, bool isSpell)
    {
        if (owner.Character is null || victim.Character is not { } v || !victim.IsPlaying || victim.Map != owner.Map || victim.GettingMap)
        {
            return false;
        }

        if (!isSpell && (GameLoop.Now < owner.PetAttackTimer + 1000 || owner.PetSpellBufferSpell > 0))
        {
            return false;
        }

        var pet = PetOf(owner);
        if (!isSpell && !Faces(pet.Dir, pet.X, pet.Y, v.X, v.Y))
        {
            return false;
        }

        return !MoralForbids(owner, victim) && v.Vitals[(int)Vital.Hp] > 0;
    }

    /// <summary>VB6 <c>TryPetAttackPlayer</c>. Player dodge and parry never succeed, as everywhere in VB6.</summary>
    private void TryAttackPlayer(ClientSession owner, ClientSession victim)
    {
        if (!HasLivePet(owner) || victim.Map != owner.Map || !CanAttackPlayer(owner, victim, isSpell: false))
        {
            return;
        }

        var damage = VbRandom.Rand(1, Damage(owner));
        if (PetCrits(owner))
        {
            damage = PlayerStats.CLng(damage * 1.5);
            var pet = PetOf(owner);
            ActionMsgAt(owner.Map, "Critical!", ChatColor.BrightCyan, pet.X, pet.Y);
        }

        if (damage > 0)
        {
            AttackPlayer(owner, victim, damage);
        }
    }

    /// <summary>VB6 <c>PetAttackPlayer</c>: only does anything on a PvP server.</summary>
    private void AttackPlayer(ClientSession owner, ClientSession victim, int damage, int spellNum = 0)
    {
        if (!_combat.IsPvpServer || !HasLivePet(owner) || victim.Character is not { } v || !victim.IsPlaying || damage < 0)
        {
            return;
        }

        if (spellNum == 0)
        {
            AttackAnimation(owner);
        }

        owner.PetStopRegen = true;
        owner.PetStopRegenTimer = GameLoop.Now;
        var map = v.Map;

        if (damage >= v.Vitals[(int)Vital.Hp])
        {
            ActionMsgAt(map, "-" + v.Vitals[(int)Vital.Hp], ChatColor.BrightRed, v.X, v.Y);
            if (spellNum > 0)
            {
                MapSound(map, v.X, v.Y, 5, spellNum);
            }

            _packets.PlayerMsg(victim, $"You have been killed by {owner.Name}'s {PetName(owner)}.", ChatColor.BrightRed);
            _packets.PlayerMsg(owner, $"Your pet has killed {victim.Name}.", ChatColor.BrightRed);
            foreach (var other in _sessions.PlayingOnMap(owner.Map))
            {
                if (other.TargetType == TargetType.Player && other.Target == victim.Slot)
                {
                    other.Target = 0;
                    other.TargetType = TargetType.None;
                    _packets.Target(other);
                }

                if (other.Character!.Pet.Alive && other.PetTargetType == TargetType.Player && other.PetTarget == victim.Slot)
                {
                    ClearTarget(other);
                }
            }

            UpdatePk(owner, victim);
            _combat.PlayerKilledPlayer?.Invoke(owner, victim);
            _combat.KillPlayer(victim, null, TargetType.Pet);
        }
        else
        {
            _progression.SetVital(victim, Vital.Hp, v.Vitals[(int)Vital.Hp] - damage);
            _packets.Vital(victim, Vital.Hp);
            _combat.PartyVitals?.Invoke(victim);
            if (spellNum > 0)
            {
                MapSound(map, v.X, v.Y, 5, spellNum);
            }

            ActionMsgAt(map, "-" + damage, ChatColor.BrightRed, v.X, v.Y);
            Blood(map, v.X, v.Y);
            victim.StopRegen = true;
            victim.StopRegenTimer = GameLoop.Now;
            if (Spell(spellNum) is { } spell)
            {
                if (spell.StunDuration > 0)
                {
                    _spells.Stun(victim, spellNum);
                }

                if (spell.Duration > 0)
                {
                    OverTimeEffect.Add(victim.Dots, spellNum, owner.Slot, TargetType.Player, Stat.Sorcery, GameLoop.Now);
                }
            }
        }

        if (spellNum <= 0)
        {
            owner.PetAttackTimer = GameLoop.Now;
        }
    }

    /// <summary>Killing a non-PK's player (or pet) makes the owner a player killer.</summary>
    private void UpdatePk(ClientSession owner, ClientSession victim)
    {
        if (victim.Character!.PK == 0)
        {
            if (owner.Character!.PK == 0)
            {
                owner.Character.PK = 1;
                SendPlayerData(owner);
                _packets.PlayerMsg(owner, "You have been deemed a Player Killer!", ChatColor.BrightRed);
            }
        }
        else
        {
            _packets.PlayerMsg(owner, $"{victim.Name} has paid the price for being a Player Killer!", ChatColor.BrightRed);
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Pet attacks pet
    // ---------------------------------------------------------------------------------------------

    /// <summary>VB6 <c>CanPetAttackPet</c>.</summary>
    private bool CanAttackPet(ClientSession owner, ClientSession victim, bool isSpell)
    {
        if (!owner.IsPlaying || !victim.IsPlaying || victim.Map != owner.Map || victim.GettingMap)
        {
            return false;
        }

        if (!isSpell && (GameLoop.Now < owner.PetAttackTimer + 1000 || owner.PetSpellBufferSpell > 0))
        {
            return false;
        }

        var pet = PetOf(owner);
        var target = PetOf(victim);
        if (!isSpell && !Faces(pet.Dir, pet.X, pet.Y, target.X, target.Y))
        {
            return false;
        }

        return !MoralForbids(owner, victim) && target.Health > 0;
    }

    /// <summary>VB6 <c>TryPetAttackPet</c> (pet parry never succeeds: VB6 commented it out).</summary>
    private void TryAttackPet(ClientSession owner, ClientSession victim)
    {
        if (victim.Map != owner.Map || !HasLivePet(owner) || !HasLivePet(victim) || !CanAttackPet(owner, victim, isSpell: false))
        {
            return;
        }

        var target = PetOf(victim);
        if (PetDodges(victim))
        {
            ActionMsgAt(owner.Map, "Dodge!", ChatColor.Pink, target.X, target.Y);
            return;
        }

        var damage = VbRandom.Rand(1, Damage(owner));
        if (PetCrits(owner))
        {
            damage = PlayerStats.CLng(damage * 1.5);
            var pet = PetOf(owner);
            ActionMsgAt(owner.Map, "Critical!", ChatColor.BrightCyan, pet.X, pet.Y);
        }

        if (damage > 0)
        {
            AttackPet(owner, victim, damage);
        }
    }

    /// <summary>VB6 <c>PetAttackPet</c>. Kept: killing a non-PK's pet makes the owner a player killer.</summary>
    private void AttackPet(ClientSession owner, ClientSession victim, int damage, int spellNum = 0)
    {
        if (owner == victim || !HasLivePet(owner) || !HasLivePet(victim) || damage < 0)
        {
            return;
        }

        if (spellNum == 0)
        {
            AttackAnimation(owner);
        }

        owner.PetStopRegen = true;
        owner.PetStopRegenTimer = GameLoop.Now;
        var map = victim.Map;
        var target = PetOf(victim);
        if (spellNum > 0)
        {
            MapSound(map, target.X, target.Y, 5, spellNum);
        }

        ActionMsgAt(map, "-" + damage, ChatColor.BrightRed, target.X, target.Y);
        Blood(map, target.X, target.Y);

        if (damage >= target.Health)
        {
            _packets.PlayerMsg(victim, $"You have been killed by {owner.Name}'s {PetName(owner)}.", ChatColor.BrightRed);
            _packets.PlayerMsg(owner, $"Your pet has killed {victim.Name}.", ChatColor.BrightRed);

            // VB6 cleared everyone's target on the owner (who is still alive) and pets' targets on the owner as a
            // player; here pets targeting the dead pet lose it instead.
            foreach (var other in _sessions.PlayingOnMap(owner.Map))
            {
                if (other.PetTargetType == TargetType.Pet && other.PetTarget == victim.Slot)
                {
                    ClearTarget(other);
                }
            }

            UpdatePk(owner, victim);
            _packets.PlayerMsg(victim, $"Your {PetName(victim)} was killed by {owner.Name}'s {PetName(owner)}!", ChatColor.BrightRed);
            Release(victim);
        }
        else
        {
            target.Health -= damage;
            SendVital(victim, Vital.Hp);
            if (victim.PetTarget <= 0)
            {
                victim.PetTarget = owner.Slot;
                victim.PetTargetType = TargetType.Pet;
            }

            victim.PetStopRegen = true;
            victim.PetStopRegenTimer = GameLoop.Now;
            if (Spell(spellNum) is { StunDuration: > 0 })
            {
                Stun(victim, spellNum);
            }
        }

        owner.PetAttackTimer = GameLoop.Now;
    }

    /// <summary>VB6 <c>StunPet</c>.</summary>
    private void Stun(ClientSession owner, int spellNum)
    {
        if (HasLivePet(owner) && Spell(spellNum) is { StunDuration: > 0 } spell)
        {
            owner.PetStunDuration = spell.StunDuration;
            owner.PetStunTimer = GameLoop.Now;
            _packets.PlayerMsg(owner, $"Your {PetName(owner)} has been stunned.", ChatColor.BrightRed);
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Pet spells
    // ---------------------------------------------------------------------------------------------

    /// <summary>0 self, 1 self AoE, 2 targeted, 3 targeted AoE, 4 linear (VB6 SpellCastType).</summary>
    private static int CastType(SpellDefinition spell) =>
        spell.Range > 0 ? (spell.IsLinear ? 4 : spell.IsAoE ? 3 : 2) : spell.IsAoE ? 1 : 0;

    /// <summary>Mana, level and access checks shared by buffering and casting.</summary>
    private bool MeetsRequirements(ClientSession owner, SpellDefinition spell)
    {
        var pet = PetOf(owner);
        if (pet.Mana < spell.MpCost)
        {
            _packets.PlayerMsg(owner, $"Your {PetName(owner)} does not have enough mana!", ChatColor.BrightRed);
            return false;
        }

        if (spell.LevelReq > pet.Level)
        {
            _packets.PlayerMsg(owner, $"{PetName(owner)} must be level {spell.LevelReq} to cast this spell.", ChatColor.BrightRed);
            return false;
        }

        if (spell.AccessReq > owner.Access)
        {
            _packets.PlayerMsg(owner, "You must be an administrator for your pet to cast this spell.", ChatColor.BrightRed);
            return false;
        }

        if (CastType(spell) == 4)
        {
            _packets.PlayerMsg(owner, "Pets cannot use linear spells.", ChatColor.BrightRed);
            return false;
        }

        return true;
    }

    /// <summary>Where a pet spell target stands, or null if it is gone.</summary>
    private (int X, int Y)? TargetPosition(int map, int target, TargetType type) => type switch
    {
        TargetType.Player when _sessions[target] is { IsPlaying: true, Character: { } t } && t.Map == map => (t.X, t.Y),
        TargetType.Npc when target is >= 1 and <= GameConstants.MaxMapNpcs => (_npcs.On(map)[target].X, _npcs.On(map)[target].Y),
        TargetType.Pet when _sessions[target] is { IsPlaying: true, Character: { } t } && t.Map == map => (t.Pet.X, t.Pet.Y),
        _ => null,
    };

    private static bool IsDamage(SpellDefinition spell) => (SpellType)spell.Type is SpellType.DamageHp or SpellType.DamageMp;

    /// <summary>VB6 <c>BufferPetSpell</c>: checks the cast and starts the pet's cast timer.</summary>
    public void Buffer(ClientSession owner, int slot)
    {
        if (slot is < 1 or > GameConstants.MaxPetSpells || owner.Character is not { } c)
        {
            return;
        }

        var pet = c.Pet;
        var spellNum = pet.Spells[slot];
        if (Spell(spellNum) is not { } spell)
        {
            return;
        }

        if (owner.PetSpellCooldowns[slot] > GameLoop.Now)
        {
            _packets.PlayerMsg(owner, $"{PetName(owner)}'s Spell hasn't cooled down yet!", ChatColor.BrightRed);
            return;
        }

        if (!MeetsRequirements(owner, spell))
        {
            return;
        }

        var map = c.Map;
        var target = owner.PetTarget;
        var targetType = owner.PetTargetType;
        var buffered = true;
        if (CastType(spell) is 2 or 3)
        {
            // Kept: VB6 compared the cast type with the heal spell types, which always matched, so a pet without a
            // target aims at itself (its "does not have a target" message never showed).
            if (target <= 0)
            {
                target = owner.Slot;
                targetType = TargetType.Pet;
            }

            if (TargetPosition(map, target, targetType) is not { } p || !Combat.InRangeOf(spell.Range, pet.X, pet.Y, p.X, p.Y))
            {
                _packets.PlayerMsg(owner, $"Target not in range of {PetName(owner)}.", ChatColor.BrightRed);
                buffered = false;
            }
            else if (IsDamage(spell))
            {
                buffered = targetType switch
                {
                    TargetType.Player => CanAttackPlayer(owner, _sessions[target]!, isSpell: true),
                    TargetType.Npc => CanAttackNpc(owner, target, isSpell: true),
                    TargetType.Pet => CanAttackPet(owner, _sessions[target]!, isSpell: true),
                    _ => false,
                };
            }
        }

        if (!buffered)
        {
            SendClearSpellBuffer(owner);
            return;
        }

        _packets.Animation(map, spell.CastAnim, pet.X, pet.Y, TargetType.Pet, owner.Slot);
        ActionMsgAt(map, $"Casting {VbString.Trim(spell.Name)}!", ChatColor.BrightRed, pet.X, pet.Y);
        owner.PetSpellBufferSpell = slot;
        owner.PetSpellBufferTimer = GameLoop.Now;
        owner.PetSpellBufferTarget = target;
        owner.PetSpellBufferTargetType = targetType;
    }

    /// <summary>VB6 <c>PetCastSpell</c>. Pet spells use the spell's plain vital, without the owner's sorcery.</summary>
    private void Cast(ClientSession owner, int slot, int target, TargetType targetType)
    {
        if (owner.Character is not { } c || !c.Pet.Alive || Spell(c.Pet.Spells[slot]) is not { } spell)
        {
            return;
        }

        var spellNum = c.Pet.Spells[slot];
        if (!MeetsRequirements(owner, spell))
        {
            return;
        }

        var pet = c.Pet;
        var map = c.Map;
        var vital = spell.Vital;
        var type = (SpellType)spell.Type;
        var didCast = false;
        var castType = CastType(spell);

        switch (castType)
        {
            case 0:
                if (type is SpellType.HealHp or SpellType.HealMp)
                {
                    PetEffect(type == SpellType.HealHp ? Vital.Hp : Vital.Mp, increment: true, owner, vital, spellNum);
                    didCast = true;
                }

                break;

            case 1:
            case 3:
                (int X, int Y) centre = (pet.X, pet.Y);
                if (castType == 3)
                {
                    if (target == 0 || targetType == TargetType.None || TargetPosition(map, target, targetType) is not { } p)
                    {
                        return;
                    }

                    centre = p;
                    if (!Combat.InRangeOf(spell.Range, pet.X, pet.Y, p.X, p.Y))
                    {
                        // VB6 showed this but cast anyway (as for players, the cast is stopped here).
                        _packets.PlayerMsg(owner, $"{PetName(owner)}'s target not in range.", ChatColor.BrightRed);
                        SendClearSpellBuffer(owner);
                        return;
                    }
                }

                didCast = CastArea(owner, spell, spellNum, centre, target);
                break;

            case 2:
                if (target == 0 || targetType == TargetType.None)
                {
                    return;
                }

                if (TargetPosition(map, target, targetType) is not { } at || !Combat.InRangeOf(spell.Range, pet.X, pet.Y, at.X, at.Y))
                {
                    _packets.PlayerMsg(owner, $"Target is not in range of your {PetName(owner)}!", ChatColor.BrightRed);
                    SendClearSpellBuffer(owner);
                    return;
                }

                didCast = CastTargeted(owner, spell, spellNum, target, targetType, at);
                break;
        }

        if (didCast)
        {
            pet.Mana -= spell.MpCost;
            SendVital(owner, Vital.Mp);
            SendVital(owner, Vital.Hp);
            owner.PetSpellCooldowns[slot] = GameLoop.Now + (spell.CooldownTime * 1000L);
            ActionMsgAt(map, VbString.Trim(spell.Name) + "!", ChatColor.BrightRed, pet.X, pet.Y);
        }
    }

    private bool CastArea(ClientSession owner, SpellDefinition spell, int spellNum, (int X, int Y) centre, int target)
    {
        var map = owner.Map;
        var vital = spell.Vital;
        var type = (SpellType)spell.Type;
        switch (type)
        {
            case SpellType.DamageHp:
                foreach (var other in _sessions.PlayingOnMap(map).Where(o => o != owner).ToList())
                {
                    var oc = other.Character!;
                    if (Combat.InRangeOf(spell.AoE, centre.X, centre.Y, oc.X, oc.Y) && CanAttackPlayer(owner, other, isSpell: true) && owner.Slot != target)
                    {
                        _packets.Animation(map, spell.SpellAnim, oc.X, oc.Y, TargetType.Player, other.Slot);
                        AttackPlayer(owner, other, vital, spellNum);
                    }

                    if (oc.Pet.Alive && Combat.InRangeOf(spell.AoE, centre.X, centre.Y, oc.Pet.X, oc.Pet.Y) && CanAttackPet(owner, other, isSpell: true))
                    {
                        _packets.Animation(map, spell.SpellAnim, oc.Pet.X, oc.Pet.Y, TargetType.Pet, other.Slot);
                        AttackPet(owner, other, vital, spellNum);
                    }
                }

                var npcs = _npcs.On(map);
                for (var i = 1; i <= GameConstants.MaxMapNpcs; i++)
                {
                    var npc = npcs[i];
                    if (npc.IsAlive && npc.Vitals[(int)Vital.Hp] > 0 && Combat.InRangeOf(spell.AoE, centre.X, centre.Y, npc.X, npc.Y)
                        && CanAttackNpc(owner, i, isSpell: true))
                    {
                        _packets.Animation(map, spell.SpellAnim, npc.X, npc.Y, TargetType.Npc, i);
                        AttackNpc(owner, i, vital, spellNum);
                    }
                }

                return true;

            case SpellType.HealHp:
            case SpellType.HealMp:
            case SpellType.DamageMp:
                // Kept: like VB6 this reaches every player and pet in the area, friend or foe.
                var vitalType = type == SpellType.HealHp ? Vital.Hp : Vital.Mp;
                var increment = type != SpellType.DamageMp;
                foreach (var other in _sessions.PlayingOnMap(map).ToList())
                {
                    var oc = other.Character!;
                    if (Combat.InRangeOf(spell.AoE, centre.X, centre.Y, oc.X, oc.Y))
                    {
                        _spells.PlayerEffect(vitalType, increment, other, vital, spellNum);
                    }

                    if (oc.Pet.Alive && Combat.InRangeOf(spell.AoE, centre.X, centre.Y, oc.Pet.X, oc.Pet.Y))
                    {
                        PetEffect(vitalType, increment, other, vital, spellNum);
                    }
                }

                return true;

            default:
                return false;
        }
    }

    private bool CastTargeted(ClientSession owner, SpellDefinition spell, int spellNum, int target, TargetType targetType, (int X, int Y) at)
    {
        var map = owner.Map;
        var vital = spell.Vital;
        var type = (SpellType)spell.Type;
        if (type == SpellType.DamageHp)
        {
            if (vital <= 0)
            {
                return false;
            }

            switch (targetType)
            {
                case TargetType.Player when _sessions[target] is { } victim && owner != victim && CanAttackPlayer(owner, victim, isSpell: true):
                    _packets.Animation(map, spell.SpellAnim, at.X, at.Y, TargetType.Player, target);
                    AttackPlayer(owner, victim, vital, spellNum);
                    return true;
                case TargetType.Npc when CanAttackNpc(owner, target, isSpell: true):
                    _packets.Animation(map, spell.SpellAnim, at.X, at.Y, TargetType.Npc, target);
                    AttackNpc(owner, target, vital, spellNum);
                    return true;
                case TargetType.Pet when _sessions[target] is { } victim && CanAttackPet(owner, victim, isSpell: true):
                    _packets.Animation(map, spell.SpellAnim, at.X, at.Y, TargetType.Pet, target);
                    AttackPet(owner, victim, vital, spellNum);
                    return true;
                default:
                    return false;
            }
        }

        if (type is not (SpellType.DamageMp or SpellType.HealMp or SpellType.HealHp))
        {
            return false;
        }

        // VB6 never marked these casts as done, so pet heals and mana drains cost no mana and had no cooldown.
        var vitalType = type == SpellType.HealHp ? Vital.Hp : Vital.Mp;
        var increment = type != SpellType.DamageMp;
        switch (targetType)
        {
            case TargetType.Player when _sessions[target] is { } player:
                if (increment || CanAttackPlayer(owner, player, isSpell: true))
                {
                    _spells.PlayerEffect(vitalType, increment, player, vital, spellNum);
                    return true;
                }

                return false;
            case TargetType.Npc:
                if (!increment)
                {
                    if (!CanAttackNpc(owner, target, isSpell: true))
                    {
                        return false;
                    }

                    _spells.NpcEffect(vitalType, increment, map, target, vital, spellNum);
                    return true;
                }

                // Kept: a heal aimed at an NPC heals the caster's own pet.
                PetEffect(vitalType, increment, owner, vital, spellNum);
                return true;
            case TargetType.Pet when _sessions[target] is { } other && HasLivePet(other):
                if (!increment && !CanAttackPet(owner, other, isSpell: true))
                {
                    return false;
                }

                PetEffect(vitalType, increment, other, vital, spellNum);
                if (increment)
                {
                    // VB6 passed the heal amount as the vital here, which sent a broken packet.
                    SendVital(other, vitalType);
                }

                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// VB6 <c>SpellPet_Effect</c>. VB6 added mana heals to the pet's health; they restore mana here. (Heal over time
    /// on pets is not kept: VB6 recorded it but never ticked it.)
    /// </summary>
    private void PetEffect(Vital vital, bool increment, ClientSession owner, int amount, int spellNum)
    {
        if (!HasLivePet(owner) || Spell(spellNum) is not { } spell)
        {
            return;
        }

        var pet = PetOf(owner);
        var map = owner.Map;
        if (amount > 0)
        {
            var colour = increment ? (vital == Vital.Hp ? ChatColor.BrightGreen : ChatColor.BrightBlue) : ChatColor.Blue;
            _packets.Animation(map, spell.SpellAnim, pet.X, pet.Y, TargetType.Pet, owner.Slot);
            ActionMsgAt(map, (increment ? "+" : "-") + amount, colour, pet.X, pet.Y);
            MapSound(map, pet.X, pet.Y, 5, spellNum);
            if (vital == Vital.Hp)
            {
                pet.Health += increment ? amount : -amount;
            }
            else
            {
                pet.Mana += increment ? amount : -amount;
            }
        }

        pet.Health = Math.Min(pet.Health, pet.MaxHp);
        pet.Mana = Math.Min(pet.Mana, pet.MaxMp);
    }

    // ---------------------------------------------------------------------------------------------
    // Pet items (VB6 UseItem ITEM_TYPE_PET / ITEM_TYPE_PET_STATS)
    // ---------------------------------------------------------------------------------------------

    private readonly string[] StatItemNames = ["strength", "endurance", "intelligence", "agility", "willpower"];

    /// <summary>Using a pet item: summons the pet in Data1, or changes a pet stat (Data1 = what, Data2 0/1 = up/down, Data3 = amount).</summary>
    public void UseItem(ClientSession owner, int itemNum)
    {
        if (owner.Character is not { } c)
        {
            return;
        }

        var item = _content.Items[itemNum];
        for (var s = 1; s <= GameConstants.StatCount; s++)
        {
            if (PlayerStats.RawStat(owner, (Stat)s) < item.StatReq[s])
            {
                _packets.PlayerMsg(owner, "You do not meet the stat requirements to use this item.", ChatColor.BrightRed);
                return;
            }
        }

        if (PlayerStats.TotalLevel(owner) < item.LevelReq)
        {
            _packets.PlayerMsg(owner, "You do not meet the level requirement to use this item.", ChatColor.BrightRed);
            return;
        }

        if (owner.Access < item.AccessReq)
        {
            _packets.PlayerMsg(owner, "You do not meet the access requirement to use this item.", ChatColor.BrightRed);
            return;
        }

        if ((ItemType)item.Type == ItemType.Pet)
        {
            if (item.Data1 > 0)
            {
                Summon(owner, item.Data1);
            }
        }
        else if (!UsePetStatItem(owner, itemNum, item))
        {
            return;
        }

        _packets.Sound(owner, c.X, c.Y, 2, itemNum);
        owner.ItemUseTimer = GameLoop.Now;
    }

    private bool UsePetStatItem(ClientSession owner, int itemNum, ItemDefinition item)
    {
        var pet = PetOf(owner);
        if (!pet.Alive)
        {
            _packets.PlayerMsg(owner, "You do not have a pet summoned.", ChatColor.BrightRed);
            return false;
        }

        if (item.Data2 is not (0 or 1))
        {
            return true;
        }

        var up = item.Data2 == 0;

        // VB6 changed vitals by Data3 / max * 100 (a division by zero error when the max is 0).
        int Changed(int value, int max) => PlayerStats.CLng(value + ((up ? 1 : -1) * (item.Data3 / (double)max * 100)));
        switch (item.Data1)
        {
            case 0:
                if (pet.MaxHp == 0)
                {
                    return false;
                }

                if (up)
                {
                    pet.Health = Math.Min(Changed(pet.Health, pet.MaxHp), pet.MaxHp);
                    _inventory.Take(owner, itemNum, 0);
                    _packets.PlayerMsg(owner, $"Your pet's health has increased to {pet.Health}!", ChatColor.Green);
                }
                else
                {
                    if (pet.Health == 0)
                    {
                        _packets.PlayerMsg(owner, "You can't decrease your pet's health!", ChatColor.Red);
                        return false;
                    }

                    pet.Health = Changed(pet.Health, pet.MaxHp);
                    if (pet.Health <= 0)
                    {
                        Release(owner);
                    }

                    _inventory.Take(owner, itemNum, 0);
                    _packets.PlayerMsg(owner, $"Your pet's health has decreased to {pet.Health}!", ChatColor.Red);
                }

                break;
            case 1:
                if (pet.MaxMp == 0)
                {
                    return false;
                }

                pet.Mana = up ? Math.Min(Changed(pet.Mana, pet.MaxMp), pet.MaxMp) : Math.Max(Changed(pet.Mana, pet.MaxMp), 0);
                _inventory.Take(owner, itemNum, 0);
                _packets.PlayerMsg(owner, $"Your pet's mana has {(up ? "increased" : "decreased")} to {pet.Mana}!", up ? ChatColor.Green : ChatColor.Red);
                break;
            case 2:
                if (pet.MaxHp == 0)
                {
                    return false;
                }

                pet.MaxHp = Changed(pet.MaxHp, pet.MaxHp);
                _inventory.Take(owner, itemNum, 0);
                _packets.PlayerMsg(owner, $"Your pet's max health has {(up ? "increased" : "decreased")} to {pet.MaxHp}!", up ? ChatColor.Green : ChatColor.Red);
                break;
            case 3:
                if (pet.MaxMp == 0)
                {
                    return false;
                }

                pet.MaxMp = Changed(pet.MaxMp, pet.MaxMp);
                _inventory.Take(owner, itemNum, 0);
                _packets.PlayerMsg(owner, $"Your pet's maximum mana has {(up ? "increased" : "decreased")} to {pet.MaxMp}!", up ? ChatColor.Green : ChatColor.Red);
                break;
            case >= 4 and <= 8:
                var stat = item.Data1 - 3;
                pet.Stats[stat] = up ? pet.Stats[stat] + item.Data3 : Math.Max(pet.Stats[stat] - item.Data3, 0);
                _inventory.Take(owner, itemNum, 0);
                _packets.PlayerMsg(owner, $"Your pet's {StatItemNames[stat - 1]} has {(up ? "increased" : "decreased")} to {pet.Stats[stat]}!", up ? ChatColor.Green : ChatColor.Red);
                break;
        }

        return true;
    }

    // ---------------------------------------------------------------------------------------------
    // Owner commands (VB6 HandlePetMove, HandleSetPetBehaviour)
    // ---------------------------------------------------------------------------------------------

    /// <summary>VB6 <c>HandlePetMove</c>: clicking a tile picks a target (owner = follow) or a spot to walk to.</summary>
    public void Command(ClientSession owner, int x, int y)
    {
        var c = owner.Character!;
        var map = _content.Maps[c.Map];
        if (x < 0 || x > map.MaxX || y < 0 || y > map.MaxY)
        {
            return;
        }

        var petName = PetName(owner);
        for (var i = 1; i <= _sessions.HighIndex; i++)
        {
            if (_sessions[i] is not { IsPlaying: true, Character: { } oc } other || oc.Map != c.Map)
            {
                continue;
            }

            if (oc.X == x && oc.Y == y)
            {
                var targeted = owner.PetTargetType == TargetType.Player && owner.PetTarget == i;
                if (other == owner)
                {
                    if (targeted)
                    {
                        ClearTarget(owner);
                        owner.PetBehaviour = GoToBehaviour;
                        owner.PetGoToX = x;
                        owner.PetGoToY = y;
                        _packets.PlayerMsg(owner, "Your pet is no longer following you.", ChatColor.BrightRed);
                    }
                    else
                    {
                        owner.PetTarget = i;
                        owner.PetTargetType = TargetType.Player;
                        owner.PetBehaviour = FollowBehaviour;
                        _packets.PlayerMsg(owner, $"Your {petName} is now following you.", ChatColor.Blue);
                    }
                }
                else if (targeted)
                {
                    ClearTarget(owner);
                    _packets.PlayerMsg(owner, $"Your pet is no longer targetting {other.Name}.", ChatColor.BrightRed);
                }
                else
                {
                    owner.PetTarget = i;
                    owner.PetTargetType = TargetType.Player;
                    _packets.PlayerMsg(owner, $"Your pet is now targetting {other.Name}.", ChatColor.BrightRed);
                }

                return;
            }

            if (oc.Pet.Alive && other != owner && oc.Pet.X == x && oc.Pet.Y == y)
            {
                var otherPet = VbString.Trim(oc.Pet.Name);
                if (owner.PetTargetType == TargetType.Pet && owner.PetTarget == i)
                {
                    ClearTarget(owner);
                    _packets.PlayerMsg(owner, $"Your pet is no longer targetting {other.Name}'s {otherPet}.", ChatColor.BrightRed);
                }
                else
                {
                    owner.PetTarget = i;
                    owner.PetTargetType = TargetType.Pet;
                    _packets.PlayerMsg(owner, $"Your pet is now targetting {other.Name}'s {otherPet}.", ChatColor.BrightRed);
                }

                return;
            }
        }

        var npcs = _npcs.On(c.Map);
        for (var i = 1; i <= GameConstants.MaxMapNpcs; i++)
        {
            if (!npcs[i].IsAlive || npcs[i].X != x || npcs[i].Y != y)
            {
                continue;
            }

            var npcName = _npcs.Name(npcs[i]);
            if (owner.PetTarget == i && owner.PetTargetType == TargetType.Npc)
            {
                ClearTarget(owner);
                _packets.PlayerMsg(owner, $"Your {petName}'s target is no longer a {npcName}!", ChatColor.BrightRed);
            }
            else
            {
                owner.PetTarget = i;
                owner.PetTargetType = TargetType.Npc;
                _packets.PlayerMsg(owner, $"Your {petName}'s target is now a {npcName}!", ChatColor.BrightRed);
            }

            return;
        }

        owner.PetBehaviour = GoToBehaviour;
        owner.PetGoToX = x;
        owner.PetGoToY = y;
        _packets.PlayerMsg(owner, $"Your {petName} is moving to {x},{y}.", ChatColor.Blue);
    }

    /// <summary>
    /// VB6 <c>HandleSetPetBehaviour</c>. "Do nothing" makes the pet follow its owner; VB6 set the target to player
    /// slot 1 instead of the owner, so such a pet attacked whoever was in slot 1.
    /// </summary>
    public void SetBehaviour(ClientSession owner, int behaviour)
    {
        var pet = PetOf(owner);
        if (pet.Alive)
        {
            pet.AttackBehaviour = behaviour;
        }

        if (pet.AttackBehaviour == DoNothing)
        {
            owner.PetTarget = owner.Slot;
            owner.PetTargetType = TargetType.Player;
            owner.PetBehaviour = FollowBehaviour;
        }
    }
}
