using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Orake.Client.Core;
using Orake.Common.Game;
using Orake.Common.Protocol;
using Orake.GameServer;
using Orake.GameServer.Networking;

namespace Orake.Tests;

/// <summary>
/// A real game server and the ported client core (<see cref="GameClient"/>). The client's packet layouts were written
/// from the VB6 client source and the server's from the VB6 server source, so these tests check that the two agree.
/// </summary>
public sealed class ClientCoreTests : IAsyncLifetime
{
    private readonly ClientTestServer _server = new();

    public Task InitializeAsync() => _server.StartAsync();

    public Task DisposeAsync() => _server.DisposeAsync().AsTask();

    [Fact]
    public async Task ClientsCreateCharactersEnterTheWorldAndSeeEachOtherMove()
    {
        var alerts = new List<string>();
        using var alice = await _server.ConnectAsync();
        alice.Events.Alert += alerts.Add;
        await ClientTestServer.CreateAndEnterAsync(alice, "alice", "Hero");

        Assert.True(alice.State.InGame);
        Assert.Equal("Warrior", alice.State.Classes[1].Name.Trim());
        Assert.Equal([7, 8], alice.State.Classes[1].MaleSprites);
        Assert.Equal(77, alice.State.MapNumber);
        var me = alice.State.Me!;
        Assert.Equal("Hero", me.Name);
        Assert.Equal(77, me.Map);
        Assert.Equal(7, me.Sprite);
        Assert.Equal(1, me.Class);

        using var bob = await _server.ConnectAsync();
        await ClientTestServer.CreateAndEnterAsync(bob, "bob", "Bobby");

        // Each sees the other on the map.
        var bobIndex = bob.State.MyIndex;
        await alice.WaitUntilAsync(() => alice.State.Players[bobIndex].Name == "Bobby");
        await bob.WaitUntilAsync(() => bob.State.Players[alice.State.MyIndex].Name == "Hero");

        // Alice steps right; Bob sees her arrive on the next tile, walking.
        var startX = me.X;
        alice.World.Move(Direction.Right);
        Assert.Equal(startX + 1, me.X);
        var aliceOnBob = bob.State.Players[alice.State.MyIndex];
        await bob.WaitUntilAsync(() => aliceOnBob.X == startX + 1);
        Assert.Equal(Direction.Right, aliceOnBob.Dir);
        Assert.Equal(MovementType.Walking, aliceOnBob.Moving);
        Assert.Equal(-32, aliceOnBob.XOffset);

        // Alice turns; Bob sees it.
        me.Dir = Direction.Up;
        alice.World.SendPlayerDir();
        await bob.WaitUntilAsync(() => aliceOnBob.Dir == Direction.Up);

        // Alice leaves; Bob forgets her.
        alice.Disconnect();
        await bob.WaitUntilAsync(() => !aliceOnBob.IsPlaying || bob.State.Players[alice.State.MyIndex].Name.Length == 0);
        Assert.Empty(alerts);
    }

    [Fact]
    public async Task LoggingBackInUsesTheCachedMapAndShowsTheCharacterScreen()
    {
        var cache = new Orake.Client.Core.State.InMemoryClientCache();
        using (var first = await _server.ConnectAsync(cache))
        {
            await ClientTestServer.CreateAndEnterAsync(first, "carol", "Carol");
        }

        Assert.True(cache.TryLoadMap(77, out _));

        using var again = await _server.ConnectAsync(cache);
        var characterScreen = false;
        again.Events.CharacterScreen += () => characterScreen = true;
        again.Login.SendLogin("carol", "secret");
        await again.WaitUntilAsync(() => characterScreen);
        Assert.Equal("Carol", again.State.Characters[1].Name.Trim());
        Assert.True(again.State.Characters[1].IsUsed);
        Assert.False(again.State.Characters[2].IsUsed);

        var mapDataArrived = false;
        again.Events.PacketHandled += p => mapDataArrived |= p == ServerPacket.MapData;
        again.Login.SendRequestUseChar(1);
        await again.WaitUntilAsync(() => again.State.InGame && again.State.CanMove);
        Assert.False(mapDataArrived); // the cached revision matched, so the map wasn't sent again
        Assert.Equal("Carol", again.State.Me!.Name);
    }

    [Fact]
    public async Task ServerAlertsReachTheClient()
    {
        using var client = await _server.ConnectAsync();
        string? alert = null;
        client.Events.Alert += m => alert = m;
        client.Login.SendLogin("nobody", "wrong");
        await client.WaitUntilAsync(() => alert is not null);
        Assert.False(client.State.InGame);
    }
}

/// <summary>A game server on a temporary data folder, for client tests.</summary>
internal sealed class ClientTestServer : IAsyncDisposable
{
    private readonly string _dataDirectory = Path.Combine(Path.GetTempPath(), "orake-tests", Guid.NewGuid().ToString("N"));
    private IHost _host = null!;

    public int Port { get; private set; }

    public IServiceProvider Services => _host.Services;

    public string DataDirectory => _dataDirectory;

    public Task StartAsync(Action<string>? prepareData = null) =>
        StartAsync(directory =>
        {
            prepareData?.Invoke(directory);
            return Task.CompletedTask;
        });

    /// <summary>
    /// <paramref name="prepareData"/> is awaited, never waited on: xUnit runs tests on as many threads as there are
    /// cores, so on a two-core machine two blocked setups would hold the very threads their saves need to finish.
    /// </summary>
    public async Task StartAsync(Func<string, Task> prepareData)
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
        await prepareData(_dataDirectory);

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
        _host = builder.Build();
        await _host.StartAsync();
        Port = await _host.Services.GetRequiredService<ClientListener>().ListeningPort.WaitAsync(TimeSpan.FromSeconds(5));
    }

    public async Task<GameClient> ConnectAsync(Orake.Client.Core.State.IClientCache? cache = null)
    {
        var client = new GameClient(cache);
        await client.ConnectAsync("127.0.0.1", Port);
        return client;
    }

    /// <summary>Registers an account, creates a character in slot 1 and waits until the map is loaded.</summary>
    public static async Task CreateAndEnterAsync(GameClient client, string login, string characterName, string password = "secret")
    {
        var characterScreen = false;
        var newCharacterScreen = false;
        client.Events.CharacterScreen += () => characterScreen = true;
        client.Events.NewCharacterScreen += () => newCharacterScreen = true;

        client.Login.SendNewAccount(login, password, $"{login}@example.com");
        await client.WaitUntilAsync(() => characterScreen);

        client.Login.SendRequestNewChar(1);
        await client.WaitUntilAsync(() => newCharacterScreen);

        client.Login.SendAddChar(characterName, Sex.Male, 1, 0);
        await client.WaitUntilAsync(() => client.State.InGame && client.State.CanMove && client.State.Me?.Name == characterName);
    }

    public async ValueTask DisposeAsync()
    {
        await _host.StopAsync();
        _host.Dispose();
        if (Directory.Exists(_dataDirectory))
        {
            Directory.Delete(_dataDirectory, recursive: true);
        }
    }
}

public sealed class ClientTimerTests
{
    [Fact]
    public void TheOneSecondTimersRunOnlyInGameAndOncePerSecond()
    {
        using var client = new GameClient();
        var state = client.State;
        state.Session.GameSecondsPerSecond = 30;
        state.Session.GameSeconds = 50;
        state.Session.GameMinutes = 59;
        state.Session.GameHours = 23;
        state.Session.CtfTime = 2;
        state.WorldBlessTimer1 = 1;
        state.Combat.Buffs[1].Type = BuffType.AddHp;
        state.Combat.Buffs[1].Timer = 5;
        var seconds = 0;
        client.Events.SecondElapsed += () => seconds++;

        client.Update(1_000); // not in game yet: nothing runs
        Assert.Equal(50, state.Session.GameSeconds);

        state.InGame = true;
        client.Update(1_500); // first second not up yet
        Assert.Equal(0, seconds);
        client.Update(2_100);
        Assert.Equal(1, seconds);
        Assert.Equal((0, 0, 0), (state.Session.GameHours, state.Session.GameMinutes, state.Session.GameSeconds)); // 23:59:50 + 30 s wraps
        Assert.Equal(1, state.Session.CtfTime);
        Assert.Equal(0, state.WorldBlessTimer1);
        Assert.Equal(4, state.Combat.Buffs[1].Timer);

        client.Update(2_500); // same second
        Assert.Equal(1, seconds);
        client.Update(3_200);
        Assert.Equal(2, seconds);
        Assert.Equal(30, state.Session.GameSeconds);
    }
}
