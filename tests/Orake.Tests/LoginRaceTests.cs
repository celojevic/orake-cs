using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Protocol;
using Orake.Common.Storage;
using Orake.GameServer;
using Orake.GameServer.Networking;
using Orake.Storage.LegacyFiles;

namespace Orake.Tests;

/// <summary>Two connections logging into one account at the same moment, with storage that takes its time.</summary>
public sealed class LoginRaceTests : IAsyncLifetime
{
    private readonly string _dataDirectory = Path.Combine(Path.GetTempPath(), "orake-tests", Guid.NewGuid().ToString("N"));
    private IHost _server = null!;
    private SlowAccountStore _accounts = null!;
    private int _port;

    public async Task InitializeAsync()
    {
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
        builder.Services.AddSingleton<LegacyFileAccountStore>();
        builder.Services.AddSingleton(sp => new SlowAccountStore(sp.GetRequiredService<LegacyFileAccountStore>()));
        builder.Services.AddSingleton<IAccountStore>(sp => sp.GetRequiredService<SlowAccountStore>());
        _server = builder.Build();
        await _server.StartAsync();
        _accounts = _server.Services.GetRequiredService<SlowAccountStore>();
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
    public async Task OnlyOneOfTwoLoginsAtTheSameMomentGetsTheAccount()
    {
        await _accounts.SaveAsync(new Account { Login = "dave".PadRight(12), Password = "secret".PadRight(20) });

        // Both logins pass the "already logged in" check, then wait for storage to load the account.
        _accounts.HoldLoads();
        using var first = await GameplayTests.TestClient.ConnectAsync(_port);
        using var second = await GameplayTests.TestClient.ConnectAsync(_port);
        await first.SendAsync(Login("dave", "secret"));
        await second.SendAsync(Login("dave", "secret"));
        await GameplayTests.Eventually(() => _accounts.LoadsWaiting, waiting => waiting >= 2);
        _accounts.ReleaseLoads();

        var sessions = _server.Services.GetRequiredService<ClientSessions>();
        var loop = _server.Services.GetRequiredService<GameLoop>();
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (await loop.InvokeAsync(() => sessions.All.Any(s => s.LoginInProgress)))
        {
            Assert.True(DateTime.UtcNow < deadline, "The logins did not finish within 5 seconds.");
            await Task.Delay(25);
        }

        var loggedIn = await loop.InvokeAsync(() => sessions.All.Count(s => s.Login == "dave"));
        Assert.Equal(1, loggedIn);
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

    /// <summary>The account files, with loads that can be held back like a slow database's.</summary>
    private sealed class SlowAccountStore(IAccountStore inner) : IAccountStore
    {
        private TaskCompletionSource? _loads;
        private int _loadsWaiting;

        public int LoadsWaiting => Volatile.Read(ref _loadsWaiting);

        public void HoldLoads() => _loads = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        public void ReleaseLoads() => _loads?.TrySetResult();

        public Task<bool> ExistsAsync(string login, CancellationToken cancellationToken = default) => inner.ExistsAsync(login, cancellationToken);

        public async Task<Account?> LoadAsync(string login, CancellationToken cancellationToken = default)
        {
            if (_loads is { } gate)
            {
                Interlocked.Increment(ref _loadsWaiting);
                await gate.Task;
            }

            return await inner.LoadAsync(login, cancellationToken);
        }

        public Task SaveAsync(Account account, CancellationToken cancellationToken = default) => inner.SaveAsync(account, cancellationToken);

        public Task<PlayerBanks> LoadBanksAsync(string login, CancellationToken cancellationToken = default) => inner.LoadBanksAsync(login, cancellationToken);

        public Task SaveBanksAsync(string login, PlayerBanks banks, CancellationToken cancellationToken = default) => inner.SaveBanksAsync(login, banks, cancellationToken);

        public Task SaveBankTabAsync(string login, int tab, Bank bank, CancellationToken cancellationToken = default) => inner.SaveBankTabAsync(login, tab, bank, cancellationToken);
    }
}
