namespace Orake.Common.Storage;

/// <summary>One entry of the old ban list: the banned IP and who banned it.</summary>
public sealed record BanListEntry(string Ip, string BannedBy);

/// <summary>
/// The old ban list (VB6 <c>banlist.txt</c>) that admins can view and destroy. Current bans live in
/// <see cref="ISecurityList"/>; nothing adds to this list any more.
/// </summary>
public interface IBanList
{
    /// <summary>Empty if there is no list.</summary>
    Task<IReadOnlyList<BanListEntry>> ReadAsync(CancellationToken cancellationToken = default);

    Task DestroyAsync(CancellationToken cancellationToken = default);
}
