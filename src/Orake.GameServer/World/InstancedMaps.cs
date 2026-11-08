using Orake.GameServer.Features;
using Orake.GameServer.Networking;

namespace Orake.GameServer.World;

/// <summary>
/// Instanced maps (VB6 modInstanced and the instanced-map warp of PlayerMove / PartyWarp).
/// <para>
/// VB6 marked a warp tile as instanced by setting bit 24 of its map number and copied the map above MAX_MAPS
/// (<c>CreateInstance</c>). Those copies were unusable: <c>PlayerMove</c> refused to move anyone on a map above
/// MAX_MAPS, and supporting them would mean growing every per-map array. Such warps go to the original map instead
/// (the whole party, as in VB6 <c>PartyWarp</c>). The dungeon copies VB6 actually used are the group warp tiles
/// (maps 301-500), handled by the group warp feature.
/// </para>
/// </summary>
public sealed class InstancedMapService
{
    /// <summary>VB6 <c>INSTANCED_MAP_MASK</c> (1 &lt;&lt; 24).</summary>
    public const int InstancedMapMask = 1 << 24;
    public const int MapNumberMask = InstancedMapMask - 1;

    private readonly Combat _combat;
    private readonly WorldFeature _world;

    public InstancedMapService(Combat combat, WorldFeature world)
    {
        _combat = combat;
        _world = world;
        world.WarpTileOverride = InstancedWarp;
    }

    /// <summary>VB6 <c>InInstanceMap</c>: maps 301-500 hold group-warp copies; players logging in on one start over at map 4.</summary>
    public static bool IsGroupInstanceMap(int map) => map is > 300 and <= 500;

    private bool InstancedWarp(ClientSession session, Orake.Common.Game.MapTile tile)
    {
        if ((tile.Data1 & InstancedMapMask) == 0)
        {
            return false;
        }

        var map = tile.Data1 & MapNumberMask;
        var party = _combat.PartyOf?.Invoke(session) ?? [];
        foreach (var member in party.Count > 0 ? party.ToList() : [session])
        {
            _world.Warp(member, map, tile.Data2, tile.Data3);
        }

        return true;
    }
}
