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
    private TaskCompletionSource<IPacketTransport>? _connecting;
    private MessageTransport? _transport;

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
        _connecting = new TaskCompletionSource<IPacketTransport>();
        _transport = new MessageTransport(
            "Player.IO world",
            chunk => _js.Invoke<bool>("orakePlayerIO.send", chunk),
            () => _js.InvokeVoid("orakePlayerIO.disconnect"));
        _js.InvokeVoid("orakePlayerIO.connect", RoomType, RoomId, DotNetObjectReference.Create(this));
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
