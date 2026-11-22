using System.Net.Sockets;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Protocol;
using Orake.Common.Storage;
using Orake.GameServer;
using Orake.GameServer.Networking;
using Orake.MainServer;

namespace Orake.Tests;

/// <summary>A real main server and game server talking over TCP, with fake peers on the other ends.</summary>
public sealed class GameServerIntegrationTests : IAsyncLifetime
{
    private readonly string _dataDirectory = Path.Combine(Path.GetTempPath(), "orake-tests", Guid.NewGuid().ToString("N"));
    private MainServerHub _hub = null!;
    private int _hubPort;
    private IHost _gameServer = null!;

    public async Task InitializeAsync()
    {
        _hub = new MainServerHub(
            Options.Create(new MainServerOptions { Port = 0, ListenAddress = "127.0.0.1", MaxGameServers = 4 }),
            new InMemoryRedeemCodeStore(10),
            NullLogger<MainServerHub>.Instance);
        await _hub.StartAsync(CancellationToken.None);
        _hubPort = await _hub.ListeningPort.WaitAsync(TimeSpan.FromSeconds(5));

        var builder = Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["GameServer:Port"] = "0",
            ["GameServer:ListenAddress"] = "127.0.0.1",
            ["GameServer:ServerNumber"] = "1",
            ["GameServer:DataDirectory"] = _dataDirectory,
            ["GameServer:MainServer:Host"] = "127.0.0.1",
            ["GameServer:MainServer:Port"] = _hubPort.ToString(),
            ["GameServer:MainServer:ReconnectDelay"] = "00:00:00.200",
        });
        builder.Services.AddOptions<GameServerOptions>().Bind(builder.Configuration.GetSection(GameServerOptions.SectionName));
        builder.Services.AddGameServer();
        _gameServer = builder.Build();
        await _gameServer.StartAsync();
    }

    public async Task DisposeAsync()
    {
        if (_gameServer is not null)
        {
            await _gameServer.StopAsync();
            _gameServer.Dispose();
        }

        await _hub.StopAsync(CancellationToken.None);
        _hub.Dispose();
        if (Directory.Exists(_dataDirectory))
        {
            Directory.Delete(_dataDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task GameServerJoinsTheNetworkAndAppliesRelays()
    {
        var link = _gameServer.Services.GetRequiredService<MainServerLink>();
        var loop = _gameServer.Services.GetRequiredService<GameLoop>();
        var accounts = _gameServer.Services.GetRequiredService<IAccountStore>();
        await Eventually(() => loop.InvokeAsync(() => link.ServerIndex == 1));

        // Bob already has four bank tabs on this server.
        var banks = new PlayerBanks();
        for (var tab = 1; tab <= 4; tab++)
        {
            banks.Tabs[tab].Items[1].ItemNum = tab * 100;
        }

        await accounts.SaveBanksAsync("bob", banks);

        // Another game server joins and relays bob's tab 3 and a player coming online.
        using var other = await FakePeer.ConnectAsync(_hubPort);
        Assert.Equal((int)MainToGamePacket.PlayerOnline, (await other.ReceiveAsync()).Id);

        var tab3 = new Bank();
        tab3.Items[1].ItemNum = 333;
        var bankPacket = PacketWriter.ForMessage(GameToMainPacket.PlayerBankToServer);
        bankPacket.WriteString("bob");
        bankPacket.WriteByte(3);
        RelayWireFormat.WriteBank(bankPacket, tab3);
        await other.SendAsync(bankPacket);

        var online = PacketWriter.ForMessage(GameToMainPacket.PlayerOnline);
        online.WriteInt32(5);
        online.WriteString("alice");
        online.WriteString("Ali");
        online.WriteByte(2);
        await other.SendAsync(online);

        await Eventually(async () => (await accounts.LoadBanksAsync("bob")).Tabs[3].Items[1].ItemNum == 333);
        Assert.Equal(100, (await accounts.LoadBanksAsync("bob")).Tabs[1].Items[1].ItemNum);
        await Eventually(() => loop.InvokeAsync(() => link.FindAccountServer("alice") == 2));
    }

    [Fact]
    public async Task ClientsGetTheConnectSequenceAndOversizedPacketsDisconnect()
    {
        var listener = _gameServer.Services.GetRequiredService<ClientListener>();
        var port = await listener.ListeningPort.WaitAsync(TimeSpan.FromSeconds(5));

        using var client = await FakePeer.ConnectAsync(port);
        var (id, reader) = await client.ReceiveAsync();
        Assert.Equal((int)ServerPacket.PlayersOnline, id);
        Assert.Equal(0, reader.ReadInt32());
        // (The high-index broadcast only goes to players already in game, as in VB6.)

        var oversized = new PacketWriter();
        oversized.WriteBytes(new byte[1000]);
        await client.SendAsync(oversized);

        await client.AssertClosedAsync();
        var sessions = _gameServer.Services.GetRequiredService<ClientSessions>();
        var loop = _gameServer.Services.GetRequiredService<GameLoop>();
        await Eventually(() => loop.InvokeAsync(() => sessions.Count == 0));
    }

    private static async Task Eventually(Func<Task<bool>> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!await condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                Assert.Fail("Condition was not met within 5 seconds.");
            }

            await Task.Delay(25);
        }
    }

    private sealed class FakePeer : IDisposable
    {
        private readonly TcpClient _client;
        private readonly NetworkStream _stream;

        private FakePeer(TcpClient client)
        {
            _client = client;
            _stream = client.GetStream();
        }

        public static async Task<FakePeer> ConnectAsync(int port)
        {
            var client = new TcpClient();
            await client.ConnectAsync("127.0.0.1", port);
            return new FakePeer(client);
        }

        public Task SendAsync(PacketWriter packet) => _stream.WriteAsync(FrameDecoder.Frame(packet.WrittenSpan)).AsTask();

        public async Task<(int Id, PacketReader Reader)> ReceiveAsync()
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var header = new byte[4];
            await _stream.ReadExactlyAsync(header, timeout.Token);
            var payload = new byte[BitConverter.ToInt32(header)];
            await _stream.ReadExactlyAsync(payload, timeout.Token);
            var reader = new PacketReader(payload);
            return (reader.ReadInt32(), reader);
        }

        public async Task AssertClosedAsync()
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var buffer = new byte[256];
            while (true)
            {
                int read;
                try
                {
                    read = await _stream.ReadAsync(buffer, timeout.Token);
                }
                catch (IOException)
                {
                    return; // reset by the server
                }

                if (read == 0)
                {
                    return;
                }
            }
        }

        public void Dispose() => _client.Dispose();
    }
}
