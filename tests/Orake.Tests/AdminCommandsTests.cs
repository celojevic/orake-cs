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
using Orake.GameServer.World;
using Orake.Storage.LegacyFiles;
using static Orake.Tests.GameplayTests;

namespace Orake.Tests;

/// <summary>Phase 4 end to end: the in-game admin commands.</summary>
public sealed class AdminCommandsTests : IAsyncLifetime
{
    private readonly string _dataDirectory = Path.Combine(Path.GetTempPath(), "orake-tests", Guid.NewGuid().ToString("N"));
    private IHost _server = null!;
    private int _port;

    private GameLoop Loop => _server.Services.GetRequiredService<GameLoop>();

    private ClientSessions Sessions => _server.Services.GetRequiredService<ClientSessions>();

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_dataDirectory);
        await File.WriteAllTextAsync(Path.Combine(_dataDirectory, "classes.ini"), """
            [CLASS1]
            Name=Warrior
            MaleSprite=7
            FemaleSprite=9
            Attack=5
            Endurance=5
            """);

        var stores = new LegacyGameContentStores(new LegacyFileLayout(_dataDirectory));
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

    private async Task<TestClient> EnterAsync(string login, string name, AccessLevel access = AccessLevel.Player)
    {
        var client = await TestClient.ConnectAsync(_port);
        await CreateAndEnterAsync(client, login, name);
        await Loop.InvokeAsync(() => Player(name).Account!.Access = (byte)access);
        return client;
    }

    private ClientSession Player(string name) => Sessions.Playing.Single(s => s.Name == name);

    private Task<T> OnLoop<T>(Func<T> read) => Loop.InvokeAsync(read);

    /// <summary>Polls a condition on the game loop for up to 5 seconds.</summary>
    private async Task UntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!await OnLoop(condition))
        {
            Assert.True(DateTime.UtcNow < deadline, "Condition was not met within 5 seconds.");
            await Task.Delay(25);
        }
    }

    private static PacketWriter Targeted(ClientPacket id, string name, string reason, byte? toggle = null)
    {
        var p = PacketWriter.ForMessage(id);
        p.WriteString(name);
        p.WriteString(reason);
        if (toggle is { } t)
        {
            p.WriteByte(t);
        }

        return p;
    }

    private static PacketWriter NameOnly(ClientPacket id, string name)
    {
        var p = PacketWriter.ForMessage(id);
        p.WriteString(name);
        return p;
    }

    /// <summary>Loads the map the client is warped to, checking the battle message sent with the warp.</summary>
    private static async Task AcceptMapAsync(TestClient client, int map, string? battleMessage = null)
    {
        var check = await client.ReceiveUntilAsync(ServerPacket.CheckForMap);
        check.ReadInt32();
        Assert.Equal(map, check.ReadInt32());
        if (battleMessage is not null)
        {
            Assert.Equal(battleMessage, (await client.ReceiveUntilAsync(ServerPacket.BattleMsg)).ReadString());
        }

        var needMap = PacketWriter.ForMessage(ClientPacket.NeedMap);
        needMap.WriteByte(1);
        await client.SendAsync(needMap);
        await client.ReceiveUntilAsync(ServerPacket.MapDone);
    }

    [Fact]
    public async Task NormalPlayersCannotUseAdminCommands()
    {
        using var pat = await EnterAsync("pat", "Pat");
        using var ann = await EnterAsync("ann", "Ann");

        await pat.SendAsync(Targeted(ClientPacket.FreezePlayer, "Ann", string.Empty, 1));
        await pat.SendAsync(Targeted(ClientPacket.KickPlayer, "Ann", "bye"));
        var warp = PacketWriter.ForMessage(ClientPacket.WarpTo);
        warp.WriteInt32(78);
        await pat.SendAsync(warp);

        // A later packet from Pat is handled after the refused ones.
        var tell = PacketWriter.ForMessage(ClientPacket.PlayerMsg);
        tell.WriteString("Ann");
        tell.WriteString("hi");
        await pat.SendAsync(tell);
        await ann.ReceiveUntilAsync(ServerPacket.PlayerMsg, r => r.ReadString() == "From Pat: hi");

        Assert.True(await OnLoop(() => Sessions.Playing.Any(s => s.Name == "Ann")));
        Assert.Equal(0, await OnLoop(() => (int)Player("Ann").Account!.IsFrozen));
        Assert.Equal(77, await OnLoop(() => Player("Pat").Map));
    }

    [Fact]
    public async Task StaffCannotActOnSameOrHigherAccess()
    {
        using var mod = await EnterAsync("mod", "Mod", AccessLevel.Monitor);
        using var other = await EnterAsync("other", "Other", AccessLevel.Monitor);

        await mod.SendAsync(Targeted(ClientPacket.KickPlayer, "Other", string.Empty));
        var refusal = await mod.ReceiveUntilAsync(ServerPacket.BattleMsg);
        Assert.Equal("That is a same or higher access admin than you!", refusal.ReadString());

        await mod.SendAsync(Targeted(ClientPacket.KickPlayer, "Nobody", string.Empty));
        Assert.Equal("Player is not online.", (await mod.ReceiveUntilAsync(ServerPacket.BattleMsg)).ReadString());
    }

    [Fact]
    public async Task KickDisconnectsThePlayerAndTellsStaff()
    {
        using var boss = await EnterAsync("boss", "Boss", AccessLevel.Monitor);
        using var ann = await EnterAsync("ann", "Ann");

        await boss.SendAsync(Targeted(ClientPacket.KickPlayer, "Ann", "spam"));

        var alert = await ann.ReceiveUntilAsync(ServerPacket.AlertMsg);
        Assert.Equal("You have been kicked by Boss! Reason: spam", alert.ReadString());
        var notice = await boss.ReceiveUntilAsync(ServerPacket.AdminMsg);
        Assert.Equal("Ann has been kicked from Orake Classic by Boss! Reason: spam", notice.ReadString());
        Assert.Equal((int)ChatColor.White, notice.ReadInt32());
        await UntilAsync(() => !Sessions.Playing.Any(s => s.Name == "Ann"));
    }

    [Fact]
    public async Task BannedPlayersAreKickedAndCannotReconnect()
    {
        using var boss = await EnterAsync("boss", "Boss", AccessLevel.Mapper);
        using var ann = await EnterAsync("ann", "Ann");

        await boss.SendAsync(Targeted(ClientPacket.BanPlayer, "Ann", string.Empty, 0));

        Assert.Equal("You have been banned by Boss!", (await ann.ReceiveUntilAsync(ServerPacket.AlertMsg)).ReadString());
        Assert.Equal("Ann has been banned from Orake by Boss!", (await boss.ReceiveUntilAsync(ServerPacket.PlayerMsg)).ReadString());

        var security = _server.Services.GetRequiredService<ISecurityList>();
        Assert.Equal("1", await security.GetAsync(SecurityListKind.Ip, "127.0.0.1"));
        Assert.Equal("1", await security.GetAsync(SecurityListKind.AccountLock, "ann"));
        Assert.Contains("[IP]", await File.ReadAllTextAsync(Path.Combine(_dataDirectory, "Security", "Security.ini")));

        using var again = await TestClient.ConnectAsync(_port);
        var refused = await again.ReceiveUntilAsync(ServerPacket.AlertMsg);
        Assert.Equal("You have been banned from Orake Classic and can no longer play.", refused.ReadString());
    }

    [Fact]
    public async Task MappersCannotBanPermanently()
    {
        using var boss = await EnterAsync("boss", "Boss", AccessLevel.Mapper);
        using var ann = await EnterAsync("ann", "Ann");

        // VB6 only refused the value 1; any non-zero value is a permanent ban.
        await boss.SendAsync(Targeted(ClientPacket.BanPlayer, "Ann", string.Empty, 2));
        await boss.SendAsync(Targeted(ClientPacket.KickPlayer, "Nobody", string.Empty));
        await boss.ReceiveUntilAsync(ServerPacket.BattleMsg, r => r.ReadString() == "Player is not online.");

        Assert.True(await OnLoop(() => Sessions.Playing.Any(s => s.Name == "Ann")));
        Assert.Equal(string.Empty, await _server.Services.GetRequiredService<ISecurityList>().GetAsync(SecurityListKind.Ip, "127.0.0.1"));
    }

    [Fact]
    public async Task MutedPlayersCannotChat()
    {
        using var boss = await EnterAsync("boss", "Boss", AccessLevel.Monitor);
        using var annabel = await EnterAsync("annabel", "Annabel");

        // The name may be shortened; the full character name is muted.
        await boss.SendAsync(Targeted(ClientPacket.MutePlayer, "anna", "rude", 1));
        Assert.Equal("You have been muted by Boss. Reason: rude", (await annabel.ReceiveUntilAsync(ServerPacket.PlayerMsg)).ReadString());
        Assert.Equal("Annabel have been muted by Boss. Reason: rude", (await boss.ReceiveUntilAsync(ServerPacket.AdminMsg)).ReadString());

        var say = PacketWriter.ForMessage(ClientPacket.SayMsg);
        say.WriteString("hello");
        await annabel.SendAsync(say);
        Assert.Equal("You are muted.", (await annabel.ReceiveUntilAsync(ServerPacket.PlayerMsg)).ReadString());

        await boss.SendAsync(Targeted(ClientPacket.MutePlayer, "Annabel", string.Empty, 0));
        Assert.Equal("You have been unmuted by Boss.", (await annabel.ReceiveUntilAsync(ServerPacket.PlayerMsg)).ReadString());
        await annabel.SendAsync(say);
        var chat = await annabel.ReceiveUntilAsync(ServerPacket.SayMsg);
        Assert.Equal("Annabel", chat.ReadString());
    }

    [Fact]
    public async Task StaffCanWarpToPlayersAndSummonThem()
    {
        using var boss = await EnterAsync("boss", "Boss", AccessLevel.Monitor);
        using var ann = await EnterAsync("ann", "Ann");

        var warpTo = PacketWriter.ForMessage(ClientPacket.WarpTo);
        warpTo.WriteInt32(78);
        await boss.SendAsync(warpTo);
        await AcceptMapAsync(boss, 78, "You have been warped to map #78.");

        await boss.SendAsync(NameOnly(ClientPacket.WarpToMe, "Ann"));
        await AcceptMapAsync(ann, 78, "You have been summoned by Boss.");
        Assert.Equal("Ann has been summoned.", (await boss.ReceiveUntilAsync(ServerPacket.BattleMsg)).ReadString());

        await Loop.InvokeAsync(() =>
        {
            _server.Services.GetRequiredService<Orake.GameServer.Features.WorldFeature>().Warp(Player("Ann"), 77, 3, 4);
            return 0;
        });
        await AcceptMapAsync(ann, 77);
        await boss.SendAsync(NameOnly(ClientPacket.WarpMeTo, "Ann"));
        await AcceptMapAsync(boss, 77, "You have been warped to Ann.");
        Assert.Equal("Boss has warped to you.", (await ann.ReceiveUntilAsync(ServerPacket.BattleMsg)).ReadString());
        Assert.Equal((77, 3, 4), await OnLoop(() => (Player("Boss").Map, (int)Player("Boss").Character!.X, (int)Player("Boss").Character!.Y)));

        await boss.SendAsync(NameOnly(ClientPacket.WarpMeTo, "Boss"));
        Assert.Equal("You cannot warp to yourself!", (await boss.ReceiveUntilAsync(ServerPacket.BattleMsg)).ReadString());
    }

    [Fact]
    public async Task CreatorsCanSetAccess()
    {
        using var boss = await EnterAsync("boss", "Boss", AccessLevel.Creator);
        using var ann = await EnterAsync("ann", "Ann");
        using var dev = await EnterAsync("dev", "Dev", AccessLevel.Creator);

        static PacketWriter SetAccess(string name, int access)
        {
            var p = PacketWriter.ForMessage(ClientPacket.SetAccess);
            p.WriteString(name);
            p.WriteInt32(access);
            return p;
        }

        await boss.SendAsync(SetAccess("Ann", 3));
        Assert.Equal("Ann has been blessed with administrative access.", (await boss.ReceiveUntilAsync(ServerPacket.PlayerMsg)).ReadString());
        Assert.Equal(3, await OnLoop(() => (int)Player("Ann").Access));

        // Out of range, the same access level, and offline players are refused.
        await boss.SendAsync(SetAccess("Ann", 4));
        Assert.Equal("Invalid access level.", (await boss.ReceiveUntilAsync(ServerPacket.BattleMsg)).ReadString());
        await boss.SendAsync(SetAccess("Dev", 0));
        Assert.Equal("Invalid access level.", (await boss.ReceiveUntilAsync(ServerPacket.BattleMsg)).ReadString());
        await boss.SendAsync(SetAccess("Nobody", 1));
        Assert.Equal("Player is not online.", (await boss.ReceiveUntilAsync(ServerPacket.BattleMsg)).ReadString());

        // Players can't use it.
        await ann.SendAsync(SetAccess("Boss", 0));
        await boss.SendAsync(SetAccess("Ann", 0));
        await boss.SendAsync(SetAccess("Nobody", 1));
        await boss.ReceiveUntilAsync(ServerPacket.BattleMsg, r => r.ReadString() == "Player is not online.");
        Assert.Equal(0, await OnLoop(() => (int)Player("Ann").Access));
        Assert.Equal((int)AccessLevel.Creator, await OnLoop(() => (int)Player("Boss").Access));
    }

    [Fact]
    public async Task AdminChatReachesStaffOnly()
    {
        using var boss = await EnterAsync("boss", "Boss", AccessLevel.Monitor);
        using var mod = await EnterAsync("mod", "Mod", AccessLevel.Mapper);
        using var ann = await EnterAsync("ann", "Ann");

        var message = PacketWriter.ForMessage(ClientPacket.AdminMsg);
        message.WriteString("staff meeting");
        await boss.SendAsync(message);

        var chat = await mod.ReceiveUntilAsync(ServerPacket.SayMsg);
        Assert.Equal("Boss", chat.ReadString());
        Assert.Equal((byte)AccessLevel.Monitor, chat.ReadByte());
        chat.ReadByte();
        Assert.Equal("staff meeting", chat.ReadString());
        Assert.Equal(4, chat.ReadByte());

        // Ann's next chat packet is her own map chat, not the staff message.
        var say = PacketWriter.ForMessage(ClientPacket.SayMsg);
        say.WriteString("hi");
        await ann.SendAsync(say);
        Assert.Equal("Ann", (await ann.ReceiveUntilAsync(ServerPacket.SayMsg)).ReadString());
    }

    [Fact]
    public async Task FrozenPlayersCannotMove()
    {
        using var boss = await EnterAsync("boss", "Boss", AccessLevel.Monitor);
        using var ann = await EnterAsync("ann", "Ann");

        await boss.SendAsync(Targeted(ClientPacket.FreezePlayer, "Ann", string.Empty, 1));
        Assert.Equal("You have been frozen by Boss!", (await ann.ReceiveUntilAsync(ServerPacket.PlayerMsg)).ReadString());
        Assert.Equal("Ann has been frozen by Boss!", (await boss.ReceiveUntilAsync(ServerPacket.AdminMsg)).ReadString());
        Assert.Equal(1, await OnLoop(() => (int)Player("Ann").Account!.IsFrozen));

        await boss.SendAsync(Targeted(ClientPacket.FreezePlayer, "Ann", string.Empty, 0));
        Assert.Equal("You have been unfrozen by Boss!", (await ann.ReceiveUntilAsync(ServerPacket.PlayerMsg)).ReadString());
        Assert.Equal(0, await OnLoop(() => (int)Player("Ann").Account!.IsFrozen));
    }

    [Fact]
    public async Task WarningsAreCountedAndTheThirdKicks()
    {
        using var boss = await EnterAsync("boss", "Boss", AccessLevel.Monitor);
        using var ann = await EnterAsync("ann", "Ann");

        for (var i = 1; i <= 2; i++)
        {
            await boss.SendAsync(Targeted(ClientPacket.WarnPlayer, "Ann", string.Empty));
            Assert.Equal("You have been warned by Boss!", (await ann.ReceiveUntilAsync(ServerPacket.PlayerMsg)).ReadString());
        }

        await boss.SendAsync(Targeted(ClientPacket.WarnPlayer, "Ann", string.Empty));
        Assert.Equal("You have been kicked for having 3 warnings. Any more will result in another kick.", (await ann.ReceiveUntilAsync(ServerPacket.AlertMsg)).ReadString());
        Assert.Equal("3", await _server.Services.GetRequiredService<ISecurityList>().GetAsync(SecurityListKind.Warn, "Ann"));
    }

    [Fact]
    public async Task TheBotChallengeHoldsMapChatUntilAnswered()
    {
        using var ann = await EnterAsync("ann", "Ann");
        var warnBot = _server.Services.GetRequiredService<WarnBotService>();
        await Loop.InvokeAsync(() =>
        {
            warnBot.WarnBot(Player("Ann"));
            return 0;
        });
        var challenge = (await ann.ReceiveUntilAsync(ServerPacket.PlayerMsg)).ReadString();
        var code = challenge.Split('\'')[1];
        Assert.Equal(9, code.Length);

        var wrong = PacketWriter.ForMessage(ClientPacket.SayMsg);
        wrong.WriteString("hello");
        await ann.SendAsync(wrong);
        Assert.Equal($"[System] Incorrect code. Please enter '{code}'.", (await ann.ReceiveUntilAsync(ServerPacket.PlayerMsg)).ReadString());

        var right = PacketWriter.ForMessage(ClientPacket.SayMsg);
        right.WriteString(code.ToUpperInvariant());
        await ann.SendAsync(right);
        await UntilAsync(() => !Player("Ann").GotWarnBot);

        await ann.SendAsync(wrong);
        Assert.Equal("Ann", (await ann.ReceiveUntilAsync(ServerPacket.SayMsg)).ReadString());
    }

    [Fact]
    public async Task BanListIsReadAndDestroyed()
    {
        await File.WriteAllTextAsync(Path.Combine(_dataDirectory, "banlist.txt"), "\"1.2.3.4\",\"Old Admin\"\r\n");
        using var boss = await EnterAsync("boss", "Boss", AccessLevel.Creator);

        await boss.SendAsync(PacketWriter.ForMessage(ClientPacket.BanList));
        Assert.Equal("1: Banned IP 1.2.3.4 by Old Admin", (await boss.ReceiveUntilAsync(ServerPacket.PlayerMsg)).ReadString());

        await boss.SendAsync(PacketWriter.ForMessage(ClientPacket.BanDestroy));
        Assert.Equal("Ban list destroyed.", (await boss.ReceiveUntilAsync(ServerPacket.BattleMsg)).ReadString());
        Assert.False(File.Exists(Path.Combine(_dataDirectory, "banlist.txt")));
    }

    [Fact]
    public async Task StaffToolsAnswer()
    {
        using var boss = await EnterAsync("boss", "Boss", AccessLevel.Creator);
        using var ann = await EnterAsync("ann", "Ann");

        await boss.SendAsync(PacketWriter.ForMessage(ClientPacket.RequestAdminPanel));
        var panel = await boss.ReceiveUntilAsync(ServerPacket.AdminPanel);
        Assert.Equal(2, panel.ReadInt32());
        Assert.Equal(["Boss", "Ann"], new[] { panel.ReadString(), panel.ReadString() }.Order().Reverse().ToArray());

        await boss.SendAsync(PacketWriter.ForMessage(ClientPacket.MapReport));
        var report = await boss.ReceiveUntilAsync(ServerPacket.MapReport);
        for (var map = 1; map < 77; map++)
        {
            report.ReadString();
        }

        Assert.Equal("Town", report.ReadString());

        await boss.SendAsync(NameOnly(ClientPacket.Capt, "Ann"));
        await ann.ReceiveUntilAsync(ServerPacket.CCC);

        var mark = PacketWriter.ForMessage(ClientPacket.Mark);
        mark.WriteString("Ann");
        mark.WriteInt32(2);
        mark.WriteString(string.Empty);
        await boss.SendAsync(mark);
        Assert.Equal("Ann have been marked by Boss. Ann now has 2 marks with a total of 2 marks.",
            (await boss.ReceiveUntilAsync(ServerPacket.AdminMsg, r => r.ReadString().Contains("marked"))).ReadString());

        await boss.SendAsync(PacketWriter.ForMessage(ClientPacket.Invisible));
        await boss.ReceiveUntilAsync(ServerPacket.AdminMsg, r => r.ReadString() == "Boss has cloaked themself.");
        Assert.True(await OnLoop(() => Player("Boss").Invisible));

        var spawn = PacketWriter.ForMessage(ClientPacket.MapRespawn);
        await boss.SendAsync(spawn);
        Assert.Equal("Map respawned.", (await boss.ReceiveUntilAsync(ServerPacket.BattleMsg)).ReadString());
    }
}
