using Orake.Client.Core.State;
using Orake.Common.Game;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.Input;

/// <summary>What VB6 <c>CanMove</c> decided for the direction being held.</summary>
/// <param name="CanMove">Step onto the next tile.</param>
/// <param name="SendDir">The way is blocked but we turned: tell the server our new direction (VB6 <c>SendPlayerDir</c>).</param>
/// <param name="RequestNewMap">We are on the map edge and there is a map that way (VB6 <c>SendPlayerRequestNewMap</c>).</param>
public readonly record struct StepCheck(bool CanMove, bool SendDir, bool RequestNewMap);

/// <summary>
/// The client-side movement and attack checks from VB6 modGameLogic (<c>CanMove</c>'s direction part,
/// <c>CheckDirection</c>, <c>isDirBlocked</c>, and the "what is in front of us" part of <c>CheckAttack</c>), written
/// against <see cref="ClientState"/> so they can be tested without a window. The server checks everything again.
/// </summary>
public static class MovementRules
{
    /// <summary>VB6 <c>MAX_PVP_LEVEL</c>: players more levels apart than this don't block each other.</summary>
    public const int MaxPvpLevel = 15;

    /// <summary>VB6 NPC behaviours that one-press attack stops on.</summary>
    public const byte BehaviourFriendly = 2, BehaviourShopkeeper = 3, BehaviourDmTrainer = 5;

    /// <summary>VB6 <c>isDirBlocked(Tile.DirBlock, Dir + 1)</c>: bit (direction + 1) of the tile's direction block.</summary>
    public static bool IsDirBlocked(byte dirBlock, Direction direction) => (dirBlock & (1 << ((int)direction + 1))) != 0;

    /// <summary>The tile one step from (x, y).</summary>
    public static (int X, int Y) Step(int x, int y, Direction direction) => direction switch
    {
        Direction.Up => (x, y - 1),
        Direction.Down => (x, y + 1),
        Direction.Left => (x - 1, y),
        _ => (x + 1, y),
    };

    /// <summary>
    /// The direction part of VB6 <c>CanMove</c>: faces <paramref name="direction"/>, then either allows the step,
    /// reports a blocked step (with <see cref="StepCheck.SendDir"/> when we turned), or at the map edge asks for the
    /// neighbouring map when there is one. <paramref name="walkThroughPlayers"/> is VB6's Alt-without-Shift.
    /// </summary>
    public static StepCheck CheckStep(ClientState state, Direction direction, bool walkThroughPlayers, Action? thresholdCrossed = null, bool collisionDisabled = false)
    {
        if (state.Me is not { } me)
        {
            return default;
        }

        var previous = me.Dir;
        me.Dir = direction;
        var map = state.Map;
        var (neighbour, insideEdge) = direction switch
        {
            Direction.Up => (map.Up, me.Y > (map.Up > 0 ? 1 : 0)),
            Direction.Down => (map.Down, me.Y < map.MaxY - (map.Down > 0 ? 1 : 0)),
            Direction.Left => (map.Left, me.X > (map.Left > 0 ? 1 : 0)),
            _ => (map.Right, me.X < map.MaxX - (map.Right > 0 ? 1 : 0)),
        };

        if (!insideEdge)
        {
            return new StepCheck(false, false, neighbour > 0);
        }

        if (!collisionDisabled && CheckDirection(state, direction, walkThroughPlayers, thresholdCrossed))
        {
            return new StepCheck(false, previous != direction, false);
        }

        return new StepCheck(true, false, false);
    }

    /// <summary>
    /// VB6 <c>CheckDirection</c>: true when the step is blocked by a direction block, a blocked/resource tile, a skill
    /// door we lack the level for, a closed event, an NPC (by its size, VB6 <c>TailleFX</c>...), or (off safe maps) a
    /// player within PvP level range. A threshold tile never blocks and ends the checks, as in VB6.
    /// </summary>
    public static bool CheckDirection(ClientState state, Direction direction, bool walkThroughPlayers, Action? thresholdCrossed = null)
    {
        if (state.Me is not { } me)
        {
            return false;
        }

        var map = state.Map;
        if (me.X < 0 || me.X > map.MaxX || me.Y < 0 || me.Y > map.MaxY)
        {
            return false;
        }

        if (IsDirBlocked(map.Tiles[me.X, me.Y].DirBlock, direction))
        {
            return true;
        }

        var (x, y) = Step(me.X, me.Y, direction);
        if (x < 0 || x > map.MaxX || y < 0 || y > map.MaxY)
        {
            return false;
        }

        var tile = map.Tiles[x, y];
        switch ((TileType)tile.Type)
        {
            case TileType.Blocked:
            case TileType.Resource:
                return true;
            case TileType.Threshold:
                thresholdCrossed?.Invoke();
                return false;
            case TileType.SkillDoor:
                if (tile.Data1 is >= 1 and <= StatCount && me.Stats[tile.Data1] < tile.Data2)
                {
                    return true;
                }

                break;
            case TileType.Event:
                if (tile.Data1 is >= 1 and <= MaxEvents && state.Events.Definitions[tile.Data1].WalkThrough == 0
                    && state.Items.EventOpen[tile.Data1] == 0)
                {
                    return true;
                }

                break;
        }

        // NPCs, by their size in tiles.
        var npcs = state.MapNpcs;
        for (var i = 1; i <= npcs.HighIndex; i++)
        {
            var npc = npcs[i];
            if (npc.Num is < 1 or > MaxNpcs)
            {
                continue;
            }

            var (sizeX, sizeY) = NpcSize(state.Npcs[npc.Num], npc.Dir);
            if (sizeX == 1 && sizeY == 1)
            {
                if (npc.X == me.X && npc.Y == me.Y)
                {
                    return false; // standing in an NPC: let us walk out
                }

                if (npc.X == x && npc.Y == y)
                {
                    return true;
                }
            }
            else
            {
                if (Covers(npc.X, npc.Y, me.X, me.Y, sizeX, sizeY))
                {
                    return false;
                }

                if (Covers(npc.X, npc.Y, x, y, sizeX, sizeY))
                {
                    return true;
                }
            }
        }

        if (map.Moral == (byte)MapMoral.Safe || walkThroughPlayers)
        {
            return false;
        }

        // Players, unless the level gap makes PvP impossible.
        for (var i = 1; i <= MaxPlayers; i++)
        {
            var other = state.Players[i];
            if (!other.IsPlaying || other.Map != me.Map || other.Invisible || other.X != x || other.Y != y)
            {
                continue;
            }

            if (map.Moral != (byte)MapMoral.NpcSingle && Math.Abs(other.Level - me.Level) <= MaxPvpLevel)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>An NPC's size in tiles for its facing (VB6 <c>TailleFX/FY</c> front, <c>TaillePX/PY</c> side).</summary>
    public static (int X, int Y) NpcSize(NpcDefinition npc, Direction dir) =>
        dir is Direction.Up or Direction.Down ? (npc.TailleFX, npc.TailleFY) : (npc.TaillePX, npc.TaillePY);

    /// <summary>VB6's NPC footprint test: the NPC's tile is within half its size of (x, y).</summary>
    private static bool Covers(int npcX, int npcY, int x, int y, int sizeX, int sizeY) =>
        npcX >= x - (sizeX * 0.5) && npcX <= x + (sizeX * 0.5) && npcY >= y - (sizeY * 0.5) && npcY <= y + (sizeY * 0.5);

    /// <summary>
    /// The first half of VB6 <c>CheckAttack</c>: whether one-press attack (<c>AutoAttack</c>) must stop because there is
    /// nothing we can hit: a friendly/shop/trainer NPC in front, a resource we can't harvest (exhausted, wrong tool,
    /// too low a level, full inventory), no target and nothing in front, or a target out of reach.
    /// </summary>
    /// <remarks>VB6 read the slayer requirement from <c>Stat_Req(18)</c>; the port's stat arrays end at Slayer (15), which is used.</remarks>
    public static bool ShouldStopAutoAttack(ClientState state)
    {
        if (state.Me is not { } me)
        {
            return true;
        }

        var (frontX, frontY) = Step(me.X, me.Y, me.Dir);
        var map = state.Map;
        var frontOnMap = frontX >= 0 && frontY >= 0 && frontX <= map.MaxX && frontY <= map.MaxY;

        // the resource node in front
        var resourceNode = 0;
        var resources = state.MapResources;
        for (var i = 1; i <= resources.Count && i < resources.Nodes.Length; i++)
        {
            if (resources.Nodes[i].X == frontX && resources.Nodes[i].Y == frontY)
            {
                resourceNode = i;
                break;
            }
        }

        var npcInFront = NpcInFront(state, me);
        if (npcInFront > 0 && IsPeaceful(state, state.MapNpcs[npcInFront].Num))
        {
            return true;
        }

        if (resourceNode > 0 && !HasFreeInventorySlot(state))
        {
            return true;
        }

        var combat = state.Combat;
        var weapon = state.Items.Item(state.Items.EquipmentOf(state.MyIndex, EquipmentSlot.Weapon));
        bool CannotHarvest()
        {
            if (resources.Nodes[resourceNode].State > 0 || weapon is null || !frontOnMap)
            {
                return true;
            }

            var resourceNum = map.Tiles[frontX, frontY].Data1;
            if (resourceNum is < 1 or > MaxResources)
            {
                return true;
            }

            var resource = state.Resources[resourceNum];
            return resource.ToolRequired != weapon.Data3 || me.Stats[ResourceStat(resource.ResourceType)] < resource.LevelReq;
        }

        if (combat.Target == 0)
        {
            if (resourceNode > 0)
            {
                return CannotHarvest();
            }

            // An NPC in front that isn't peaceful keeps attacking; nothing (or a player) stops it.
            return npcInFront == 0;
        }

        if (resourceNode > 0 && CannotHarvest())
        {
            return true;
        }

        switch (combat.TargetType)
        {
            case TargetType.Player:
                return combat.Target != state.MyIndex;
            case TargetType.Npc:
                if (state.MapNpcs.At(combat.Target) is not { Num: >= 1 and <= MaxNpcs } target)
                {
                    return true;
                }

                if (IsPeaceful(state, target.Num) && resourceNode == 0)
                {
                    return true;
                }

                if (weapon is not null)
                {
                    if (weapon.Range > 0)
                    {
                        if (!IsInRange(weapon.Range, me.X, me.Y, target.X, target.Y))
                        {
                            return true;
                        }
                    }
                    else if (npcInFront == 0 && resourceNode == 0)
                    {
                        return true;
                    }
                }
                else if (npcInFront == 0)
                {
                    return true;
                }

                var slayer = state.Npcs[target.Num].StatReq[(int)Stat.Slayer];
                return slayer > 0 && me.Stats[(int)Stat.Slayer] < slayer;
            default:
                return true;
        }
    }

    /// <summary>The map NPC in front of us, taking big NPCs' size into account (VB6 <c>CheckAttack</c>'s "isinfront").</summary>
    public static int NpcInFront(ClientState state, ClientPlayer me)
    {
        var (frontX, frontY) = Step(me.X, me.Y, me.Dir);
        for (var i = 1; i <= MaxMapNpcs; i++)
        {
            var npc = state.MapNpcs[i];
            if (npc.Num is < 1 or > MaxNpcs)
            {
                continue;
            }

            if (npc.X == frontX && npc.Y == frontY)
            {
                return i;
            }

            var (sizeX, sizeY) = NpcSize(state.Npcs[npc.Num], npc.Dir);
            if (sizeX <= 1 && sizeY <= 1)
            {
                continue;
            }

            var inFront = me.Dir switch
            {
                Direction.Up => npc.Y <= me.Y - (sizeY * 0.5) && me.Y - npc.Y <= sizeY && me.X >= npc.X - (sizeX * 0.5) && me.X <= npc.X + (sizeX * 0.5),
                Direction.Down => npc.Y >= me.Y + (sizeY * 0.5) && npc.Y - me.Y <= sizeY && me.X >= npc.X - (sizeX * 0.5) && me.X <= npc.X + (sizeX * 0.5),
                Direction.Left => npc.X <= me.X - (sizeX * 0.5) && me.X - npc.X <= sizeX && me.Y >= npc.Y - (sizeY * 0.5) && me.Y <= npc.Y + (sizeY * 0.5),
                _ => npc.X >= me.X + (sizeX * 0.5) && npc.X - me.X <= sizeX && me.Y >= npc.Y - (sizeY * 0.5) && me.Y <= npc.Y + (sizeY * 0.5),
            };
            if (inFront)
            {
                return i;
            }
        }

        return 0;
    }

    /// <summary>VB6 <c>isInRange</c>: straight-line distance (VB6 assigned <c>Sqr</c> to a Long, rounding half to even).</summary>
    public static bool IsInRange(int range, int x1, int y1, int x2, int y2) =>
        (long)Math.Round(Math.Sqrt(((x1 - x2) * (x1 - x2)) + ((y1 - y2) * (y1 - y2))), MidpointRounding.ToEven) <= range;

    /// <summary>VB6 <c>GetResourceStatType</c>: the skill a resource type trains.</summary>
    public static int ResourceStat(byte resourceType) => resourceType switch
    {
        1 => (int)Stat.Woodcutting,
        2 => (int)Stat.Mining,
        3 => (int)Stat.Fishing,
        5 => (int)Stat.Gathering,
        6 => (int)Stat.Dungeon,
        7 => (int)Stat.Slayer,
        _ => 0,
    };

    /// <summary>VB6 <c>CheckAttack</c>'s attack speed: the weapon's speed, or 1000 ms unarmed.</summary>
    public static int AttackSpeed(ClientState state) =>
        state.Items.Item(state.Items.EquipmentOf(state.MyIndex, EquipmentSlot.Weapon)) is { } weapon ? weapon.Speed : 1000;

    private static bool IsPeaceful(ClientState state, int npcNum) =>
        npcNum is >= 1 and <= MaxNpcs && state.Npcs[npcNum].Behaviour is BehaviourFriendly or BehaviourShopkeeper or BehaviourDmTrainer;

    private static bool HasFreeInventorySlot(ClientState state)
    {
        for (var i = 1; i <= MaxPlayerInventory; i++)
        {
            if (state.Items.Inventory[i].ItemNum == 0)
            {
                return true;
            }
        }

        return false;
    }
}
