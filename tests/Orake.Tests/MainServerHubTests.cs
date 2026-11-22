using System.Net.Sockets;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Orake.Common.Networking;
using Orake.Common.Protocol;
using Orake.Common.Storage;
using Orake.MainServer;

namespace Orake.Tests;

/// <summary>End-to-end tests: real TCP connections playing the role of game servers.</summary>
public sealed class MainServerHubTests : IAsyncLifetime
{
    private readonly InMemoryRedeemCodeStore _codes = new(10);
    private MainServerHub _hub = null!;
    private int _port;

    public async Task InitializeAsync()
    {
        var options = new MainServerOptions { Port = 0, ListenAddress = "127.0.0.1", MaxGameServers = 2, MaxPlayers = 8 };
        _hub = new MainServerHub(Options.Create(options), _codes, NullLogger<MainServerHub>.Instance);
        await _hub.StartAsync(CancellationToken.None);
        _port = await _hub.ListeningPort.WaitAsync(TimeSpan.FromSeconds(5));
    }

    public async Task DisposeAsync()
    {
        await _hub.StopAsync(CancellationToken.None);
        _hub.Dispose();
    }

    [Fact]
    public async Task NewServerReceivesItsSlotAndOnlineList()
    {
        using var server = await FakeGameServer.ConnectAsync(_port);

        var (id, reader) = await server.ReceiveAsync();

        Assert.Equal(MainToGamePacket.PlayerOnline, id);
        Assert.Equal(1, reader.ReadInt16());
        for (var i = 0; i < 8; i++)
        {
            Assert.Equal(" ", reader.ReadString());
            Assert.Equal(" ", reader.ReadString());
            Assert.Equal(0, reader.ReadByte());
        }

        Assert.Equal(0, reader.Remaining);
    }

    [Fact]
    public async Task PlayerOnlineIsRelayedToOtherServersAndClearedOnDisconnect()
    {
        using var first = await FakeGameServer.ConnectAsync(_port);
        await first.ReceiveAsync();
        using var second = await FakeGameServer.ConnectAsync(_port);
        await second.ReceiveAsync();

        var online = PacketWriter.ForMessage(GameToMainPacket.PlayerOnline);
        online.WriteInt32(5);
        online.WriteString("alice");
        online.WriteString("Ali");
        online.WriteByte(1);
        await first.SendAsync(online);

        var (id, reader) = await second.ReceiveAsync();
        Assert.Equal(MainToGamePacket.PlayerOnlineToServer, id);
        Assert.Equal(5, reader.ReadInt32());
        Assert.Equal("alice", reader.ReadString());
        Assert.Equal("Ali", reader.ReadString());
        Assert.Equal(1, reader.ReadByte());

        var players = await _hub.GetOnlinePlayersAsync();
        Assert.Equal(new OnlinePlayerInfo(5, "alice", "Ali", 1, 1), Assert.Single(players));

        first.Dispose();
        (id, _) = await second.ReceiveAsync();
        Assert.Equal(MainToGamePacket.PlayerOnline, id);
        Assert.Empty(await _hub.GetOnlinePlayersAsync());
    }

    [Fact]
    public async Task RedeemCodeGrantsItemOnce()
    {
        await _codes.SetAsync(1, new RedeemCode(250, 3, "AB12CD34E"));
        using var server = await FakeGameServer.ConnectAsync(_port);
        await server.ReceiveAsync();

        await server.SendAsync(RedeemPacket(playerIndex: 7, "ab12cd34e"));

        var (id, reader) = await server.ReceiveAsync();
        Assert.Equal(MainToGamePacket.RedeemItem, id);
        Assert.Equal([7, 250, 3], new[] { reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32() });
        (id, reader) = await server.ReceiveAsync();
        Assert.Equal(MainToGamePacket.PlayerMsg, id);
        Assert.Equal(7, reader.ReadInt32());
        Assert.Equal("Code successfull", reader.ReadString());

        await server.SendAsync(RedeemPacket(playerIndex: 7, "AB12CD34E"));
        (id, reader) = await server.ReceiveAsync();
        Assert.Equal(MainToGamePacket.PlayerMsg, id);
        reader.ReadInt32();
        Assert.Equal("Code is invalid", reader.ReadString());
    }

    [Fact]
    public async Task PingIsAnswered()
    {
        using var server = await FakeGameServer.ConnectAsync(_port);
        await server.ReceiveAsync();

        await server.SendAsync(PacketWriter.ForMessage(GameToMainPacket.Ping));

        Assert.Equal(MainToGamePacket.Ping, (await server.ReceiveAsync()).Id);
    }

    [Fact]
    public async Task UnknownPacketsAreIgnoredAndConnectionStaysUsable()
    {
        using var server = await FakeGameServer.ConnectAsync(_port);
        await server.ReceiveAsync();

        var bogus = new PacketWriter();
        bogus.WriteInt32(999);
        await server.SendAsync(bogus);
        var truncated = new PacketWriter();
        truncated.WriteInt32((int)GameToMainPacket.PlayerOnline);
        truncated.WriteInt16(1);
        await server.SendAsync(truncated);
        await server.SendAsync(PacketWriter.ForMessage(GameToMainPacket.Ping));

        Assert.Equal(MainToGamePacket.Ping, (await server.ReceiveAsync()).Id);
        Assert.Empty(await _hub.GetOnlinePlayersAsync());
    }

    private static PacketWriter RedeemPacket(int playerIndex, string code)
    {
        var writer = PacketWriter.ForMessage(GameToMainPacket.RedeemCode);
        writer.WriteInt32(playerIndex);
        writer.WriteString(code);
        return writer;
    }

    private sealed class FakeGameServer : IDisposable
    {
        private readonly TcpClient _client;
        private readonly NetworkStream _stream;

        private FakeGameServer(TcpClient client)
        {
            _client = client;
            _stream = client.GetStream();
        }

        public static async Task<FakeGameServer> ConnectAsync(int port)
        {
            var client = new TcpClient();
            await client.ConnectAsync("127.0.0.1", port);
            return new FakeGameServer(client);
        }

        public Task SendAsync(PacketWriter packet) =>
            _stream.WriteAsync(FrameDecoder.Frame(packet.WrittenSpan)).AsTask();

        public async Task<(MainToGamePacket Id, PacketReader Reader)> ReceiveAsync()
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var header = new byte[4];
            await _stream.ReadExactlyAsync(header, timeout.Token);
            var payload = new byte[BitConverter.ToInt32(header)];
            await _stream.ReadExactlyAsync(payload, timeout.Token);
            var reader = new PacketReader(payload);
            return ((MainToGamePacket)reader.ReadInt32(), reader);
        }

        public void Dispose() => _client.Dispose();
    }
}
