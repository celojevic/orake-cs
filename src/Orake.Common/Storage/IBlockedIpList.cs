namespace Orake.Common.Storage;

/// <summary>
/// IP addresses the game server refuses to accept connections from (VB6 <c>blockip.txt</c>: AddBlockIP,
/// FindBlockIP, DeleteBlockIP). Separate from the IP bans in <see cref="ISecurityList"/>: blocked clients are dropped
/// without a message, and the list is local to one game server.
/// </summary>
public interface IBlockedIpList
{
    Task<bool> IsBlockedAsync(string ip, CancellationToken cancellationToken = default);

    Task AddAsync(string ip, CancellationToken cancellationToken = default);

    Task RemoveAsync(string ip, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<string>> ListAsync(CancellationToken cancellationToken = default);
}
