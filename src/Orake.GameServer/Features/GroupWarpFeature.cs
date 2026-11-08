using Orake.Common.Game;
using Orake.Common.Persistence;
using Orake.GameServer.Content;
using Orake.GameServer.Networking;
using Orake.GameServer.World;

namespace Orake.GameServer.Features;

/// <summary>
/// The "G warp" tiles (<see cref="TileType.GuildWarp"/> and <see cref="TileType.GuildCreateWarp"/>, VB6
/// <c>TILE_TYPE_GWARP</c>/<c>TILE_TYPE_GCWARP</c> and <c>GWarp</c>). Despite the enum names they have nothing to
/// do with guilds: they copy the target map onto a free dungeon map (301-400, or 401-500 when already on one) and
/// warp the player, or their whole party once everyone stands on the tile. The second kind first requires the
/// current map to be cleared of NPCs.
/// </summary>
public sealed class GroupWarpFeature : IGameFeature
{
    private readonly GameContent _content;
    private readonly GameWorld _world;
    private readonly ClientSessions _sessions;
    private readonly GamePackets _packets;
    private readonly NpcService _npcs;
    private readonly MapItemService _mapItems;
    private readonly Combat _combat;
    private readonly WorldFeature _worldFeature;

    public GroupWarpFeature(
        GameContent content,
        GameWorld world,
        ClientSessions sessions,
        GamePackets packets,
        NpcService npcs,
        MapItemService mapItems,
        Combat combat,
        WorldFeature worldFeature)
    {
        _content = content;
        _world = world;
        _sessions = sessions;
        _packets = packets;
        _npcs = npcs;
        _mapItems = mapItems;
        _combat = combat;
        _worldFeature = worldFeature;
        worldFeature.TileHandlers[TileType.GuildWarp] = (session, tile, _) => GroupWarp(session, tile, checkNpcs: false);
        worldFeature.TileHandlers[TileType.GuildCreateWarp] = (session, tile, _) => GroupWarp(session, tile, checkNpcs: true);
    }

    public void Register(ClientPacketRouter router)
    {
    }

    /// <summary>VB6 <c>GWarp</c>. The tile always counts as a move.</summary>
    private bool GroupWarp(ClientSession session, MapTile tile, bool checkNpcs)
    {
        var c = session.Character!;
        int curMap = c.Map, curX = c.X, curY = c.Y;
        var party = _combat.PartyOf?.Invoke(session) ?? [];

        if (checkNpcs && _npcs.On(curMap).Skip(1).Any(n => n.Num > 0))
        {
            _packets.PlayerMsg(session, "You must defeat all monsters in this area to continue.", ChatColor.BrightRed);
            return true;
        }

        var (first, last) = curMap is > 300 and <= 400 ? (401, 500) : (301, 400);
        var target = 0;
        for (var map = first; map <= last && map < _content.Maps.Length; map++)
        {
            if (!_sessions.PlayingOnMap(map).Any())
            {
                target = map;
                break;
            }
        }

        if (target is <= 0 or > GameConstants.MaxMaps)
        {
            return true;
        }

        var travellers = party.Count > 0
            ? party.Where(m => m.IsPlaying && !m.InDeath && m.Map == curMap).ToList()
            : [session];
        if (party.Count > 0 && travellers.Any(m => m != session && (m.Character!.X != curX || m.Character.Y != curY)))
        {
            _packets.PlayerMsg(session, "Everyone in your party must step on the tile to continue.", ChatColor.BrightRed);
            return true;
        }

        CopyMap(tile.Data1, target);
        if (!travellers.Contains(session))
        {
            travellers.Add(session);
        }

        foreach (var member in travellers)
        {
            _worldFeature.Warp(member, target, tile.Data2, tile.Data3);
        }

        return true;
    }

    /// <summary>VB6 <c>CopyMap</c>: replaces a map with a copy of another, with fresh NPCs and items.</summary>
    private void CopyMap(int from, int to)
    {
        if (from is <= 0 or > GameConstants.MaxMaps || to is <= 0 or > GameConstants.MaxMaps
            || from >= _content.Maps.Length || to >= _content.Maps.Length)
        {
            return;
        }

        _content.Maps[to] = Vb6Binary.Read<MapDefinition>(Vb6Binary.Write(_content.Maps[from]));
        var npcs = _npcs.On(to);
        for (var slot = 1; slot <= GameConstants.MaxMapNpcs; slot++)
        {
            if (npcs[slot].Num > 0)
            {
                _npcs.Remove(to, slot, startRespawnTimer: false);
            }
        }

        _world.RebuildMap(to);
        _mapItems.ResetMap(to);
        _npcs.SpawnMap(to);
    }
}
