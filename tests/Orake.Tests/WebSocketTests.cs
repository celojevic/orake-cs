using System.Net;
using System.Net.WebSockets;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Orake.Common.Networking;
using Orake.Common.Protocol;
using Orake.GameServer;
using Orake.GameServer.Networking;
using static Orake.Tests.GameplayTests;

namespace Orake.Tests;

/// <summary>Browser clients: the same game protocol over a WebSocket, side by side with TCP clients.</summary>
public sealed class WebSocketTests : IAsyncLifetime
{
    private readonly string _dataDirectory = Path.Combine(Path.GetTempPath(), "orake-tests", Guid.NewGuid().ToString("N"));
    private IHost _server = null!;
    private int _tcpPort;
    private int _wsPort;

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_dataDirectory);
        await File.WriteAllTextAsync(Path.Combine(_dataDirectory, "classes.ini"), """
            [CLASS1]
            Name=Warrior
            MaleSprite=7,8
            FemaleSprite=9
            Attack=5
            Endurance=5
            """);

        _server = await StartServerAsync(_dataDirectory, webSocket: true);
        _tcpPort = await _server.Services.GetRequiredService<ClientListener>().ListeningPort.WaitAsync(TimeSpan.FromSeconds(5));
        _wsPort = await _server.Services.GetRequiredService<WebSocketListener>().ListeningPort.WaitAsync(TimeSpan.FromSeconds(5));
    }

    public async Task DisposeAsync()
    {
        await _server.StopAsync();
        _server.Dispose();
        if (Directory.Exists(_dataDirectory))
        {
            Directory.Delete(_dataDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task BrowserAndTcpPlayersPlayTogether()
    {
        using var browser = await WsTestClient.ConnectAsync(_wsPort);
        Assert.Equal(0, (await browser.ReceiveUntilAsync(ServerPacket.PlayersOnline)).ReadInt32());
        var browserSlot = await CreateAndEnterAsync(browser, "webby", "Webby");

        using var desktop = await TestClient.ConnectAsync(_tcpPort);
        var desktopSlot = await CreateAndEnterAsync(desktop, "tcp", "Classic");

        // The browser player sees the TCP player arrive, and hears them on map chat.
        var data = await browser.ReceiveUntilAsync(ServerPacket.PlayerData, r => r.ReadInt32() == desktopSlot);
        data.ReadInt32();
        Assert.Equal("Classic", data.ReadString());

        var say = PacketWriter.ForMessage(ClientPacket.SayMsg);
        say.WriteString("hello browser");
        await desktop.SendAsync(say);
        var heard = await browser.ReceiveUntilAsync(ServerPacket.SayMsg);
        Assert.Equal("Classic", heard.ReadString());

        // And the other way round.
        var move = PacketWriter.ForMessage(ClientPacket.PlayerMove);
        move.WriteByte((byte)Orake.Common.Game.Direction.Right);
        move.WriteByte((byte)Orake.Common.Game.MovementType.Walking);
        move.WriteByte(14);
        move.WriteByte(9);
        await browser.SendAsync(move);
        var moved = await desktop.ReceiveUntilAsync(ServerPacket.PlayerMove, r => r.ReadInt32() == browserSlot);
        moved.ReadInt32();
        Assert.Equal(15, moved.ReadByte());

        // Closing the WebSocket logs the player out like a dropped TCP connection.
        await browser.CloseAsync();
        await desktop.ReceiveUntilAsync(ServerPacket.PlayerData, r => r.ReadInt32() == browserSlot && r.ReadString().Length == 0);
    }

    [Fact]
    public async Task PacketsMayBeSplitOrBatchedAcrossMessages()
    {
        using var browser = await WsTestClient.ConnectAsync(_wsPort);
        await browser.ReceiveUntilAsync(ServerPacket.PlayersOnline);

        // Two packets in one stream, sent in uneven pieces: 3 bytes, then the rest of the first packet plus
        // part of the second, then the remainder.
        var first = NewAccountPacket("split", "secret");
        var second = PacketWriter.ForMessage(ClientPacket.RequestNewChar);
        second.WriteInt32(1);
        var stream = FrameDecoder.Frame(first.WrittenSpan).Concat(FrameDecoder.Frame(second.WrittenSpan)).ToArray();
        var cut = FrameDecoder.Frame(first.WrittenSpan).Length + 2;
        await browser.SendRawAsync(stream[..3]);
        await browser.SendRawAsync(stream[3..cut]);
        await browser.SendRawAsync(stream[cut..]);

        await browser.ReceiveUntilAsync(ServerPacket.CharData);
        Assert.Equal("Warrior", (await browser.ReceiveUntilAsync(ServerPacket.NewCharClasses)).ReadString());
    }

    [Fact]
    public async Task TextMessagesAndOversizedPacketsDisconnect()
    {
        var sessions = _server.Services.GetRequiredService<ClientSessions>();
        var loop = _server.Services.GetRequiredService<GameLoop>();

        using (var texter = await WsTestClient.ConnectAsync(_wsPort))
        {
            await texter.ReceiveUntilAsync(ServerPacket.PlayersOnline);
            await texter.SendTextAsync("hello");
            await texter.AssertClosedAsync();
        }

        using (var flooder = await WsTestClient.ConnectAsync(_wsPort))
        {
            await flooder.ReceiveUntilAsync(ServerPacket.PlayersOnline);
            var oversized = new PacketWriter();
            oversized.WriteBytes(new byte[1000]); // the same 999-byte limit as TCP clients
            await flooder.SendAsync(oversized);
            await flooder.AssertClosedAsync();
        }

        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (await loop.InvokeAsync(() => sessions.Count) > 0)
        {
            Assert.True(DateTime.UtcNow < deadline, "The closed sessions were not removed within 5 seconds.");
            await Task.Delay(25);
        }
    }

    [Fact]
    public async Task PlainHttpRequestsAreRefused()
    {
        using var http = new HttpClient();
        var response = await http.GetAsync($"http://127.0.0.1:{_wsPort}/game");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task TheEndpointIsOffUnlessEnabled()
    {
        var dataDirectory = Path.Combine(Path.GetTempPath(), "orake-tests", Guid.NewGuid().ToString("N"));
        using var server = await StartServerAsync(dataDirectory, webSocket: false);
        try
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => server.Services.GetRequiredService<WebSocketListener>().ListeningPort.WaitAsync(TimeSpan.FromSeconds(5)));
        }
        finally
        {
            await server.StopAsync();
            if (Directory.Exists(dataDirectory))
            {
                Directory.Delete(dataDirectory, recursive: true);
            }
        }
    }

    private static async Task<IHost> StartServerAsync(string dataDirectory, bool webSocket)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["GameServer:ListenAddress"] = "127.0.0.1",
            ["GameServer:Port"] = "0",
            ["GameServer:DataDirectory"] = dataDirectory,
            ["GameServer:WebSocket:Enabled"] = webSocket ? "true" : "false",
            ["GameServer:WebSocket:Port"] = "0",
            ["GameServer:MainServer:Host"] = "127.0.0.1",
            ["GameServer:MainServer:Port"] = "1", // nothing listens there; the link just keeps retrying
            ["GameServer:MainServer:ReconnectDelay"] = "00:01:00",
        });
        builder.Services.AddOptions<GameServerOptions>().Bind(builder.Configuration.GetSection(GameServerOptions.SectionName));
        builder.Services.AddGameServer();
        var server = builder.Build();
        await server.StartAsync();
        return server;
    }

    private static PacketWriter NewAccountPacket(string login, string password)
    {
        var p = PacketWriter.ForMessage(ClientPacket.NewAccount);
        p.WriteString(login);
        p.WriteString(password);
        p.WriteString("a@b.c");
        p.WriteString("00-11");
        p.WriteString("HD1");
        return p;
    }

    /// <summary>A fake browser client: the game byte stream inside binary WebSocket messages.</summary>
    private sealed class WsTestClient : IGameTestClient, IDisposable
    {
        private readonly ClientWebSocket _socket;
        private readonly FrameDecoder _decoder = new();
        private readonly byte[] _buffer = new byte[64 * 1024];

        private WsTestClient(ClientWebSocket socket)
        {
            _socket = socket;
        }

        public static async Task<WsTestClient> ConnectAsync(int port)
        {
            var socket = new ClientWebSocket();
            await socket.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/game"), CancellationToken.None);
            return new WsTestClient(socket);
        }

        public Task SendAsync(PacketWriter packet) => SendRawAsync(FrameDecoder.Frame(packet.WrittenSpan));

        public Task SendRawAsync(byte[] bytes) =>
            _socket.SendAsync(bytes, WebSocketMessageType.Binary, endOfMessage: true, CancellationToken.None);

        public Task SendTextAsync(string text) =>
            _socket.SendAsync(System.Text.Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, endOfMessage: true, CancellationToken.None);

        public async Task<Received> ReceiveUntilAsync(ServerPacket id, Func<PacketReader, bool>? filter = null, TimeSpan? within = null)
        {
            using var timeout = new CancellationTokenSource(within ?? TimeSpan.FromSeconds(10));
            while (true)
            {
                while (_decoder.TryReadFrame(out var payload))
                {
                    if ((ServerPacket)new PacketReader(payload).ReadInt32() != id)
                    {
                        continue;
                    }

                    if (filter is null || filter(new PacketReader(payload[4..])))
                    {
                        return new Received(id, payload[4..]);
                    }
                }

                var result = await _socket.ReceiveAsync(_buffer, timeout.Token);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    throw new InvalidOperationException($"The server closed the connection while waiting for {id}.");
                }

                _decoder.Append(_buffer.AsSpan(0, result.Count));
            }
        }

        public async Task AssertClosedAsync()
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try
            {
                while ((await _socket.ReceiveAsync(_buffer, timeout.Token)).MessageType != WebSocketMessageType.Close)
                {
                }
            }
            catch (WebSocketException)
            {
                // the server aborted the connection
            }
        }

        public async Task CloseAsync()
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await _socket.CloseAsync(WebSocketCloseStatus.NormalClosure, null, timeout.Token);
        }

        public void Dispose() => _socket.Dispose();
    }
}
