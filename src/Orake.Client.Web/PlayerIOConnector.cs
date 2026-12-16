using Microsoft.JSInterop;
using Orake.Client.Core.Networking;
using Orake.Common.Networking;

namespace Orake.Client.Web;

/// <summary>Connects to the game world hosted on Player.IO (<c>?playerio</c>) with Player.IO's JavaScript client.</summary>
public sealed class PlayerIOConnector
{
    public const string GameId = "orake-ilwitrjtueqr9kye7addfa";
    public const string RoomType = "World";
    public const string RoomId = "world";

    private readonly IJSInProcessRuntime _js;
    private TaskCompletionSource<IPacketTransport>? _connecting;
    private MessageTransport? _transport;

    public PlayerIOConnector(IJSInProcessRuntime js)
    {
        _js = js;
    }

    public Task<IPacketTransport> ConnectAsync(CancellationToken cancellationToken)
    {
        _connecting = new TaskCompletionSource<IPacketTransport>();
        _transport = new MessageTransport(
            "Player.IO world",
            chunk => _js.Invoke<bool>("orakePlayerIO.send", chunk),
            () => _js.InvokeVoid("orakePlayerIO.disconnect"));
        _js.InvokeVoid("orakePlayerIO.connect", GameId, RoomType, RoomId, DotNetObjectReference.Create(this));
        return _connecting.Task;
    }

    [JSInvokable]
    public void Connected() => _connecting?.TrySetResult(_transport!);

    [JSInvokable]
    public void Failed(string message) => _connecting?.TrySetException(new IOException(message));

    [JSInvokable]
    public void Receive(byte[] chunk) => _transport?.Receive(chunk);

    [JSInvokable]
    public void Disconnected() => _transport?.Disconnected();
}
