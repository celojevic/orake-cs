using Orake.Client.Core.Networking;
using Orake.Common.Networking;
using PlayerIOClient;

namespace Orake.Client.Desktop;

/// <summary>Connects to the game world hosted on Player.IO (<c>--playerio</c>) with Player.IO's .NET client.</summary>
public static class PlayerIOConnector
{
    public const string GameId = "orake-ilwitrjtueqr9kye7addfa";
    public const string RoomType = "World";
    public const string RoomId = "world";

    /// <summary>Message types of the world room (see Orake.PlayerIO's WorldPlayer).</summary>
    private const string StreamMessage = "p";
    private const string JoinMessage = "join";

    public static Task<IPacketTransport> ConnectAsync(CancellationToken cancellationToken) => Task.Run<IPacketTransport>(() =>
    {
        // The game logs in with its own accounts; Player.IO only needs some id for the connection.
        var client = PlayerIO.Authenticate(GameId, "public", new Dictionary<string, string> { ["userId"] = "guest-" + Guid.NewGuid().ToString("N")[..12] }, null);
        client.Multiplayer.UseSecureConnections = true; // the game's login sends the account password
        var connection = client.Multiplayer.CreateJoinRoom(RoomId, RoomType, true, null, null);
        MessageTransport? transport = null;
        transport = new MessageTransport(
            "Player.IO world",
            chunk =>
            {
                if (!connection.Connected)
                {
                    return false;
                }

                connection.Send(StreamMessage, chunk);
                return true;
            },
            connection.Disconnect);
        connection.OnMessage += (_, message) =>
        {
            if (message.Type == StreamMessage)
            {
                transport.Receive(message.GetByteArray(0));
            }
        };
        connection.OnDisconnect += (_, _) => transport.Disconnected();
        connection.Send(JoinMessage);
        return transport;
    }, cancellationToken);
}
