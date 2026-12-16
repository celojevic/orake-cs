using Microsoft.Extensions.Logging;
using Orake.Common.Networking;
using Orake.Common.Protocol;

namespace Orake.GameServer.Networking;

/// <summary>
/// Maps client packet ids to handlers. Game systems register their handlers at startup; packets without a
/// handler (not ported yet) are logged once per id.
/// </summary>
public sealed class ClientPacketRouter
{
    private readonly Dictionary<ClientPacket, Func<ClientSession, PacketReader, Task>> _handlers = [];
    private readonly HashSet<ClientPacket> _reportedMissing = [];
    private readonly ILogger<ClientPacketRouter> _logger;

    public ClientPacketRouter(ILogger<ClientPacketRouter> logger)
    {
        _logger = logger;
    }

    public IReadOnlyCollection<ClientPacket> Handled => _handlers.Keys.ToArray();

    public void Register(ClientPacket id, Func<ClientSession, PacketReader, Task> handler)
    {
        if (!_handlers.TryAdd(id, handler))
        {
            throw new InvalidOperationException($"A handler for {id} is already registered.");
        }
    }

    public void Register(ClientPacket id, Action<ClientSession, PacketReader> handler) =>
        Register(id, (session, reader) =>
        {
            handler(session, reader);
            return Task.CompletedTask;
        });

    public Task DispatchAsync(ClientSession session, ClientPacket id, PacketReader reader)
    {
        if (_handlers.TryGetValue(id, out var handler))
        {
            return handler(session, reader);
        }

        if (_reportedMissing.Add(id))
        {
            _logger.LogWarning("Client packet {Packet} is not ported yet; ignoring", id);
        }

        return Task.CompletedTask;
    }
}
