using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Protocol;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.Core.Features;

/// <summary>NPC definitions and the NPCs on our map: spawns, moves, attacks, vitals and deaths.</summary>
/// <remarks>
/// UpdateNpc is read with the server's <see cref="NpcDefinition"/> layout. The VB6 client's own <c>NpcRec</c> lacked
/// <c>Animated</c> and had 18 <c>Stat_Req</c> bytes instead of 15; the record was the same length, so VB6 misread
/// <c>Stage2Npc2</c> and the stat requirements (hence its "no idea why Slayer is 18" check). That bug is not kept.
/// </remarks>
public sealed class NpcFeature(GameClient client) : ClientFeature(client)
{
    /// <summary>A map NPC slot died (NpcDead); the slot is already cleared.</summary>
    public event Action<int>? NpcDied;

    /// <summary>A map NPC swung at something (NpcAttack); the attack animation starts.</summary>
    public event Action<int>? NpcAttacked;

    public override void Register()
    {
        ContentRecords.LoadCached(Client, DataRevision.Npc, State.Npcs);
        Client.World.MapChanging += State.MapNpcs.ClearAll;
        Events.MapLoaded += State.MapNpcs.UpdateHighIndex;

        Handle(ServerPacket.UpdateNpc, r => ContentRecords.Read(Client, r, DataRevision.Npc, State.Npcs));
        Handle(ServerPacket.MapNpcData, HandleMapNpcData);
        Handle(ServerPacket.SpawnNpc, HandleSpawnNpc);
        Handle(ServerPacket.NpcMove, HandleNpcMove);
        Handle(ServerPacket.NpcDir, HandleNpcDir);
        Handle(ServerPacket.NpcAttack, HandleNpcAttack);
        Handle(ServerPacket.NpcDead, HandleNpcDead);
        Handle(ServerPacket.MapNpcVitals, HandleMapNpcVitals);
    }

    /// <summary>The definition of the NPC in a map slot, or null when the slot is empty.</summary>
    public NpcDefinition? DefinitionAt(int slot) =>
        State.MapNpcs.At(slot) is { Num: > 0 and <= MaxNpcs } npc ? State.Npcs[npc.Num] : null;

    // ---- Handlers ----

    private void HandleMapNpcData(PacketReader r)
    {
        for (var i = 1; i <= MaxMapNpcs; i++)
        {
            var npc = State.MapNpcs[i];
            npc.Num = r.ReadInt32();
            npc.X = r.ReadByte();
            npc.Y = r.ReadByte();
            npc.Dir = (Direction)r.ReadByte();
            npc.Vitals[(int)Vital.Hp] = r.ReadInt32();
        }
    }

    /// <summary>VB6 HandleSpawnNpc: unlike MapNpcData, the position and direction are longs here.</summary>
    private void HandleSpawnNpc(PacketReader r)
    {
        if (State.MapNpcs.At(r.ReadInt32()) is not { } npc)
        {
            return;
        }

        npc.Num = r.ReadInt32();
        npc.X = r.ReadInt32();
        npc.Y = r.ReadInt32();
        npc.Dir = (Direction)r.ReadInt32();
        npc.XOffset = 0;
        npc.YOffset = 0;
        npc.Moving = 0;
        State.MapNpcs.UpdateHighIndex();
    }

    private void HandleNpcMove(PacketReader r)
    {
        if (State.MapNpcs.At(r.ReadInt32()) is not { } npc)
        {
            return;
        }

        npc.X = r.ReadByte();
        npc.Y = r.ReadByte();
        npc.Dir = (Direction)r.ReadByte();
        npc.Moving = (MovementType)r.ReadByte();
        npc.XOffset = 0;
        npc.YOffset = 0;
        switch (npc.Dir)
        {
            case Direction.Up:
                npc.YOffset = WorldFeature.TileSize;
                break;
            case Direction.Down:
                npc.YOffset = -WorldFeature.TileSize;
                break;
            case Direction.Left:
                npc.XOffset = WorldFeature.TileSize;
                break;
            case Direction.Right:
                npc.XOffset = -WorldFeature.TileSize;
                break;
        }
    }

    private void HandleNpcDir(PacketReader r)
    {
        if (State.MapNpcs.At(r.ReadInt32()) is not { } npc)
        {
            return;
        }

        npc.Dir = (Direction)r.ReadByte();
        npc.XOffset = 0;
        npc.YOffset = 0;
        npc.Moving = 0;
    }

    private void HandleNpcAttack(PacketReader r)
    {
        var slot = r.ReadInt32();
        if (State.MapNpcs.At(slot) is not { } npc)
        {
            return;
        }

        npc.Attacking = true;
        npc.AttackTimer = Environment.TickCount64;
        NpcAttacked?.Invoke(slot);
    }

    private void HandleNpcDead(PacketReader r)
    {
        var slot = r.ReadInt32();
        if (State.MapNpcs.At(slot) is null)
        {
            return;
        }

        // One-press attack stops when the target dies. (VB6 compared only the slot, not the target type.)
        if (State.Combat.Target == slot && State.Combat.TargetType == TargetType.Npc)
        {
            State.Combat.AutoAttack = false;
        }

        State.MapNpcs.Clear(slot);
        NpcDied?.Invoke(slot);
    }

    private void HandleMapNpcVitals(PacketReader r)
    {
        if (State.MapNpcs.At(r.ReadInt32()) is not { } npc)
        {
            return;
        }

        for (var v = 1; v <= VitalCount; v++)
        {
            npc.Vitals[v] = r.ReadInt32();
        }
    }
}
