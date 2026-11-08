using Microsoft.Extensions.Hosting;
using Orake.GameServer.Networking;

namespace Orake.GameServer.Features;

/// <summary>A game system that handles client packets. Register new systems in <c>GameServerSetup</c>.</summary>
public interface IGameFeature
{
    void Register(ClientPacketRouter router);
}

/// <summary>Registers every feature's handlers before clients can connect.</summary>
public sealed class FeatureRegistrar : IHostedService
{
    private readonly IEnumerable<IGameFeature> _features;
    private readonly ClientPacketRouter _router;

    public FeatureRegistrar(IEnumerable<IGameFeature> features, ClientPacketRouter router)
    {
        _features = features;
        _router = router;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        foreach (var feature in _features)
        {
            feature.Register(_router);
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
