using Orake.Common.Game;

namespace Orake.Client.Core.State;

/// <summary>
/// Optional extra for an <see cref="IClientCache"/>: the content records the VB6 client saved under <c>data files\</c>
/// (<c>SaveNpc</c>, <c>SaveSpell</c>, ...), stored as the raw VB6 record bytes the server sent.
/// <para>
/// When the cache doesn't implement this, features reset the data revisions of their content kinds to -1 when the
/// client starts, so the server sends every record again instead of the client trusting revisions for records it no
/// longer has.
/// </para>
/// </summary>
public interface IClientContentCache
{
    bool TryLoadContent(DataRevision kind, int index, out byte[] data);

    void SaveContent(DataRevision kind, int index, byte[] data);
}
