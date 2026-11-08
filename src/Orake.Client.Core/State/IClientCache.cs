using Orake.Common.Game;

namespace Orake.Client.Core.State;

/// <summary>
/// What the VB6 client saved locally so it doesn't download it every time: maps (<c>maps\mapN.dat</c>, checked by
/// revision) and the content data revisions. Front ends can store these on disk; the default keeps them in memory.
/// </summary>
public interface IClientCache
{
    bool TryLoadMap(int mapNumber, out MapDefinition map);

    void SaveMap(int mapNumber, MapDefinition map);

    short[] LoadDataRevisions();

    void SaveDataRevisions(short[] revisions);
}

public sealed class InMemoryClientCache : IClientCache, IClientContentCache
{
    private readonly Dictionary<(DataRevision Kind, int Index), byte[]> _content = new();
    private readonly Dictionary<int, MapDefinition> _maps = new();
    private short[] _revisions = ClientState.NewDataRevisions();

    public bool TryLoadMap(int mapNumber, out MapDefinition map) => _maps.TryGetValue(mapNumber, out map!);

    public void SaveMap(int mapNumber, MapDefinition map) => _maps[mapNumber] = map;

    public short[] LoadDataRevisions() => (short[])_revisions.Clone();

    public void SaveDataRevisions(short[] revisions) => _revisions = (short[])revisions.Clone();

    public bool TryLoadContent(DataRevision kind, int index, out byte[] data) => _content.TryGetValue((kind, index), out data!);

    public void SaveContent(DataRevision kind, int index, byte[] data) => _content[(kind, index)] = data;
}
