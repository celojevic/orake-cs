using Orake.Common.Game;
using Orake.Common.Protocol;
using Orake.Common.Text;
using Orake.GameServer.Content;
using Orake.GameServer.Networking;

namespace Orake.GameServer.World;

/// <summary>An item lying on a map (VB6 <c>MapItemRec</c>).</summary>
public sealed class MapItem
{
    public int ItemNum;
    public int Value;
    public byte X;
    public byte Y;
    /// <summary>Only this character may pick it up until <see cref="OwnerUntil"/>; empty = anyone.</summary>
    public string Owner = string.Empty;
    public long OwnerUntil;
    public bool CanDespawn;
    public long DespawnAt;
    private RandomItemStats? _randomStats;

    public bool IsEmpty => ItemNum == 0;

    /// <summary>
    /// Created on first use. Every map has 500 item slots, mostly empty, so they don't each carry a stats record.
    /// </summary>
    public RandomItemStats RandomStats => _randomStats ??= new RandomItemStats { Prefix = BlankName, Suffix = BlankName };

    private static readonly string BlankName = VbString.ToFixed(string.Empty, GameConstants.NameLength);

    public void Clear()
    {
        ItemNum = 0;
        Value = 0;
        X = 0;
        Y = 0;
        Owner = string.Empty;
        OwnerUntil = 0;
        CanDespawn = false;
        DespawnAt = 0;
        _randomStats = null;
    }
}

/// <summary>
/// Items on maps: spawning from item tiles, drops, ownership and despawn timers (VB6 SpawnItemSlot, SpawnMapItems,
/// the map-item part of UpdateMapLogic and UpdateMapSpawnItems).
/// </summary>
public sealed class MapItemService : IGameTicker
{
    /// <summary>VB6 ITEM_SPAWN_TIME: how long a drop stays reserved for its owner.</summary>
    public const int OwnershipMs = 30_000;

    /// <summary>VB6 ITEM_DESPAWN_TIME.</summary>
    public const int DespawnMs = 300_000;

    /// <summary>How often item tiles are spawned again.</summary>
    public const int RespawnMs = 300_000;

    private readonly GameContent _content;
    private readonly ClientSessions _sessions;
    private MapItem[][] _items = [];
    private long[] _nextRespawn = [];
    private long _nextUpdate;

    public MapItemService(GameContent content, ClientSessions sessions)
    {
        _content = content;
        _sessions = sessions;
    }

    /// <summary>The items of a map (1-based slots).</summary>
    public MapItem[] On(int map) => _items[map];

    /// <summary>Spawns every map's item tiles. VB6 also ran its 5-minute respawn on the first loop, spawning everything twice.</summary>
    public void SpawnAll()
    {
        _items = new MapItem[_content.Maps.Length][];
        _nextRespawn = new long[_content.Maps.Length];
        for (var map = 1; map < _content.Maps.Length; map++)
        {
            _items[map] = new MapItem[GameConstants.MaxMapItems + 1];
            for (var i = 0; i <= GameConstants.MaxMapItems; i++)
            {
                _items[map][i] = new MapItem();
                _items[map][i].Clear();
            }

            SpawnTileItems(map);
            _nextRespawn[map] = GameLoop.Now + RespawnMs;
        }
    }

    public int FindOpenSlot(int map)
    {
        var items = _items[map];
        for (var i = 1; i <= GameConstants.MaxMapItems; i++)
        {
            if (items[i].IsEmpty)
            {
                return i;
            }
        }

        return 0;
    }

    /// <summary>VB6 <c>SpawnItem</c>: in the first free slot.</summary>
    public void Spawn(int itemNum, int value, int map, int x, int y, string owner = "")
    {
        if (itemNum < 1 || itemNum >= _content.Items.Length || map < 1 || map >= _items.Length)
        {
            return;
        }

        SpawnInSlot(FindOpenSlot(map), itemNum, value, map, x, y, owner);
    }

    /// <summary>VB6 <c>SpawnItemSlot</c>. Item number 0 clears the slot on clients.</summary>
    public void SpawnInSlot(int slot, int itemNum, int value, int map, int x, int y, string owner = "", bool canDespawn = true)
    {
        if (slot < 1 || slot > GameConstants.MaxMapItems || itemNum < 0 || itemNum >= _content.Items.Length || map < 1 || map >= _items.Length)
        {
            return;
        }

        var item = _items[map][slot];
        item.Owner = owner;
        item.OwnerUntil = GameLoop.Now + OwnershipMs;
        item.CanDespawn = canDespawn;
        item.DespawnAt = GameLoop.Now + DespawnMs;
        item.ItemNum = itemNum;
        item.Value = value;
        item.X = (byte)x;
        item.Y = (byte)y;

        var p = ClientSessions.Packet(ServerPacket.SpawnItem, 32 + owner.Length);
        p.WriteInt32(slot);
        p.WriteString(item.Owner);
        p.WriteInt32(item.ItemNum);
        p.WriteInt32(item.Value);
        p.WriteInt32(item.X);
        p.WriteInt32(item.Y);
        _sessions.SendToMap(map, p);
    }

    /// <summary>Every item slot of a map (SMapItemData), to one player or to the whole map.</summary>
    public void SendAll(int map, ClientSession? to = null)
    {
        var p = ClientSessions.Packet(ServerPacket.MapItemData, 12 * 1024);
        for (var i = 1; i <= GameConstants.MaxMapItems; i++)
        {
            var item = _items[map][i];
            p.WriteString(item.Owner);
            p.WriteInt32(item.ItemNum);
            p.WriteInt32(item.Value);
            p.WriteInt32(item.X);
            p.WriteInt32(item.Y);
        }

        if (to is not null)
        {
            ClientSessions.SendTo(to, p);
        }
        else
        {
            _sessions.SendToMap(map, p);
        }
    }

    /// <summary>
    /// Spawns the map's item tiles. Currency (or a stackable item with no amount set) spawns as 1. (VB6's
    /// <c>Currency Or Stackable And Data2 &lt;= 0</c> bound the And first, so currency always spawned as 1.)
    /// </summary>
    private void SpawnTileItems(int map)
    {
        var definition = _content.Maps[map];
        for (var x = 0; x <= definition.MaxX; x++)
        {
            for (var y = 0; y <= definition.MaxY; y++)
            {
                var tile = definition.Tiles[x, y];
                if ((TileType)tile.Type is not (TileType.Item or TileType.CtfRed or TileType.CtfBlue))
                {
                    continue;
                }

                if (tile.Data1 < 1 || tile.Data1 >= _content.Items.Length)
                {
                    continue;
                }

                var item = _content.Items[tile.Data1];
                var stackable = item.Type == (byte)ItemType.Currency || item.Stackable != 0;
                Spawn(tile.Data1, stackable && tile.Data2 <= 0 ? 1 : tile.Data2, map, x, y);
            }
        }
    }

    public void Tick(long now)
    {
        if (_items.Length == 0 || now < _nextUpdate)
        {
            return;
        }

        _nextUpdate = now + 500;
        for (var map = 1; map < _items.Length; map++)
        {
            if (now > _nextRespawn[map])
            {
                SpawnTileItems(map);
                SendAll(map);
                _nextRespawn[map] = now + RespawnMs;
            }

            var changed = false;
            for (var i = 1; i <= GameConstants.MaxMapItems; i++)
            {
                var item = _items[map][i];
                if (item.IsEmpty)
                {
                    continue;
                }

                if (item.Owner.Length > 0)
                {
                    if (item.OwnerUntil < now)
                    {
                        item.Owner = string.Empty;
                        item.OwnerUntil = 0;
                        changed = true;
                    }
                }
                else if (item.CanDespawn && item.DespawnAt < now)
                {
                    item.Clear();
                    changed = true;
                }
            }

            // VB6 sent the full list once per changed item; once per map per tick is enough.
            if (changed)
            {
                SendAll(map);
            }
        }
    }

    /// <summary>Clears a map's items and respawns its item tiles (VB6 <c>CopyMap</c>, used by group warps).</summary>
    public void ResetMap(int map)
    {
        if (map < 1 || map >= _items.Length)
        {
            return;
        }

        foreach (var item in _items[map].Skip(1))
        {
            item.Clear();
        }

        SpawnTileItems(map);
        SendAll(map);
        _nextRespawn[map] = GameLoop.Now + RespawnMs;
    }

    /// <summary>VB6 <c>MapRespawn</c>'s item part (event command): same as <see cref="ResetMap"/>.</summary>
    public void RespawnMap(int map) => ResetMap(map);
}
