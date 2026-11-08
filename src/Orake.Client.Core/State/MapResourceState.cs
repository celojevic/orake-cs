namespace Orake.Client.Core.State;

/// <summary>The resource nodes on our map (VB6 <c>MapResource()</c>, <c>Resource_Index</c>, <c>Resources_Init</c>).</summary>
public sealed class MapResourceState
{
    /// <summary>Nodes 0..<see cref="Count"/>; VB6 sent and kept entry 0 although it is never a real node.</summary>
    public MapResourceNode[] Nodes { get; set; } = [new(), new()];

    /// <summary>The number of nodes (VB6 <c>Resource_Index</c>).</summary>
    public int Count { get; set; }

    /// <summary>VB6 <c>Resources_Init</c>: the map has resource nodes to draw.</summary>
    public bool Initialized { get; set; }
}

/// <summary>VB6 <c>MapResourceRec</c>.</summary>
public sealed class MapResourceNode
{
    public int X;
    public int Y;

    /// <summary>0 = can be harvested, 1 = exhausted.</summary>
    public byte State;
}
