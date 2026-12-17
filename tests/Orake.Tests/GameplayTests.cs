using System.Net.Sockets;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Persistence;
using Orake.Common.Protocol;
using Orake.GameServer;
using Orake.GameServer.Networking;

namespace Orake.Tests;

/// <summary>Phase 2 end to end: fake game clients create accounts and characters, enter the world, move and chat.</summary>
public sealed class GameplayTests : IAsyncLifetime
{
    private readonly string _dataDirectory = Path.Combine(Path.GetTempPath(), "orake-tests", Guid.NewGuid().ToString("N"));
    private IHost _server = null!;
    private int _port;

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

        var builder = Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["GameServer:Port"] = "0",
            ["GameServer:ListenAddress"] = "127.0.0.1",
            ["GameServer:DataDirectory"] = _dataDirectory,
            ["GameServer:MainServer:Host"] = "127.0.0.1",
            ["GameServer:MainServer:Port"] = "1", // nothing listens there; the link just keeps retrying
            ["GameServer:MainServer:ReconnectDelay"] = "00:01:00",
        });
        builder.Services.AddOptions<GameServerOptions>().Bind(builder.Configuration.GetSection(GameServerOptions.SectionName));
        builder.Services.AddGameServer();
        _server = builder.Build();
        await _server.StartAsync();
        _port = await _server.Services.GetRequiredService<ClientListener>().ListeningPort.WaitAsync(TimeSpan.FromSeconds(5));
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
    public async Task PlayersCreateCharactersEnterTheWorldMoveAndChat()
    {
        using var alice = await TestClient.ConnectAsync(_port);
        var aliceSlot = await CreateAndEnterAsync(alice, "alice", "Hero");
        using var bob = await TestClient.ConnectAsync(_port);
        var bobSlot = await CreateAndEnterAsync(bob, "bob", "Bobby");

        // Alice sees Bob arrive on the start map.
        var data = await alice.ReceiveUntilAsync(ServerPacket.PlayerData, r => r.ReadInt32() == bobSlot);
        data.ReadInt32(); // slot (checked by the filter)
        Assert.Equal("Bobby", data.ReadString());

        // Alice steps right; Bob sees it.
        var move = PacketWriter.ForMessage(ClientPacket.PlayerMove);
        move.WriteByte((byte)Direction.Right);
        move.WriteByte((byte)MovementType.Walking);
        move.WriteByte(14);
        move.WriteByte(9);
        await alice.SendAsync(move);
        var moved = await bob.ReceiveUntilAsync(ServerPacket.PlayerMove, r => r.ReadInt32() == aliceSlot);
        moved.ReadInt32();
        Assert.Equal(15, moved.ReadByte());

        // Map chat and a whisper.
        var say = PacketWriter.ForMessage(ClientPacket.SayMsg);
        say.WriteString("hi\u0001");
        await alice.SendAsync(say);
        var heard = await bob.ReceiveUntilAsync(ServerPacket.SayMsg);
        Assert.Equal("Hero", heard.ReadString());
        heard.ReadByte();
        heard.ReadByte();
        Assert.Equal("hi", heard.ReadString()); // control characters are stripped

        var tell = PacketWriter.ForMessage(ClientPacket.PlayerMsg);
        tell.WriteString("he");
        tell.WriteString("psst");
        await bob.SendAsync(tell);
        var whisper = await alice.ReceiveUntilAsync(ServerPacket.PlayerMsg, r => r.ReadString().StartsWith("From"));
        Assert.Equal(ServerPacket.PlayerMsg, whisper.Id);

        // Alice leaves: Bob is told, and her position is saved.
        alice.Dispose();
        await bob.ReceiveUntilAsync(ServerPacket.PlayerData, r => r.ReadInt32() == aliceSlot && r.ReadString().Length == 0);
        var saved = await Eventually(() =>
        {
            var path = Path.Combine(_dataDirectory, "accounts", "alice.bin");
            try
            {
                return File.Exists(path) ? Vb6Binary.Read<Account>(File.ReadAllBytes(path)) : null;
            }
            catch (IOException)
            {
                return null; // the server is swapping the new file in right now: look again
            }
        }, a => a?.Characters[1].X == 15);
        Assert.Equal("Hero", saved!.Characters[1].Name.Trim());
        Assert.Equal(7, saved.Characters[1].Sprite);
        Assert.True(File.Exists(Path.Combine(_dataDirectory, "banks", "alice.bin")));

        // The name is now taken for everyone.
        Assert.Contains("Hero", await File.ReadAllTextAsync(Path.Combine(_dataDirectory, "accounts", "charlist.txt")));
    }

    [Fact]
    public async Task LoginChecksCredentialsAndClientVersion()
    {
        using (var creator = await TestClient.ConnectAsync(_port))
        {
            await creator.SendAsync(NewAccount("carol", "secret"));
            await creator.ReceiveUntilAsync(ServerPacket.CharData);
        }

        using var client = await TestClient.ConnectAsync(_port);
        await client.SendAsync(Login("carol", "wrong", (2, 1, 0)));
        Assert.Equal("Incorrect password or username.", (await client.ReceiveUntilAsync(ServerPacket.AlertMsg)).ReadString());

        await client.SendAsync(Login("carol", "secret", (1, 0, 0)));
        Assert.StartsWith("You have an outdated client", (await client.ReceiveUntilAsync(ServerPacket.AlertMsg)).ReadString());

        await Eventually(() => File.Exists(Path.Combine(_dataDirectory, "accounts", "carol.bin")), exists => exists);
        await client.SendAsync(Login("carol", "secret", (2, 1, 0)));
        var characters = await client.ReceiveUntilAsync(ServerPacket.CharData);
        Assert.Equal(new string(' ', 12), characters.ReadString()); // no characters yet
    }

    internal static async Task<int> CreateAndEnterAsync(IGameTestClient client, string login, string characterName)
    {
        await client.SendAsync(NewAccount(login, "secret"));
        await client.ReceiveUntilAsync(ServerPacket.ClassesData);
        await client.ReceiveUntilAsync(ServerPacket.CharData);

        var newChar = PacketWriter.ForMessage(ClientPacket.RequestNewChar);
        newChar.WriteInt32(1);
        await client.SendAsync(newChar);
        var classes = await client.ReceiveUntilAsync(ServerPacket.NewCharClasses);
        Assert.Equal("Warrior", classes.ReadString());

        var addChar = PacketWriter.ForMessage(ClientPacket.AddChar);
        addChar.WriteString(characterName);
        addChar.WriteInt32((int)Sex.Male);
        addChar.WriteInt32(1);
        addChar.WriteInt32(0);
        for (var i = 0; i < 9; i++)
        {
            addChar.WriteInt16(0);
        }

        await client.SendAsync(addChar);
        var loginOk = await client.ReceiveUntilAsync(ServerPacket.LoginOk);
        var slot = loginOk.ReadInt32();

        var checkForMap = await client.ReceiveUntilAsync(ServerPacket.CheckForMap);
        checkForMap.ReadInt32();
        Assert.Equal(77, checkForMap.ReadInt32());
        await client.ReceiveUntilAsync(ServerPacket.InGame);

        var needMap = PacketWriter.ForMessage(ClientPacket.NeedMap);
        needMap.WriteByte(1);
        await client.SendAsync(needMap);
        var mapData = await client.ReceiveUntilAsync(ServerPacket.MapData);
        Assert.Equal(77, mapData.ReadInt32());
        await client.ReceiveUntilAsync(ServerPacket.MapDone);
        return slot;
    }

    private static PacketWriter NewAccount(string login, string password)
    {
        var p = PacketWriter.ForMessage(ClientPacket.NewAccount);
        p.WriteString(login);
        p.WriteString(password);
        p.WriteString("a@b.c");
        p.WriteString("00-11");
        p.WriteString("HD1");
        return p;
    }

    private static PacketWriter Login(string login, string password, (int Major, int Minor, int Revision) version)
    {
        var p = PacketWriter.ForMessage(ClientPacket.Login);
        p.WriteString(login);
        p.WriteString(password);
        p.WriteString("00-11");
        p.WriteString("HD1");
        p.WriteInt32(version.Major);
        p.WriteInt32(version.Minor);
        p.WriteInt32(version.Revision);
        return p;
    }

    internal static async Task<T> Eventually<T>(Func<T> read, Func<T, bool> done)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (true)
        {
            var value = read();
            if (done(value))
            {
                return value;
            }

            if (DateTime.UtcNow > deadline)
            {
                Assert.Fail("Condition was not met within 5 seconds.");
            }

            await Task.Delay(25);
        }
    }

    /// <summary>What the shared test flows need from a fake client, over TCP or WebSocket.</summary>
    internal interface IGameTestClient
    {
        Task SendAsync(PacketWriter packet);

        Task<Received> ReceiveUntilAsync(ServerPacket id, Func<PacketReader, bool>? filter = null, TimeSpan? within = null);
    }

    /// <summary>A minimal stand-in for the VB6 game client.</summary>
    internal sealed class TestClient : IGameTestClient, IDisposable
    {
        private readonly TcpClient _client;
        private readonly NetworkStream _stream;

        private TestClient(TcpClient client)
        {
            _client = client;
            _stream = client.GetStream();
        }

        public static async Task<TestClient> ConnectAsync(int port)
        {
            var client = new TcpClient();
            await client.ConnectAsync("127.0.0.1", port);
            return new TestClient(client);
        }

        public Task SendAsync(PacketWriter packet) => _stream.WriteAsync(FrameDecoder.Frame(packet.WrittenSpan)).AsTask();

        /// <summary>Skips packets until one with this id (and matching the optional filter) arrives.</summary>
        public Task<Received> ReceiveUntilAsync(ServerPacket id, Func<PacketReader, bool>? filter = null, TimeSpan? within = null) =>
            ReceiveAsync(id, null, filter, within);

        /// <summary>Skips packets until one with either id arrives.</summary>
        public Task<Received> ReceiveEitherAsync(ServerPacket id, ServerPacket orInstead, TimeSpan? within = null) =>
            ReceiveAsync(id, orInstead, null, within);

        private async Task<Received> ReceiveAsync(ServerPacket id, ServerPacket? orInstead, Func<PacketReader, bool>? filter, TimeSpan? within)
        {
            using var timeout = new CancellationTokenSource(within ?? TimeSpan.FromSeconds(10));
            var header = new byte[4];
            while (true)
            {
                await _stream.ReadExactlyAsync(header, timeout.Token);
                var payload = new byte[BitConverter.ToInt32(header)];
                await _stream.ReadExactlyAsync(payload, timeout.Token);
                var reader = new PacketReader(payload);
                var received = (ServerPacket)reader.ReadInt32();
                if (received == orInstead)
                {
                    return new Received(received, payload[4..]);
                }

                if (received != id)
                {
                    continue;
                }

                if (filter is null || filter(new PacketReader(payload[4..])))
                {
                    return new Received(id, payload[4..]);
                }
            }
        }

        public void Dispose() => _client.Dispose();
    }

    internal sealed class Received(ServerPacket id, byte[] body)
    {
        private readonly PacketReader _reader = new(body);

        public ServerPacket Id { get; } = id;

        public int ReadInt32() => _reader.ReadInt32();

        public byte ReadByte() => _reader.ReadByte();

        public string ReadString() => _reader.ReadString();

        public short ReadInt16() => _reader.ReadInt16();
    }
}
