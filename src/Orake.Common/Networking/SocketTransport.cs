using System.Net;
using System.Net.Sockets;

namespace Orake.Common.Networking;

/// <summary>A TCP socket, as used by the VB6 client and between the servers.</summary>
public sealed class SocketTransport : IPacketTransport
{
    private readonly Socket _socket;

    public SocketTransport(Socket socket)
    {
        _socket = socket;
        _socket.NoDelay = true;
        _socket.SendTimeout = 5000;
        RemoteAddress = socket.RemoteEndPoint?.ToString() ?? "unknown";
        RemoteIp = (socket.RemoteEndPoint as IPEndPoint)?.Address.ToString() ?? "unknown";
    }

    public string RemoteAddress { get; }

    public string RemoteIp { get; }

    public ValueTask<int> ReceiveAsync(Memory<byte> buffer, CancellationToken cancellationToken) =>
        _socket.ReceiveAsync(buffer, SocketFlags.None, cancellationToken);

    public bool Send(byte[] framedPacket)
    {
        try
        {
            _socket.Send(framedPacket);
            return true;
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
        {
            return false;
        }
    }

    public void Dispose()
    {
        try
        {
            _socket.Shutdown(SocketShutdown.Both);
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
        {
        }

        _socket.Dispose();
    }
}
