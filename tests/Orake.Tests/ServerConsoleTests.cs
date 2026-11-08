using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Persistence;
using Orake.Common.Protocol;
using Orake.Common.Storage;
using Orake.GameServer;
using Orake.GameServer.Networking;
using Orake.GameServer.Operator;
using Orake.GameServer.World;
using Orake.Storage.LegacyFiles;
using static Orake.Tests.GameplayTests;

namespace Orake.Tests;

/// <summary>Phase 4 server console: the operator commands that replace the VB6 server form.</summary>
public sealed class ServerConsoleTests : IAsyncLifetime
{
    private const int Sword = 1;

    private readonly string _dataDirectory = Path.Combine(Path.GetTempPath(), "orake-tests", Guid.NewGuid().ToString("N"));
    private IHost _server = null!;
    private int _port;

    private ServerCommands Commands => _server.Services.GetRequiredService<ServerCommands>();

    private ClientSessions Sessions => _server.Services.GetRequiredService<ClientSessions>();

    private GameLoop Loop => _server.Services.GetRequiredService<GameLoop>();

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_dataDirectory);
        await File.WriteAllTextAsync(Path.Combine(_dataDirectory, "classes.ini"), """
            [CLASS1]
            Name=Warrior
            MaleSprite=7
            FemaleSprite=9
            """);

        var stores = new LegacyGameContentStores(new LegacyFileLayout(_dataDirectory));
        await stores.Items.SaveAsync(Sword, new ItemDefinition { Name = "Sword".PadRight(20), Type = (byte)ItemType.None });
        await stores.Maps.SaveAsync(77, new MapDefinition { Name = "Town".PadRight(20) });
        await stores.Maps.SaveAsync(78, new MapDefinition { Name = "Field".PadRight(20) });

        var builder = Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["GameServer:Port"] = "0",
            ["GameServer:ListenAddress"] = "127.0.0.1",
            ["GameServer:DataDirectory"] = _dataDirectory,
            ["GameServer:MainServer:Host"] = "127.0.0.1",
            ["GameServer:MainServer:Port"] = "1",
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
    public async Task GlobalMessageReachesPlayers()
    {
        using var client = await TestClient.ConnectAsync(_port);
        await CreateAndEnterAsync(client, "erin", "Erin");

        Assert.Equal(["Sent: Hello  everyone"], await Commands.ExecuteAsync("say Hello  everyone"));
        var message = await client.ReceiveUntilAsync(ServerPacket.GlobalMsg);
        Assert.Equal("Hello  everyone", message.ReadString());
        Assert.Equal((int)ChatColor.White, message.ReadInt32());
    }

    [Fact]
    public async Task KickAlertsAndDisconnectsThePlayer()
    {
        using var client = await TestClient.ConnectAsync(_port);
        await CreateAndEnterAsync(client, "erin", "Erin");

        Assert.Equal(["Nobody is not playing."], await Commands.ExecuteAsync("kick Nobody"));
        Assert.Equal(["Kicked Erin."], await Commands.ExecuteAsync("kick erin spamming the chat"));
        var alert = await client.ReceiveUntilAsync(ServerPacket.AlertMsg);
        Assert.Equal("You have been kicked from the server. Reason: spamming the chat", alert.ReadString());
        await Eventually(() => Sessions.Count, count => count == 0);
    }

    [Fact]
    public async Task WorldBlessingsToggleOnAndOff()
    {
        using var client = await TestClient.ConnectAsync(_port);
        await CreateAndEnterAsync(client, "erin", "Erin");
        var world = _server.Services.GetRequiredService<GameWorld>();

        Assert.Equal(["minutes must be a number from 1 to 1440."], await Commands.ExecuteAsync("bless1 2000"));
        Assert.Equal(["World Blessing 1 is on for 5 minute(s)."], await Commands.ExecuteAsync("bless1 5"));
        var bless = await client.ReceiveUntilAsync(ServerPacket.WorldBless);
        Assert.Equal(300, bless.ReadInt32());
        Assert.Equal(0, bless.ReadInt32());
        Assert.Equal("The World's Blessing 1 (+30% exp bonus) has begun!", (await client.ReceiveUntilAsync(ServerPacket.GlobalMsg)).ReadString());

        await Commands.ExecuteAsync("bless2 1");
        Assert.Equal("The World's Blessing 2 (+50% exp bonus) has begun!", (await client.ReceiveUntilAsync(ServerPacket.GlobalMsg)).ReadString());
        Assert.True(await Loop.InvokeAsync(() => world.WorldBless && world.WorldBless2));

        Assert.Equal(["World Blessing 1 is off."], await Commands.ExecuteAsync("bless1 off"));
        var off = await client.ReceiveUntilAsync(ServerPacket.WorldBless, r => r.ReadInt32() == 0);
        Assert.Equal(0, off.ReadInt32());
        Assert.InRange(off.ReadInt32(), 55, 60);
        Assert.False(await Loop.InvokeAsync(() => world.WorldBless));
        Assert.True(await Loop.InvokeAsync(() => world.WorldBless2));
    }

    [Fact]
    public async Task ShutdownWarnsKicksSavesAndStops()
    {
        using var client = await TestClient.ConnectAsync(_port);
        await CreateAndEnterAsync(client, "erin", "Erin");
        var lifetime = _server.Services.GetRequiredService<IHostApplicationLifetime>();
        var stopping = new TaskCompletionSource();
        lifetime.ApplicationStopping.Register(() => stopping.TrySetResult());

        Assert.Equal(["Shutting down in 2 seconds."], await Commands.ExecuteAsync("shutdown 2"));
        Assert.StartsWith("Already shutting down", (await Commands.ExecuteAsync("shutdown")).Single());
        Assert.Equal(
            "Attention, the server will shutdown and restart in 2 seconds! Please log out now!",
            (await client.ReceiveUntilAsync(ServerPacket.GlobalMsg)).ReadString());
        Assert.Equal("The server has shut down!", (await client.ReceiveUntilAsync(ServerPacket.AlertMsg)).ReadString());

        // Logins are refused during the countdown.
        using var late = await TestClient.ConnectAsync(_port);
        await late.SendAsync(Login("erin", "secret"));
        Assert.Equal("Server is either rebooting or being shutdown.", (await late.ReceiveUntilAsync(ServerPacket.AlertMsg)).ReadString());

        await stopping.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var saved = await _server.Services.GetRequiredService<IAccountStore>().LoadAsync("erin");
        Assert.Equal("Erin", saved!.Characters[1].Name.Trim());
    }

    [Fact]
    public async Task ShutdownCanBeCanceled()
    {
        using var client = await TestClient.ConnectAsync(_port);
        await CreateAndEnterAsync(client, "erin", "Erin");

        Assert.Equal(["The server is not shutting down."], await Commands.ExecuteAsync("shutdown cancel"));
        await Commands.ExecuteAsync("shutdown 30");
        await client.ReceiveUntilAsync(ServerPacket.GlobalMsg, r => r.ReadString().StartsWith("Attention"));
        Assert.Equal(["Shutdown canceled."], await Commands.ExecuteAsync("shutdown cancel"));
        var canceled = await client.ReceiveUntilAsync(ServerPacket.GlobalMsg);
        Assert.Equal("Server shutdown canceled.", canceled.ReadString());
        Assert.Equal((int)ChatColor.BrightBlue, canceled.ReadInt32());
        Assert.False(_server.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping.IsCancellationRequested);
    }

    [Fact]
    public async Task AccountEditorChangesOfflineAccounts()
    {
        using (var client = await TestClient.ConnectAsync(_port))
        {
            await CreateAndEnterAsync(client, "erin", "Erin");
        }

        await Eventually(() => Sessions.Count, count => count == 0);
        var accounts = _server.Services.GetRequiredService<IAccountStore>();
        await Eventually(() => StoredAccount("erin")?.Characters[1].Name.Trim(), name => name == "Erin");

        Assert.Equal(["Access set to 3 (Developer)."], await Commands.ExecuteAsync("account erin access 3"));
        Assert.Equal(["Account frozen."], await Commands.ExecuteAsync("account erin freeze on"));
        Assert.Equal(["Member until 12/31/2030."], await Commands.ExecuteAsync("account erin member on 12/31/2030"));
        Assert.Equal(["Erin inventory slot 2: Sword (#1) x 5"], await Commands.ExecuteAsync("account erin setinv 1 2 1 5"));
        Assert.Equal(["Bank tab 1 slot 3: Sword (#1) x 7"], await Commands.ExecuteAsync("account erin setbank 1 3 1 7"));
        Assert.Equal(["Character 1: Erin, level 1, class 1, sprite 7, map 78 (3, 4), PK 0"], await Commands.ExecuteAsync("account erin char 1 pos 78 3 4"));
        Assert.Equal(["Password changed."], await Commands.ExecuteAsync("account erin password hunter2"));
        Assert.Equal(["There is no account named nobody."], await Commands.ExecuteAsync("account nobody show"));

        var account = await accounts.LoadAsync("erin");
        Assert.Equal(3, account!.Access);
        Assert.Equal(1, account.IsFrozen);
        Assert.Equal(1, account.IsMember);
        Assert.Equal("12/31/2030", account.DateCount.Trim());
        Assert.Equal(Sword, account.Characters[1].Inventory[2].ItemNum);
        Assert.Equal(5, account.Characters[1].Inventory[2].Value);
        Assert.Equal(78, account.Characters[1].Map);
        Assert.Equal("hunter2", account.Password.Trim());
        var banks = await accounts.LoadBanksAsync("erin");
        Assert.Equal(7, banks.Tabs[1].Items[3].Value);

        var shown = await Commands.ExecuteAsync("account erin");
        Assert.Contains("Access: 3 (Developer) | Member: yes, until 12/31/2030 | Frozen: yes", shown);
        Assert.Equal(["2: Sword (#1) x 5"], await Commands.ExecuteAsync("account erin inv 1"));
    }

    [Fact]
    public async Task AccountEditorChangesOnlineAccountsLive()
    {
        using var client = await TestClient.ConnectAsync(_port);
        await CreateAndEnterAsync(client, "erin", "Erin");

        Assert.Equal(["Erin inventory slot 1: Sword (#1) x 3"], await Commands.ExecuteAsync("account erin setinv 1 1 1 3"));
        var update = await client.ReceiveUntilAsync(ServerPacket.PlayerInvUpdate);
        Assert.Equal(1, update.ReadInt32());
        Assert.Equal(Sword, update.ReadInt32());
        Assert.Equal(3, update.ReadInt32());
        Assert.Equal("Your account was edited by an administrator!", (await client.ReceiveUntilAsync(ServerPacket.PlayerMsg)).ReadString());

        Assert.StartsWith("erin is online", (await Commands.ExecuteAsync("account erin char 1 sprite 3")).Single());

        var accounts = _server.Services.GetRequiredService<IAccountStore>();
        await Eventually(() => StoredAccount("erin")?.Characters[1].Inventory[1].Value, value => value == 3);
    }

    [Fact]
    public async Task MaintenanceModeRefusesNewConnections()
    {
        Assert.Equal(["Maintenance mode is on."], await Commands.ExecuteAsync("maintenance on"));
        using (var client = await TestClient.ConnectAsync(_port))
        {
            Assert.StartsWith("The server is currently under maintenance.", (await client.ReceiveUntilAsync(ServerPacket.AlertMsg)).ReadString());
        }

        Assert.Equal(["Maintenance mode is off."], await Commands.ExecuteAsync("maintenance off"));
        using var allowed = await TestClient.ConnectAsync(_port);
        await CreateAndEnterAsync(allowed, "erin", "Erin");
    }

    [Fact]
    public async Task BlockedIpsAreDisconnectedAndRefused()
    {
        using var client = await TestClient.ConnectAsync(_port);
        await CreateAndEnterAsync(client, "erin", "Erin");

        Assert.Equal(["Blocked 127.0.0.1; disconnected 1 client(s)."], await Commands.ExecuteAsync("blockip 127.0.0.1"));
        Assert.Equal(["127.0.0.1"], await Commands.ExecuteAsync("blockedips"));
        Assert.Contains("127.0.0.1", await File.ReadAllTextAsync(Path.Combine(_dataDirectory, "blockip.txt")));
        await Eventually(() => Sessions.Count, count => count == 0);

        using (var refused = await TestClient.ConnectAsync(_port))
        {
            await Assert.ThrowsAnyAsync<Exception>(() => refused.ReceiveUntilAsync(ServerPacket.PlayersOnline, within: TimeSpan.FromSeconds(3)));
        }

        Assert.Equal(0, Sessions.Count);
        await Commands.ExecuteAsync("unblockip 127.0.0.1");
        using var welcome = await TestClient.ConnectAsync(_port);
        await welcome.ReceiveUntilAsync(ServerPacket.PlayersOnline);
    }

    [Fact]
    public async Task OperatorActionsOnPlayers()
    {
        using var client = await TestClient.ConnectAsync(_port);
        await CreateAndEnterAsync(client, "erin", "Erin");

        Assert.Equal(["Erin now has access 4 (Admin)."], await Commands.ExecuteAsync("access Erin 4"));
        Assert.Equal("You have been granted administrator access.", (await client.ReceiveUntilAsync(ServerPacket.PlayerMsg)).ReadString());

        await Commands.ExecuteAsync("member Erin month");
        Assert.Equal("You have been granted one month of membership access.", (await client.ReceiveUntilAsync(ServerPacket.PlayerMsg)).ReadString());

        await Commands.ExecuteAsync("mute Erin");
        Assert.Equal("You have been muted by the server.", (await client.ReceiveUntilAsync(ServerPacket.PlayerMsg)).ReadString());
        Assert.True(await _server.Services.GetRequiredService<IMuteList>().IsMutedAsync("Erin"));
        await Commands.ExecuteAsync("unmute Erin");
        Assert.Equal("You have been unmuted by the server.", (await client.ReceiveUntilAsync(ServerPacket.PlayerMsg)).ReadString());

        await Commands.ExecuteAsync("captcha #1");
        await client.ReceiveUntilAsync(ServerPacket.CCC);

        var botCheck = (await Commands.ExecuteAsync("botcheck Erin")).Single();
        Assert.StartsWith("Sent the bot check to Erin (code ", botCheck);
        var bot = (await client.ReceiveUntilAsync(ServerPacket.PlayerMsg, r => r.ReadString().StartsWith("[System]", StringComparison.Ordinal))).ReadString();
        Assert.Contains(botCheck["Sent the bot check to Erin (code ".Length..^2], bot);

        Assert.Contains("[001] erin | Erin | map 77", (await Commands.ExecuteAsync("players"))[0]);
        Assert.StartsWith("Game time: (", (await Commands.ExecuteAsync("time")).Single());
        Assert.StartsWith("The match did not start", (await Commands.ExecuteAsync("deathmatch")).Single());

        Assert.Equal(["Erin (erin, 127.0.0.1) has been banned."], await Commands.ExecuteAsync("ban Erin botting"));
        Assert.Equal("Erin has been banned from Orake Classic! Reason: botting", (await client.ReceiveUntilAsync(ServerPacket.AdminMsg)).ReadString());
        Assert.Equal(
            "You have been banned from the server and can no longer play. Reason: botting",
            (await client.ReceiveUntilAsync(ServerPacket.AlertMsg)).ReadString());
        Assert.Equal("1", await _server.Services.GetRequiredService<ISecurityList>().GetAsync(SecurityListKind.AccountLock, "erin"));
    }

    [Fact]
    public async Task UpdateAllBumpsContentRevisions()
    {
        var world = _server.Services.GetRequiredService<GameWorld>();
        var before = await Loop.InvokeAsync(() => (short[])world.DataRevisions.Clone());
        await Commands.ExecuteAsync("updateall");
        var after = await Loop.InvokeAsync(() => (short[])world.DataRevisions.Clone());
        Assert.Equal(before[(int)DataRevision.Item] + 1, after[(int)DataRevision.Item]);
        var stored = await _server.Services.GetRequiredService<IGameContentStores>().LoadDataRevisionsAsync();
        Assert.Equal(after[(int)DataRevision.Pet], stored[(int)DataRevision.Pet]);
    }

    [Fact]
    public async Task LogSwitchesFilterTheirCategories()
    {
        var switches = new LogSwitches();
        var services = new ServiceCollection();
        services.AddSingleton(switches);
        services.AddLogging(logging => logging.AddProvider(new NullProvider()));
        services.ConfigureOptions<LogSwitchFilters>();
        using var provider = services.BuildServiceProvider();
        var loggers = provider.GetRequiredService<ILoggerFactory>();
        var events = loggers.CreateLogger(LogSwitches.EventLogCategory);
        var game = loggers.CreateLogger("Orake.GameServer.GameLoop");

        Assert.True(events.IsEnabled(LogLevel.Information));
        Assert.False(game.IsEnabled(LogLevel.Debug));
        Assert.Equal(["Expected on or off."], await Commands.ExecuteAsync("logs events maybe"));

        switches.EventLogs = false;
        switches.RespondLog = true;
        Assert.False(events.IsEnabled(LogLevel.Information));
        Assert.True(game.IsEnabled(LogLevel.Debug));
    }

    [Fact]
    public async Task UnknownCommandsAndHelp()
    {
        Assert.Equal(["Unknown command. Type 'help'."], await Commands.ExecuteAsync("frobnicate"));
        Assert.Empty(await Commands.ExecuteAsync("   "));
        Assert.Contains(await Commands.ExecuteAsync("help"), line => line.StartsWith("shutdown"));
        Assert.StartsWith("Server #1: 0 connected", (await Commands.ExecuteAsync("status"))[0]);
    }

    private Account? StoredAccount(string login)
    {
        var path = Path.Combine(_dataDirectory, "accounts", login + ".bin");
        try
        {
            return File.Exists(path) ? Vb6Binary.Read<Account>(File.ReadAllBytes(path)) : null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    private static PacketWriter Login(string login, string password)
    {
        var p = PacketWriter.ForMessage(ClientPacket.Login);
        p.WriteString(login);
        p.WriteString(password);
        p.WriteString("00-11");
        p.WriteString("HD1");
        p.WriteInt32(2);
        p.WriteInt32(1);
        p.WriteInt32(0);
        return p;
    }

    private sealed class NullProvider : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => new NullLogger();

        public void Dispose()
        {
        }

        private sealed class NullLogger : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
            }
        }
    }
}
