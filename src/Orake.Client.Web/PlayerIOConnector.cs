using Microsoft.JSInterop;
using Orake.Client.Core.Networking;
using Orake.Common.Networking;

namespace Orake.Client.Web;

/// <summary>
/// The game hosted on Player.IO (<c>?playerio</c>), through Player.IO's JavaScript client: the game files in GameFS
/// and the world room. <see cref="LoginAsync"/> comes first.
/// </summary>
public sealed class PlayerIOConnector
{
    public const string GameId = "orake-ilwitrjtueqr9kye7addfa";
    public const string RoomType = "World";
    public const string RoomId = "world";

    private readonly IJSInProcessRuntime _js;

    public PlayerIOConnector(IJSInProcessRuntime js)
    {
        _js = js;
    }

    /// <summary>Where the game files are kept in GameFS.</summary>
    public const string DataFolder = "/data/";

    /// <summary>Logs in as a guest, which also says where GameFS serves each file from.</summary>
    public static async Task LoginAsync(IJSRuntime js) => await js.InvokeVoidAsync("orakePlayerIO.login", GameId);

    /// <summary>The URL of a file under <see cref="DataFolder"/>, by its path there.</summary>
    public Uri DataUrl(string relativePath) => new(_js.Invoke<string>("orakePlayerIO.fileUrl", DataFolder + relativePath));

    public Task<IPacketTransport> ConnectAsync(CancellationToken cancellationToken)
    {
        var room = new RoomConnection(_js);
        room.Id = _js.Invoke<int>("orakePlayerIO.connect", RoomType, RoomId, DotNetObjectReference.Create(room));
        return room.Connecting;
    }

    /// <summary>
    /// One connection to the room, with its own callbacks: after a logout, the old connection's "disconnected" comes
    /// late, when the next connection is already up, and must not close that one.
    /// </summary>
    public sealed class RoomConnection
    {
        private readonly TaskCompletionSource<IPacketTransport> _connecting = new();
        private readonly MessageTransport _transport;

        internal RoomConnection(IJSInProcessRuntime js)
        {
            _transport = new MessageTransport(
                "Player.IO world",
                chunk => js.Invoke<bool>("orakePlayerIO.send", Id, chunk),
                () => js.InvokeVoid("orakePlayerIO.disconnect", Id));
        }

        /// <summary>The connection's id in orake.js.</summary>
        internal int Id { get; set; }

        internal Task<IPacketTransport> Connecting => _connecting.Task;

        [JSInvokable]
        public void Connected() => _connecting.TrySetResult(_transport);

        [JSInvokable]
        public void Failed(string message) => _connecting.TrySetException(new IOException(message));

        [JSInvokable]
        public void Receive(byte[] chunk) => _transport.Receive(chunk);

        [JSInvokable]
        public void Disconnected() => _transport.Disconnected();
    }
}
