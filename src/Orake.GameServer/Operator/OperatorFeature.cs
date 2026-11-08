using Orake.Common.Storage;
using Orake.GameServer.Features;
using Orake.GameServer.Networking;

namespace Orake.GameServer.Operator;

/// <summary>Connects the operator's blocked-IP list to the client listener (VB6 FindBlockIP on every connection).</summary>
public sealed class OperatorFeature : IGameFeature
{
    private readonly ClientListener _clients;
    private readonly IBlockedIpList _blockedIps;

    public OperatorFeature(ClientListener clients, IBlockedIpList blockedIps)
    {
        _clients = clients;
        _blockedIps = blockedIps;
    }

    public void Register(ClientPacketRouter router)
    {
        _clients.IsIpBlocked = (ip, cancellationToken) => _blockedIps.IsBlockedAsync(ip, cancellationToken);
    }
}
