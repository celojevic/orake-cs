using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Orake.GameServer;
using Orake.Storage.LegacyFiles;

namespace Orake.PlayerIO.Host;

/// <summary>What the generated service graph (WorldServices.g.cs) takes from the room.</summary>
public sealed partial class WorldServices
{
    private readonly IOptions<GameServerOptions> _options;
    private readonly ILoggerFactory _loggers;
    private readonly LegacyFileLayout _layout;
    private readonly IHostApplicationLifetime _lifetime;

    /// <param name="stop">What the server's shutdown (operator command, countdown) does in the room.</param>
    public WorldServices(IOptions<GameServerOptions> options, ILoggerFactory loggers, LegacyFileLayout layout, Action stop)
    {
        _options = options;
        _loggers = loggers;
        _layout = layout;
        _lifetime = new Lifetime(stop);
    }

    private sealed class Lifetime(Action stop) : IHostApplicationLifetime
    {
        public void StopApplication() => stop();
    }
}
