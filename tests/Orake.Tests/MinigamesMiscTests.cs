using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Protocol;
using Orake.Common.Text;
using Orake.GameServer;
using Orake.GameServer.Features;
using Orake.GameServer.Networking;
using Orake.GameServer.World;
using Orake.Storage.LegacyFiles;
using static Orake.Tests.GameplayTests;

namespace Orake.Tests;

/// <summary>Phase 3 end to end: deathmatch teams, capture the flag, Poison Wars, group warps, tiles and misc requests.</summary>
public sealed class MinigamesMiscTests : IAsyncLifetime
{
    private const int InstanceSource = 79;

    private readonly string _dataDirectory = Path.Combine(Path.GetTempPath(), "orake-tests", Guid.NewGuid().ToString("N"), "data");
    private IHost _server = null!;
    private int _port;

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
        await stores.Items.SaveAsync(Inventory.RedFlag, new ItemDefinition { Name = "Red Flag".PadRight(20) });
        await stores.Items.SaveAsync(Inventory.BlueFlag, new ItemDefinition { Name = "Blue Flag".PadRight(20) });
        await stores.Items.SaveAsync(PoisonWarsService.Bomb, new ItemDefinition { Name = "Bomb".PadRight(20) });

        // Start map 77 (players appear at 14, 9): a slide tile pushing right at (15, 9), an instanced warp at (13, 9).
        var town = new MapDefinition { Name = "Town".PadRight(20) };
        town.Tiles[15, 9].Type = (byte)TileType.Slide;
        town.Tiles[15, 9].Data1 = (int)Direction.Right;
        town.Tiles[13, 9].Type = (byte)TileType.Warp;
        town.Tiles[13, 9].Data1 = InstanceSource | InstancedMapService.InstancedMapMask;
        town.Tiles[13, 9].Data2 = 5;
        town.Tiles[13, 9].Data3 = 6;
        await stores.Maps.SaveAsync(77, town);

        // The battle map with a red capture tile at (6, 5).
        var battle = new MapDefinition { Name = "Arena".PadRight(20) };
        battle.Tiles[6, 5].Type = (byte)TileType.CtfRed;
        await stores.Maps.SaveAsync(DeathmatchService.BattleMap, battle);
        await stores.Maps.SaveAsync(InstanceSource, new MapDefinition { Name = "Crypt".PadRight(20) });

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
        var root = Path.GetDirectoryName(_dataDirectory)!;
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private Task<T> OnLoop<T>(Func<IServiceProvider, T> action)
    {
        var loop = _server.Services.GetRequiredService<GameLoop>();
        return loop.InvokeAsync(() => action(_server.Services));
    }

    private Task<ClientSession> Session(string name) =>
        OnLoop(sp => sp.GetRequiredService<ClientSessions>().Playing.Single(s => s.Name == name));

    private static async Task<string> NextMessage(TestClient client, ServerPacket id = ServerPacket.PlayerMsg)
    {
        var message = await client.ReceiveUntilAsync(id);
        return message.ReadString();
    }

    private static PacketWriter TeamChoice(int team, int mode)
    {
        var p = PacketWriter.ForMessage(ClientPacket.TeamChoice);
        p.WriteInt32(team);
        p.WriteInt32(mode);
        return p;
    }

    private static PacketWriter Move(ClientSession session, Direction dir)
    {
        var p = PacketWriter.ForMessage(ClientPacket.PlayerMove);
        p.WriteByte((byte)dir);
        p.WriteByte((byte)MovementType.Walking);
        p.WriteByte(session.Character!.X);
        p.WriteByte(session.Character.Y);
        return p;
    }

    private async Task WarpAndLoad(TestClient client, string name, int map, int x, int y)
    {
        var session = await Session(name);
        await OnLoop(sp =>
        {
            sp.GetRequiredService<WorldFeature>().Warp(session, map, x, y);
            return 0;
        });
        await client.ReceiveUntilAsync(ServerPacket.CheckForMap, r => r.ReadInt32() == 0 && r.ReadInt32() == map);
        var needMap = PacketWriter.ForMessage(ClientPacket.NeedMap);
        needMap.WriteByte(1);
        await client.SendAsync(needMap);
        await client.ReceiveUntilAsync(ServerPacket.MapDone);
    }

    [Fact]
    public async Task PlayersJoinAndLeaveDeathmatchTeams()
    {
        using var client = await TestClient.ConnectAsync(_port);
        var slot = await CreateAndEnterAsync(client, "dana", "Dana");

        await client.SendAsync(TeamChoice(DeathmatchService.TeamBlue, 1));
        Assert.Equal("You have joined the Blue team!", await NextMessage(client));
        var team = await client.ReceiveUntilAsync(ServerPacket.CtfTeam);
        Assert.Equal(slot, team.ReadInt32());
        Assert.Equal(DeathmatchService.TeamBlue, team.ReadByte());

        await client.SendAsync(TeamChoice(DeathmatchService.TeamRed, 1));
        Assert.Equal("You are already on the Blue team!", await NextMessage(client));

        await client.SendAsync(TeamChoice(3, 0));
        Assert.Equal("You have left the match!", await NextMessage(client));
        var left = await client.ReceiveUntilAsync(ServerPacket.CtfTeam);
        left.ReadInt32();
        Assert.Equal(0, left.ReadByte());

        await client.SendAsync(TeamChoice(3, 0));
        Assert.Equal("You are not on a team!", await NextMessage(client));

        // Team 0 is no team: VB6 reports it as full.
        await client.SendAsync(TeamChoice(0, 1));
        Assert.Equal("This team is already full.", await NextMessage(client));

        var dana = await Session("Dana");
        Assert.False(dana.InDeathMatch);
        await OnLoop(_ => dana.DidTalkToDmTrainer = true);
        await client.SendAsync(PacketWriter.ForMessage(ClientPacket.CancelDM));
        await Eventually(() => dana.DidTalkToDmTrainer, talked => !talked);
    }

    [Fact]
    public async Task CapturingTheEnemyFlagScoresForTheTeam()
    {
        using var client = await TestClient.ConnectAsync(_port);
        await CreateAndEnterAsync(client, "rory", "Rory");

        // Not in the event yet: the flag can't be picked up.
        await OnLoop(sp =>
        {
            sp.GetRequiredService<MapItemService>().Spawn(Inventory.BlueFlag, 1, 77, 14, 9);
            return 0;
        });
        await client.SendAsync(PacketWriter.ForMessage(ClientPacket.MapGetItem));
        Assert.Equal("you are not in a Capture the Flag event.", await NextMessage(client));

        await client.SendAsync(TeamChoice(DeathmatchService.TeamRed, 2));
        Assert.Equal("You have joined the Red team!", await NextMessage(client));
        await WarpAndLoad(client, "Rory", DeathmatchService.BattleMap, 5, 5);

        await OnLoop(sp =>
        {
            sp.GetRequiredService<MapItemService>().Spawn(Inventory.BlueFlag, 1, DeathmatchService.BattleMap, 5, 5);
            return 0;
        });
        await client.SendAsync(PacketWriter.ForMessage(ClientPacket.MapGetItem));
        var flags = await client.ReceiveUntilAsync(ServerPacket.Flags);
        flags.ReadInt32();
        Assert.Equal(2, flags.ReadInt32());

        var rory = await Session("Rory");
        Assert.True(rory.InDeathMatch);
        await client.SendAsync(Move(rory, Direction.Right));
        Assert.Equal("Rory has redeemed a point for the Red team by capturing the flag!", await NextMessage(client, ServerPacket.GlobalMsg));
        var score = await client.ReceiveUntilAsync(ServerPacket.CTFScore);
        Assert.Equal(1, score.ReadInt32());
        Assert.Equal(0, score.ReadInt32());
        Assert.Equal(-1, score.ReadInt32());

        var inventory = _server.Services.GetRequiredService<Inventory>();
        Assert.Equal(0, await OnLoop(_ => inventory.HasItem(rory, Inventory.BlueFlag)));
        Assert.Equal(0, rory.Character!.Flag);
    }

    [Fact]
    public async Task SlideTilesPushThePlayerOn()
    {
        using var client = await TestClient.ConnectAsync(_port);
        await CreateAndEnterAsync(client, "sam", "Sam");
        var sam = await Session("Sam");

        await client.SendAsync(Move(sam, Direction.Right));

        // The push is announced to the player too (VB6 ForcePlayerMove sends to self).
        var moved = await client.ReceiveUntilAsync(ServerPacket.PlayerMove);
        moved.ReadInt32();
        Assert.Equal(16, moved.ReadByte());
        Assert.Equal(9, moved.ReadByte());
        await Eventually(() => sam.Character!.X, x => x == 16);
    }

    [Fact]
    public async Task SteppingOnAPoisonWarsBombKills()
    {
        using var client = await TestClient.ConnectAsync(_port);
        await CreateAndEnterAsync(client, "bea", "Bea");
        await OnLoop(sp =>
        {
            sp.GetRequiredService<MapItemService>().Spawn(PoisonWarsService.Bomb, 1, 77, 14, 8);
            return 0;
        });

        var bea = await Session("Bea");
        await client.SendAsync(Move(bea, Direction.Up));
        Assert.Equal("You stepped on a bomb and exploded!", await NextMessage(client));
        await Eventually(() => (bea.InDeath, bea.Account!.PoisonWarsCooldown), state => state == (true, 1));
    }

    [Fact]
    public async Task InstancedWarpsGoToTheOriginalMap()
    {
        using var client = await TestClient.ConnectAsync(_port);
        await CreateAndEnterAsync(client, "gil", "Gil");
        var gil = await Session("Gil");

        await client.SendAsync(Move(gil, Direction.Left));
        var check = await client.ReceiveUntilAsync(ServerPacket.CheckForMap);
        check.ReadInt32();
        Assert.Equal(InstanceSource, check.ReadInt32());
        await Eventually(() => (gil.Map, (int)gil.Character!.X, (int)gil.Character.Y), at => at == (InstanceSource, 5, 6));
    }

    [Fact]
    public async Task ContentCanBeRequestedAgain()
    {
        using var client = await TestClient.ConnectAsync(_port);
        await CreateAndEnterAsync(client, "cora", "Cora");

        await client.SendAsync(PacketWriter.ForMessage(ClientPacket.RequestItems));
        var item = await client.ReceiveUntilAsync(ServerPacket.UpdateItem);
        Assert.Equal(Inventory.RedFlag, item.ReadInt32());

        var name = PacketWriter.ForMessage(ClientPacket.GetMapName);
        name.WriteInt32(DeathmatchService.BattleMap);
        await client.SendAsync(name);
        Assert.Equal("Arena", await NextMessage(client, ServerPacket.MapName));
    }

    [Fact]
    public async Task HighscoresListTheBestPlayers()
    {
        using var client = await TestClient.ConnectAsync(_port);
        await CreateAndEnterAsync(client, "hal", "Hal");
        var hal = await Session("Hal");
        await OnLoop(sp =>
        {
            hal.Character!.Level = 40;
            hal.Character.Stats[(int)Stat.Attack] = 55;
            sp.GetRequiredService<HighscoreService>().Save(hal);
            return 0;
        });

        var file = Path.Combine(_dataDirectory, "highscores.txt");
        await Eventually(() => File.Exists(file) && File.ReadAllText(file).Contains("Hal"), saved => saved);

        // An unknown column sends nothing (VB6's query failed); the next request answers normally.
        foreach (var column in new[] { "Bogus", "attack" })
        {
            var request = PacketWriter.ForMessage(ClientPacket.GetHighscore);
            request.WriteString(column);
            await client.SendAsync(request);
        }

        Assert.Equal("Top 7 attack Highscores", await NextMessage(client));
        Assert.Equal("1. Hal: 55", await NextMessage(client));
    }

    [Fact]
    public async Task PlayersCanChangeTheirPassword()
    {
        using var client = await TestClient.ConnectAsync(_port);
        await CreateAndEnterAsync(client, "pia", "Pia");

        await client.SendAsync(ChangePass("newpass", "wrong1"));
        Assert.Equal("Invalid password.", await NextMessage(client));

        await client.SendAsync(ChangePass("ab", "secret"));
        Assert.StartsWith("Your account name must be between 3 and 12", await NextMessage(client), StringComparison.Ordinal);

        await client.SendAsync(ChangePass("newpass", "secret"));
        Assert.Equal("You have successfully changed your password.", await NextMessage(client));
        var pia = await Session("Pia");
        Assert.Equal("newpass", VbString.Trim(pia.Account!.Password));

        static PacketWriter ChangePass(string newPassword, string oldPassword)
        {
            var p = PacketWriter.ForMessage(ClientPacket.ChangePass);
            p.WriteString(newPassword);
            p.WriteString(oldPassword);
            return p;
        }
    }
}
