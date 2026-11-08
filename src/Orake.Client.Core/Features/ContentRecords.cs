using Orake.Client.Core.State;
using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Persistence;

namespace Orake.Client.Core.Features;

/// <summary>
/// The content updates the server sends as raw VB6 memory (VB6 client
/// <c>CopyMemory ByVal VarPtr(Npc(N)), ByVal VarPtr(NpcData(0)), LenB(Npc(N))</c>), and their local cache.
/// </summary>
internal static class ContentRecords
{
    /// <summary>
    /// Reads an "index, LenB(record) bytes" update into <paramref name="records"/> and caches it (VB6 <c>SaveNpc</c>
    /// etc.). Returns the index, or 0 when the index is out of range or the packet is short (VB6 would have crashed).
    /// </summary>
    public static int Read<T>(GameClient client, PacketReader r, DataRevision kind, T[] records) where T : IVb6Record, new()
    {
        var index = r.ReadInt32();
        var size = Size<T>.Value;
        var data = new byte[size];
        for (var i = 0; i < size; i++)
        {
            data[i] = r.ReadByte();
        }

        if (r.HasFailed || index < 1 || index >= records.Length)
        {
            client.Log($"Ignoring a bad {kind} update (index {index}).");
            return 0;
        }

        records[index] = Vb6MemoryReader.Read<T>(data);
        (client.Cache as IClientContentCache)?.SaveContent(kind, index, data);
        return index;
    }

    /// <summary>
    /// Loads the cached records of a kind (VB6 <c>LoadNpcs</c> etc. at startup). Without a content cache the kind's
    /// data revision is reset, so the server sends all of its records again.
    /// </summary>
    public static void LoadCached<T>(GameClient client, DataRevision kind, T[] records) where T : IVb6Record, new()
    {
        if (client.Cache is not IClientContentCache cache)
        {
            client.State.DataRevisions[(int)kind] = -1;
            return;
        }

        for (var i = 1; i < records.Length; i++)
        {
            if (cache.TryLoadContent(kind, i, out var data) && data.Length == Size<T>.Value)
            {
                records[i] = Vb6MemoryReader.Read<T>(data);
            }
        }
    }

    private static class Size<T> where T : IVb6Record, new()
    {
        public static readonly int Value = Vb6MemoryWriter.SizeOf(new T());
    }
}
