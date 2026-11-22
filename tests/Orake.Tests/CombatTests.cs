using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Protocol;
using Orake.GameServer;
using Orake.GameServer.Networking;
using Orake.GameServer.World;
using Orake.Storage.LegacyFiles;
using static Orake.Tests.GameplayTests;

namespace Orake.Tests;

/// <summary>Phase 3b end to end: killing NPCs, NPC drops, and aggressive NPCs killing players.</summary>
public sealed class CombatTests : IAsyncLifetime
{
    private const int Bone = 1;
    private const int Rat = 1;
    private const int Ogre = 2;
    private const int Heal = 1;

    private readonly string _dataDirectory = Path.Combine(Path.GetTempPath(), "orake-tests", Guid.NewGuid().ToString("N"));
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
        await stores.Items.SaveAsync(Bone, new ItemDefinition { Name = "Bone".PadRight(20), Type = (byte)ItemType.None });

        // A rat with 1 HP that always drops a bone, and an ogre that hits very hard and attacks on sight.
        var rat = new NpcDefinition { Name = "Rat".PadRight(20), Hp = 1, Behaviour = (byte)NpcBehaviour.AttackWhenAttacked, Level = 1, SpawnSecs = 3600 };
        rat.DropItem[1] = Bone;
        rat.DropItemValue[1] = 1;
        rat.DropChance[1] = 1;
        await stores.Npcs.SaveAsync(Rat, rat);
        await stores.Npcs.SaveAsync(Ogre, new NpcDefinition
        {
            Name = "Ogre".PadRight(20), Hp = 1000, Behaviour = (byte)NpcBehaviour.AttackOnSight, Range = 3, Damage = 100000, Level = 1,
        });

        // Map 77: the rat spawns just below the start tile (14, 9). Map 78: the ogre, next to tile (5, 5).
        var town = new MapDefinition { Name = "Town".PadRight(20) };
        town.Npcs[1] = Rat;
        town.Tiles[14, 10].Type = (byte)TileType.NpcSpawn;
        // Wall the NPC in so its random wandering can't take it out of reach.
        town.Tiles[13, 10].Type = (byte)TileType.Blocked;
        town.Tiles[15, 10].Type = (byte)TileType.Blocked;
        town.Tiles[14, 11].Type = (byte)TileType.Blocked;
        town.Tiles[14, 10].Data1 = 1;
        await stores.Maps.SaveAsync(77, town);

        var lair = new MapDefinition { Name = "Lair".PadRight(20) };
        lair.Npcs[1] = Ogre;
        lair.Tiles[5, 6].Type = (byte)TileType.NpcSpawn;
        lair.Tiles[5, 6].Data1 = 1;
        await stores.Maps.SaveAsync(78, lair);
        await stores.Maps.SaveAsync(79, new MapDefinition { Name = "Field".PadRight(20) });
        await stores.Spells.SaveAsync(Heal, new SpellDefinition { Name = "Heal".PadRight(20), Type = (byte)SpellType.HealHp, Vital = 10, CooldownTime = 5 });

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
    public async Task KillingAnNpcDropsItsLoot()
    {
        using var client = await TestClient.ConnectAsync(_port);
        await CreateAndEnterAsync(client, "erin", "Erin");

        var face = PacketWriter.ForMessage(ClientPacket.PlayerDir);
        face.WriteByte((byte)Direction.Down);
        await client.SendAsync(face);

        var attack = PacketWriter.ForMessage(ClientPacket.Attack);
        attack.WriteByte(0);
        await client.SendAsync(attack);

        // The loot drops (reserved for the killer), then the rat dies.
        var drop = await client.ReceiveUntilAsync(ServerPacket.SpawnItem, r => r.ReadInt32() > 0 && r.ReadString() == "Erin");
        drop.ReadInt32();
        drop.ReadString();
        Assert.Equal(Bone, drop.ReadInt32());

        var dead = await client.ReceiveUntilAsync(ServerPacket.NpcDead);
        Assert.Equal(1, dead.ReadInt32());
    }

    [Fact]
    public async Task AggressiveNpcsHuntAndKillPlayers()
    {
        using var client = await TestClient.ConnectAsync(_port);
        await CreateAndEnterAsync(client, "finn", "Finn");

        var loop = _server.Services.GetRequiredService<GameLoop>();
        var sessions = _server.Services.GetRequiredService<ClientSessions>();
        await loop.InvokeAsync(() =>
        {
            var finn = sessions.Playing.Single();
            _server.Services.GetRequiredService<Orake.GameServer.Features.WorldFeature>().Warp(finn, 78, 5, 5);
            return 0;
        });

        // Players are safe while loading a map.
        await client.ReceiveUntilAsync(ServerPacket.CheckForMap);
        var needMap = PacketWriter.ForMessage(ClientPacket.NeedMap);
        needMap.WriteByte(1);
        await client.SendAsync(needMap);
        await client.ReceiveUntilAsync(ServerPacket.MapDone);

        var message = await client.ReceiveUntilAsync(ServerPacket.PlayerMsg, r => r.ReadString().StartsWith("You have been killed", StringComparison.Ordinal), TimeSpan.FromSeconds(20));
        Assert.Equal("You have been killed by Ogre.", message.ReadString());

        // After 5 seconds the player respawns at the start.
        var respawn = await client.ReceiveUntilAsync(ServerPacket.CheckForMap);
        respawn.ReadInt32();
        Assert.Equal(77, respawn.ReadInt32());
    }

    [Fact]
    public async Task PlayersCanFightOnPvpMaps()
    {
        using var attacker = await TestClient.ConnectAsync(_port);
        await CreateAndEnterAsync(attacker, "gwen", "Gwen");
        using var victim = await TestClient.ConnectAsync(_port);
        await CreateAndEnterAsync(victim, "hugo", "Hugo");

        var loop = _server.Services.GetRequiredService<GameLoop>();
        var sessions = _server.Services.GetRequiredService<ClientSessions>();
        var world = _server.Services.GetRequiredService<Orake.GameServer.Features.WorldFeature>();
        await loop.InvokeAsync(() =>
        {
            var gwen = sessions.Playing.Single(s => s.Name == "Gwen");
            var hugo = sessions.Playing.Single(s => s.Name == "Hugo");
            gwen.Character!.Stats[(int)Stat.Attack] = 200;
            world.Warp(gwen, 79, 5, 5);
            world.Warp(hugo, 79, 5, 6);
            gwen.Character.Dir = (byte)Direction.Down;
            return 0;
        });

        foreach (var client in new[] { attacker, victim })
        {
            await client.ReceiveUntilAsync(ServerPacket.CheckForMap);
            var needMap = PacketWriter.ForMessage(ClientPacket.NeedMap);
            needMap.WriteByte(1);
            await client.SendAsync(needMap);
            await client.ReceiveUntilAsync(ServerPacket.MapDone);
        }

        var attack = PacketWriter.ForMessage(ClientPacket.Attack);
        attack.WriteByte(0);
        await attacker.SendAsync(attack);

        // The hit shows over Hugo's tile.
        var hit = await victim.ReceiveUntilAsync(ServerPacket.ActionMsg, r => r.ReadString().StartsWith('-'));
        hit.ReadString();
        hit.ReadInt32();
        hit.ReadInt32();
        Assert.Equal(5 * 32, hit.ReadInt32());
        Assert.Equal(6 * 32, hit.ReadInt32());
    }

    [Fact]
    public async Task CastingAHealPutsTheSpellOnCooldown()
    {
        using var client = await TestClient.ConnectAsync(_port);
        await CreateAndEnterAsync(client, "ivy", "Ivy");
        var loop = _server.Services.GetRequiredService<GameLoop>();
        var sessions = _server.Services.GetRequiredService<ClientSessions>();
        await loop.InvokeAsync(() => sessions.Playing.Single().Character!.Spells[1] = Heal);

        var cast = PacketWriter.ForMessage(ClientPacket.Cast);
        cast.WriteInt32(1);
        cast.WriteInt32(0);
        await client.SendAsync(cast);

        var cooldown = await client.ReceiveUntilAsync(ServerPacket.Cooldown);
        Assert.Equal(1, cooldown.ReadInt32());

        // A second cast is refused while cooling down.
        await client.SendAsync(cast);
        var refused = await client.ReceiveUntilAsync(ServerPacket.BattleMsg);
        Assert.Equal("Spell hasn't cooled down yet!", refused.ReadString());
    }

    [Theory]
    [InlineData(5, 5, 5, 0, 360)]
    [InlineData(5, 5, 5, 9, 180)]
    [InlineData(5, 5, 9, 5, 90)]
    [InlineData(5, 5, 1, 5, 270)]
    public void ProjectileAnglesMatchVb6(int cx, int cy, int tx, int ty, double expected) =>
        Assert.Equal(expected, Combat.Angle(cx, cy, tx, ty));
}
