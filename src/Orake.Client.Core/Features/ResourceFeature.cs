using Orake.Client.Core.State;
using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Protocol;

namespace Orake.Client.Core.Features;

/// <summary>Resource definitions and the resource nodes on our map (trees, rocks, fishing spots).</summary>
public sealed class ResourceFeature(GameClient client) : ClientFeature(client)
{
    public override void Register()
    {
        ContentRecords.LoadCached(Client, DataRevision.Resource, State.Resources);

        Handle(ServerPacket.UpdateResource, r => ContentRecords.Read(Client, r, DataRevision.Resource, State.Resources));
        Handle(ServerPacket.ResourceCache, HandleResourceCache);
    }

    /// <summary>The resource node on a tile, or null.</summary>
    public MapResourceNode? NodeAt(int x, int y)
    {
        var resources = State.MapResources;
        for (var i = 1; i <= resources.Count && i < resources.Nodes.Length; i++)
        {
            if (resources.Nodes[i].X == x && resources.Nodes[i].Y == y)
            {
                return resources.Nodes[i];
            }
        }

        return null;
    }

    /// <summary>VB6 HandleResourceCache: entries 0..count (count + 1 of them) follow when count &gt; 0.</summary>
    private void HandleResourceCache(PacketReader r)
    {
        var resources = State.MapResources;
        var count = r.ReadInt32();
        resources.Initialized = false;
        if (count <= 0 || count + 1 > r.Remaining / 9)
        {
            resources.Count = Math.Max(count, 0);
            resources.Nodes = [new(), new()];
            return;
        }

        var nodes = new MapResourceNode[count + 1];
        for (var i = 0; i <= count; i++)
        {
            nodes[i] = new MapResourceNode { State = r.ReadByte(), X = r.ReadInt32(), Y = r.ReadInt32() };
        }

        resources.Count = count;
        resources.Nodes = nodes;
        resources.Initialized = true;
    }
}
