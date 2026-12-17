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
    private SlowNameRegistry _names = null!;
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
        builder.Services.AddSingleton<LegacyFileAccountStore>();
        builder.Services.AddSingleton(sp => new SlowAccountStore(sp.GetRequiredService<LegacyFileAccountStore>()));
        builder.Services.AddSingleton<IAccountStore>(sp => sp.GetRequiredService<SlowAccountStore>());
        builder.Services.AddSingleton<LegacyCharacterNameRegistry>();
        builder.Services.AddSingleton(sp => new SlowNameRegistry(sp.GetRequiredService<LegacyCharacterNameRegistry>()));
        builder.Services.AddSingleton<ICharacterNameRegistry>(sp => sp.GetRequiredService<SlowNameRegistry>());
        _server = builder.Build();
        await _server.StartAsync();
        _accounts = _server.Services.GetRequiredService<SlowAccountStore>();
        _names = _server.Services.GetRequiredService<SlowNameRegistry>();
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

    [Fact]
    public async Task OnlyOneOfTwoCharactersCreatedAtTheSameMomentGetsTheName()
    {
        using var first = await GameplayTests.TestClient.ConnectAsync(_port);
        using var second = await GameplayTests.TestClient.ConnectAsync(_port);
        await ReachNewCharacterScreenAsync(first, "erin");
        await ReachNewCharacterScreenAsync(second, "finn");

        // Both names pass the "is it taken" check, and the first is still being added to the list of names when
        // the second character is made.
        _names.HoldChecks();
        _names.HoldAdds();
        await first.SendAsync(AddChar("Twin"));
        await second.SendAsync(AddChar("twin"));

        // Each client hears how it went: in the game, or told the name is in use.
        var outcomes = new[] { OutcomeAsync(first), OutcomeAsync(second) };
        await GameplayTests.Eventually(() => _names.ChecksWaiting >= 2 || outcomes.Any(o => o.IsCompleted), settled => settled);
        _names.ReleaseChecks();
        await GameplayTests.Eventually(() => _names.AddsWaiting >= 2 || outcomes.Any(o => o.IsCompleted), settled => settled);
        _names.ReleaseAdds();
        Assert.Equal(["Sorry, but that name is in use!", "in game"], (await Task.WhenAll(outcomes)).Order(StringComparer.Ordinal));

        static async Task<string> OutcomeAsync(GameplayTests.TestClient client)
        {
            var packet = await client.ReceiveEitherAsync(ServerPacket.AlertMsg, ServerPacket.LoginOk, TimeSpan.FromSeconds(3));
            return packet.Id == ServerPacket.LoginOk ? "in game" : packet.ReadString();
        }
    }

    [Fact]
    public async Task ARenameAndANewCharacterAtTheSameMomentCantBothGetTheName()
    {
        // One player in the game, about to rename (the name change item asked for the new name); one making a character.
        using var renaming = await InGameAboutToRenameAsync(NameChangeItem);
        using var creating = await GameplayTests.TestClient.ConnectAsync(_port);
        await ReachNewCharacterScreenAsync(creating, "hugo");

        _names.HoldChecks();
        _names.HoldAdds();
        var changeName = PacketWriter.ForMessage(ClientPacket.ChangeName);
        changeName.WriteString("Twin");
        await renaming.SendAsync(changeName);
        await creating.SendAsync(AddChar("twin"));

        var outcomes = new[] { RenameOutcomeAsync(renaming), CreateOutcomeAsync(creating) };
        await GameplayTests.Eventually(() => _names.ChecksWaiting >= 2 || outcomes.Any(o => o.IsCompleted), settled => settled);
        _names.ReleaseChecks();
        await GameplayTests.Eventually(() => _names.AddsWaiting >= 2 || outcomes.Any(o => o.IsCompleted), settled => settled);
        _names.ReleaseAdds();
        var answers = await Task.WhenAll(outcomes);
        Assert.Single(answers, outcome => outcome == "Sorry, but that name is in use!");

        // The item went only if the rename did.
        var renamed = answers[0].StartsWith("Your new name", StringComparison.Ordinal);
        var itemsLeft = await OnLoopAsync(sessions => sessions.Playing
            .Single(s => s.Name == (renamed ? "Twin" : "Before"))
            .Character!.Inventory.Count(slot => slot is { ItemNum: NameChangeItem }));
        Assert.Equal(renamed ? 0 : 1, itemsLeft);

        static async Task<string> RenameOutcomeAsync(GameplayTests.TestClient client)
        {
            while (true)
            {
                var text = (await client.ReceiveEitherAsync(ServerPacket.PlayerMsg, ServerPacket.PlayerMsg, TimeSpan.FromSeconds(3))).ReadString();
                if (text.StartsWith("Your new name", StringComparison.Ordinal) || text.StartsWith("Sorry", StringComparison.Ordinal))
                {
                    return text;
                }
            }
        }

        static async Task<string> CreateOutcomeAsync(GameplayTests.TestClient client)
        {
            var packet = await client.ReceiveEitherAsync(ServerPacket.AlertMsg, ServerPacket.LoginOk, TimeSpan.FromSeconds(3));
            return packet.Id == ServerPacket.LoginOk ? "in game" : packet.ReadString();
        }
    }

    // ----- What a rename costs: one name change item, used up when the name is given and not before. -----

    private const int NameChangeItem = 1;
    private const int OtherItem = 2;

    /// <summary>
    /// A player in the game as "Before" with these items in the first inventory slots, asked for a new name through
    /// slot 1 (the server notes the slot when the item is used; a Cast packet sets it to whatever the client says).
    /// </summary>
    private async Task<GameplayTests.TestClient> InGameAboutToRenameAsync(params int[] items)
    {
        var client = await GameplayTests.TestClient.ConnectAsync(_port);
        await ReachNewCharacterScreenAsync(client, "ivy");
        await client.SendAsync(AddChar("Before"));
        await client.ReceiveUntilAsync(ServerPacket.LoginOk);
        var content = _server.Services.GetRequiredService<Orake.GameServer.Content.GameContent>();
        await OnLoopAsync(sessions =>
        {
            content.Items[NameChangeItem].Type = (byte)ItemType.ChangeName;
            content.Items[OtherItem].Type = (byte)ItemType.None;
            var session = sessions.Playing.Single(s => s.Name == "Before");
            for (var i = 0; i < items.Length; i++)
            {
                session.Character!.Inventory[i + 1].ItemNum = items[i];
                session.Character.Inventory[i + 1].Value = items[i] == 0 ? 0 : 1;
            }

            session.TempInvSlot = 1;
            return 0;
        });
        return client;
    }

    private Task<T> OnLoopAsync<T>(Func<ClientSessions, T> read)
    {
        var sessions = _server.Services.GetRequiredService<ClientSessions>();
        return _server.Services.GetRequiredService<GameLoop>().InvokeAsync(() => read(sessions));
    }

    /// <summary>The one player's name and how many name change items they hold.</summary>
    private Task<(string Name, int Items)> PlayerAsync() => OnLoopAsync(sessions =>
    {
        var session = sessions.Playing.Single();
        return (session.Name, session.Character!.Inventory.Count(slot => slot is { ItemNum: NameChangeItem }));
    });

    private static PacketWriter ChangeName(string name)
    {
        var p = PacketWriter.ForMessage(ClientPacket.ChangeName);
        p.WriteString(name);
        return p;
    }

    private static async Task<string> RenameAnswerAsync(GameplayTests.TestClient client)
    {
        while (true)
        {
            var text = (await client.ReceiveEitherAsync(ServerPacket.PlayerMsg, ServerPacket.PlayerMsg, TimeSpan.FromSeconds(3))).ReadString();
            if (text.StartsWith("Your new name", StringComparison.Ordinal) || text.StartsWith("Sorry", StringComparison.Ordinal))
            {
                return text;
            }
        }
    }

    [Fact]
    public async Task ARenameUsesUpOneNameChangeItem()
    {
        using var client = await InGameAboutToRenameAsync(NameChangeItem, NameChangeItem);

        // Asked twice in a row (a double click): one rename, one item.
        _names.HoldChecks();
        await client.SendAsync(ChangeName("Fresh"));
        await client.SendAsync(ChangeName("Fresher"));
        await GameplayTests.Eventually(() => _names.ChecksWaiting, waiting => waiting >= 2);
        _names.ReleaseChecks();

        Assert.Equal("Your new name is now Fresh!", await RenameAnswerAsync(client));
        await Task.Delay(200); // the second, had it gone through, would be done by now
        Assert.Equal(("Fresh", 1), await PlayerAsync());
    }

    [Fact]
    public async Task ARefusedRenameKeepsTheItem()
    {
        using var other = await GameplayTests.TestClient.ConnectAsync(_port);
        await ReachNewCharacterScreenAsync(other, "jack");
        await other.SendAsync(AddChar("Taken"));
        await other.ReceiveUntilAsync(ServerPacket.LoginOk);
        other.Dispose();
        while (await OnLoopAsync(sessions => sessions.All.Count()) > 0)
        {
            await Task.Delay(10); // until "Taken" has left
        }

        using var client = await InGameAboutToRenameAsync(NameChangeItem, NameChangeItem);
        await client.SendAsync(ChangeName("taken"));
        Assert.Equal("Sorry, but that name is in use!", await RenameAnswerAsync(client));
        Assert.Equal(("Before", 2), await PlayerAsync());

        // The item still gives a rename.
        await client.SendAsync(ChangeName("Free"));
        Assert.Equal("Your new name is now Free!", await RenameAnswerAsync(client));
        Assert.Equal(("Free", 1), await PlayerAsync());
    }

    [Theory]
    [InlineData(0)] // an empty slot
    [InlineData(OtherItem)]
    public async Task ARenameNeedsANameChangeItemInTheSlot(int inSlot)
    {
        // The item sits elsewhere, or nowhere: the slot the client named holds something else.
        using var client = await InGameAboutToRenameAsync(inSlot);
        await client.SendAsync(ChangeName("Gratis"));
        await Task.Delay(300); // a rename would be done by now

        Assert.Equal("Before", (await PlayerAsync()).Name);
        Assert.False(await _names.IsTakenAsync("Gratis"));
        Assert.True(await _names.IsTakenAsync("Before"));
        Assert.Equal(inSlot, await OnLoopAsync(sessions => sessions.Playing.Single().Character!.Inventory[1].ItemNum));
    }

    private static async Task ReachNewCharacterScreenAsync(GameplayTests.TestClient client, string login)
    {
        var newAccount = PacketWriter.ForMessage(ClientPacket.NewAccount);
        newAccount.WriteString(login);
        newAccount.WriteString("secret");
        newAccount.WriteString("a@b.c");
        newAccount.WriteString("00-11");
        newAccount.WriteString("HD1");
        await client.SendAsync(newAccount);
        await client.ReceiveUntilAsync(ServerPacket.CharData);

        var newChar = PacketWriter.ForMessage(ClientPacket.RequestNewChar);
        newChar.WriteInt32(1);
        await client.SendAsync(newChar);
        await client.ReceiveUntilAsync(ServerPacket.NewCharClasses);
    }

    private static PacketWriter AddChar(string name)
    {
        var p = PacketWriter.ForMessage(ClientPacket.AddChar);
        p.WriteString(name);
        p.WriteInt32((int)Sex.Male);
        p.WriteInt32(1);
        p.WriteInt32(0);
        for (var i = 0; i < 9; i++)
        {
            p.WriteInt16(0);
        }

        return p;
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

    /// <summary>The list of character names, with checks that can be held back like a slow database's.</summary>
    private sealed class SlowNameRegistry(ICharacterNameRegistry inner) : ICharacterNameRegistry
    {
        private TaskCompletionSource? _checks;
        private int _checksWaiting;
        private TaskCompletionSource? _adds;
        private int _addsWaiting;

        public int ChecksWaiting => Volatile.Read(ref _checksWaiting);

        public void HoldChecks() => _checks = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        public void ReleaseChecks() => _checks?.TrySetResult();

        public int AddsWaiting => Volatile.Read(ref _addsWaiting);

        public void HoldAdds() => _adds = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        public void ReleaseAdds() => _adds?.TrySetResult();

        public async Task<bool> IsTakenAsync(string name, CancellationToken cancellationToken = default)
        {
            var taken = await inner.IsTakenAsync(name, cancellationToken);
            if (_checks is { } gate)
            {
                Interlocked.Increment(ref _checksWaiting);
                await gate.Task;
            }

            return taken;
        }

        public async Task AddAsync(string name, CancellationToken cancellationToken = default)
        {
            if (_adds is { } gate)
            {
                Interlocked.Increment(ref _addsWaiting);
                await gate.Task;
            }

            await inner.AddAsync(name, cancellationToken);
        }

        public Task RemoveAsync(string name, CancellationToken cancellationToken = default) => inner.RemoveAsync(name, cancellationToken);
    }
}
