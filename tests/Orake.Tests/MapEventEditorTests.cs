using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Protocol;
using Orake.GameServer;
using Orake.GameServer.Content;
using Orake.GameServer.Networking;
using Orake.Storage.LegacyFiles;
using static Orake.Tests.GameplayTests;

namespace Orake.Tests;

/// <summary>Phase 4 end to end: the map editor and the event editor.</summary>
public sealed class MapEventEditorTests : IAsyncLifetime
{
    private const int Rat = 1;
    private const int Town = 77;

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
            """);

        var stores = new LegacyGameContentStores(new LegacyFileLayout(_dataDirectory));
        await stores.Npcs.SaveAsync(Rat, new NpcDefinition { Name = "Rat".PadRight(20), Hp = 10, Level = 1 });
        await stores.Maps.SaveAsync(Town, new MapDefinition { Name = "Town".PadRight(20), Revision = 4 });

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
    public async Task AnAdminSavesTheMapAndEveryoneOnItReloads()
    {
        using var admin = await TestClient.ConnectAsync(_port);
        await CreateAndEnterAsync(admin, "mapper", "Mapper");
        using var player = await TestClient.ConnectAsync(_port);
        await CreateAndEnterAsync(player, "walker", "Walker");
        await SetAccessAsync("Mapper", AccessLevel.Mapper);

        await admin.SendAsync(PacketWriter.ForMessage(ClientPacket.RequestEditMap));
        await admin.ReceiveUntilAsync(ServerPacket.EditMap);

        var edited = new MapDefinition { Name = "New Town" };
        edited.Tiles[3, 4].Type = (byte)TileType.Blocked;
        edited.Tiles[2, 2].Layers[1].Tileset = 5;
        edited.Tiles[2, 2].Data4 = "hello";
        edited.Npcs[1] = Rat;
        edited.Tiles[6, 6].Type = (byte)TileType.NpcSpawn;
        edited.Tiles[6, 6].Data1 = 1;
        edited.FreePvp = 1;
        await admin.SendAsync(MapDataPacket(edited));

        // The rat appears for the other player, who is told to check the map (new revision) and reloads it.
        var spawn = await player.ReceiveUntilAsync(ServerPacket.SpawnNpc, r => r.ReadInt32() == 1);
        spawn.ReadInt32();
        Assert.Equal(Rat, spawn.ReadInt32());
        Assert.Equal(6, spawn.ReadInt32());
        Assert.Equal(6, spawn.ReadInt32());

        var check = await player.ReceiveUntilAsync(ServerPacket.CheckForMap);
        check.ReadInt32();
        Assert.Equal(Town, check.ReadInt32());
        Assert.Equal(5, check.ReadInt32());

        var needMap = PacketWriter.ForMessage(ClientPacket.NeedMap);
        needMap.WriteByte(1);
        await player.SendAsync(needMap);
        var data = await player.ReceiveUntilAsync(ServerPacket.MapData);
        Assert.Equal(Town, data.ReadInt32());
        Assert.Equal("New Town", data.ReadString());
        data.ReadString();
        data.ReadString();
        Assert.Equal(5, data.ReadInt32());

        // The mapper reloads too.
        var adminCheck = await admin.ReceiveUntilAsync(ServerPacket.CheckForMap);
        adminCheck.ReadInt32();
        adminCheck.ReadInt32();
        Assert.Equal(5, adminCheck.ReadInt32());

        var content = _server.Services.GetRequiredService<GameContent>();
        var live = await _server.Services.GetRequiredService<GameLoop>().InvokeAsync(() => content.Maps[Town]);
        Assert.Equal((byte)TileType.Blocked, live.Tiles[3, 4].Type);
        Assert.Equal(Rat, live.Npcs[1]);

        // Persisted in the VB6 file format.
        var stores = new LegacyGameContentStores(new LegacyFileLayout(_dataDirectory));
        var saved = await Eventually(() => TryLoadMap(stores), m => m?.Revision == 5);
        Assert.Equal("New Town", saved!.Name.TrimEnd());
        Assert.Equal((byte)TileType.Blocked, saved.Tiles[3, 4].Type);
        Assert.Equal(5, saved.Tiles[2, 2].Layers[1].Tileset);
        Assert.Equal("hello", saved.Tiles[2, 2].Data4);
        Assert.Equal(Rat, saved.Npcs[1]);
        Assert.Equal(1, saved.FreePvp);
    }

    [Fact]
    public async Task PlayersCannotSaveMaps()
    {
        using var client = await TestClient.ConnectAsync(_port);
        await CreateAndEnterAsync(client, "sneaky", "Sneaky");

        // A 1x1 map fits in a normal packet, so it reaches the handler, which ignores it.
        var tiny = new MapDefinition { Name = "Hacked", MaxX = 0, MaxY = 0, Tiles = new[,] { { new MapTile() } } };
        tiny.Tiles[0, 0].Type = (byte)TileType.Blocked;
        await client.SendAsync(MapDataPacket(tiny));
        await client.SendAsync(PacketWriter.ForMessage(ClientPacket.RequestEditMap));
        await client.SendAsync(PacketWriter.ForMessage(ClientPacket.RequestEditEvents));

        // Packets are handled in order: once a later request is answered, the save has been refused.
        await client.SendAsync(PacketWriter.ForMessage(ClientPacket.RequestSwitchesAndVariables));
        await client.ReceiveUntilAsync(ServerPacket.SwitchesAndVariables);

        var content = _server.Services.GetRequiredService<GameContent>();
        var loop = _server.Services.GetRequiredService<GameLoop>();
        var map = await loop.InvokeAsync(() => content.Maps[Town]);
        Assert.Equal("Town", map.Name.TrimEnd());
        Assert.Equal(4, map.Revision);
        Assert.Equal(GameConstants.MaxMapX, map.MaxX);

        // A full map is over the 999-byte limit for players: the connection is dropped, as in VB6.
        await client.SendAsync(MapDataPacket(new MapDefinition { Name = "Hacked" }));
        await Assert.ThrowsAnyAsync<Exception>(() => client.ReceiveUntilAsync(ServerPacket.EditMap));
        var sessions = _server.Services.GetRequiredService<ClientSessions>();
        for (var i = 0; i < 200 && await loop.InvokeAsync(() => sessions.Playing.Count()) > 0; i++)
        {
            await Task.Delay(25);
        }

        Assert.Equal(0, await loop.InvokeAsync(() => sessions.Playing.Count()));
        Assert.Equal(4, (await loop.InvokeAsync(() => content.Maps[Town])).Revision);
        Assert.Equal("Town", TryLoadMap(new LegacyGameContentStores(new LegacyFileLayout(_dataDirectory)))!.Name.TrimEnd());
    }

    [Fact]
    public async Task SavingAnEventUpdatesEveryClient()
    {
        using var developer = await TestClient.ConnectAsync(_port);
        await CreateAndEnterAsync(developer, "dev", "Dev");
        using var player = await TestClient.ConnectAsync(_port);
        await CreateAndEnterAsync(player, "fan", "Fan");

        // A player's save is ignored.
        await player.SendAsync(SaveEventPacket(3, "Nope"));

        await SetAccessAsync("Dev", AccessLevel.Developer);
        await developer.SendAsync(PacketWriter.ForMessage(ClientPacket.RequestEditEvents));
        await developer.ReceiveUntilAsync(ServerPacket.EventEditor);
        await developer.SendAsync(SaveEventPacket(3, "Greeter"));

        var update = await player.ReceiveUntilAsync(ServerPacket.EventData, r => r.ReadInt32() == 3);
        update.ReadInt32();
        Assert.Equal("Greeter", update.ReadString().TrimEnd());

        var content = _server.Services.GetRequiredService<GameContent>();
        var live = await _server.Services.GetRequiredService<GameLoop>().InvokeAsync(() => content.Events[3]);
        Assert.Equal(2, live.SubEvents.Length - 1);
        Assert.Equal("Hello there", live.SubEvents[1].Text[1].TrimEnd());
        Assert.Equal(42, live.SubEvents[2].Data[2]);
        Assert.Equal(1, live.Trigger);
        Assert.Equal(9, live.Graphic[2]);

        var stores = new LegacyGameContentStores(new LegacyFileLayout(_dataDirectory));
        var saved = await Eventually(() => TryLoadEvent(stores, 3), e => e?.Name.TrimEnd() == "Greeter");
        Assert.Equal(EventCommand.Warp, saved!.SubEvents[2].Command);
        Assert.Equal(42, saved.SubEvents[2].Data[2]);
    }

    private async Task SetAccessAsync(string characterName, AccessLevel access)
    {
        var sessions = _server.Services.GetRequiredService<ClientSessions>();
        await _server.Services.GetRequiredService<GameLoop>().InvokeAsync(() =>
        {
            sessions.Playing.Single(s => s.Name == characterName).Account!.Access = (byte)access;
            return 0;
        });
    }

    private static MapDefinition? TryLoadMap(LegacyGameContentStores stores)
    {
        try
        {
            return stores.Maps.LoadAllAsync().GetAwaiter().GetResult()[Town];
        }
        catch (IOException)
        {
            return null;
        }
    }

    private static EventDefinition? TryLoadEvent(LegacyGameContentStores stores, int index)
    {
        try
        {
            return stores.Events.LoadAllAsync().GetAwaiter().GetResult()[index];
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <summary>The client's SendMap (CMapData).</summary>
    private static PacketWriter MapDataPacket(MapDefinition map)
    {
        var p = PacketWriter.ForMessage(ClientPacket.MapData);
        p.WriteString(map.Name.TrimEnd());
        p.WriteString(string.Empty);
        p.WriteString(string.Empty);
        p.WriteByte(map.Moral);
        p.WriteInt32(map.Up);
        p.WriteInt32(map.Down);
        p.WriteInt32(map.Left);
        p.WriteInt32(map.Right);
        p.WriteInt32(map.BootMap);
        p.WriteByte(map.BootX);
        p.WriteByte(map.BootY);
        p.WriteInt32(map.Weather);
        p.WriteInt32(map.WeatherIntensity);
        p.WriteInt32(map.Fog);
        p.WriteInt32(map.FogSpeed);
        p.WriteInt32(map.FogOpacity);
        p.WriteInt32(map.Red);
        p.WriteInt32(map.Green);
        p.WriteInt32(map.Blue);
        p.WriteInt32(map.Alpha);
        p.WriteByte(map.MaxX);
        p.WriteByte(map.MaxY);
        for (var x = 0; x <= map.MaxX; x++)
        {
            for (var y = 0; y <= map.MaxY; y++)
            {
                var tile = map.Tiles[x, y];
                for (var layer = 1; layer <= GameConstants.MapLayerCount; layer++)
                {
                    p.WriteInt32(tile.Layers[layer].X);
                    p.WriteInt32(tile.Layers[layer].Y);
                    p.WriteInt32(tile.Layers[layer].Tileset);
                }

                for (var layer = 1; layer <= GameConstants.MapLayerCount; layer++)
                {
                    p.WriteInt32(tile.Autotile[layer]);
                }

                p.WriteByte(tile.Type);
                p.WriteInt32(tile.Data1);
                p.WriteInt32(tile.Data2);
                p.WriteInt32(tile.Data3);
                p.WriteString(tile.Data4);
                p.WriteByte(tile.DirBlock);
            }
        }

        for (var i = 1; i <= GameConstants.MaxMapNpcs; i++)
        {
            p.WriteInt32(map.Npcs[i]);
            p.WriteInt32(map.NpcSpawnType[i]);
        }

        p.WriteByte(map.IsMember);
        p.WriteByte(map.Panorama);
        p.WriteByte(map.DayNight);
        p.WriteByte(map.LoseItems);
        p.WriteByte(map.Minimap);
        p.WriteByte(map.FreePvp);
        return p;
    }

    /// <summary>The client's event editor save (CSaveEventData): a message, then a warp.</summary>
    private static PacketWriter SaveEventPacket(int index, string name)
    {
        var p = PacketWriter.ForMessage(ClientPacket.SaveEventData);
        p.WriteInt32(index);
        p.WriteString(name);
        p.WriteByte(0);
        p.WriteByte(0);
        p.WriteByte(0);
        p.WriteInt32(0);
        p.WriteByte(0);
        p.WriteInt32(0);
        p.WriteByte(0);
        p.WriteInt32(0);
        p.WriteInt32(0);

        p.WriteInt32(2);
        p.WriteInt32((int)EventCommand.Message);
        p.WriteInt32(1);
        p.WriteString("Hello there");
        p.WriteInt32(0);

        p.WriteInt32((int)EventCommand.Warp);
        p.WriteInt32(0);
        p.WriteInt32(3);
        p.WriteInt32(Town);
        p.WriteInt32(42);
        p.WriteInt32(7);

        p.WriteByte(1);
        p.WriteByte(0);
        p.WriteByte(0);
        p.WriteInt32(1);
        p.WriteInt32(2);
        p.WriteInt32(9);
        return p;
    }
}
