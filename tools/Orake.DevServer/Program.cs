using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Orake.Client.Core;
using Orake.Common.Game;
using Orake.Common.Persistence;
using Orake.GameServer;
using Orake.GameServer.Networking;
using Orake.Storage.LegacyFiles;

// A game server on a small sample world, with an account ready to log in, for running the game client
// without the real game data:
//   dotnet run --project tools/Orake.DevServer -- [--port 8090] [--data <folder>] [--exit-after <seconds>]
//       [--client-map "<game>\Data Files\maps\map12.map"]   (use a real map from the game client's map cache as the start map)
// Then: OrakeClient --host 127.0.0.1 --port <port> --login dev --password dev --character 1

var port = 0;
string? dataDirectory = null;
double? exitAfter = null;
for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--port": port = int.Parse(args[++i]); break;
        case "--data": dataDirectory = args[++i]; break;
        case "--client-map": SampleWorld.ClientMapFile = args[++i]; break;
        case "--exit-after": exitAfter = double.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture); break;
        default: Console.Error.WriteLine($"Unknown option {args[i]}"); return 2;
    }
}

var temporary = dataDirectory is null;
dataDirectory ??= Path.Combine(Path.GetTempPath(), "orake-devserver", Guid.NewGuid().ToString("N"));
var fresh = !Directory.Exists(Path.Combine(dataDirectory, "accounts"));
if (fresh)
{
    await SampleWorld.WriteAsync(dataDirectory);
}

var builder = Host.CreateApplicationBuilder();
builder.Logging.ClearProviders();
builder.Logging.AddSimpleConsole(o => o.SingleLine = true);
builder.Logging.SetMinimumLevel(LogLevel.Warning);
builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
{
    ["GameServer:Port"] = port.ToString(),
    ["GameServer:ListenAddress"] = "127.0.0.1",
    ["GameServer:DataDirectory"] = dataDirectory,
    ["GameServer:MainServer:Host"] = "127.0.0.1",
    ["GameServer:MainServer:Port"] = "1", // no main server; the link just keeps retrying
    ["GameServer:MainServer:ReconnectDelay"] = "01:00:00",
    ["GameServer:WebSocket:Enabled"] = "true", // for the browser client
    ["GameServer:WebSocket:Port"] = "0",
});
builder.Services.AddOptions<GameServerOptions>().Bind(builder.Configuration.GetSection(GameServerOptions.SectionName));
builder.Services.AddGameServer();
using var host = builder.Build();
await host.StartAsync();
var listeningPort = await host.Services.GetRequiredService<ClientListener>().ListeningPort.WaitAsync(TimeSpan.FromSeconds(10));

if (fresh)
{
    await SampleWorld.CreateAccountAsync(listeningPort);
}

var webSocketPort = await host.Services.GetRequiredService<WebSocketListener>().ListeningPort.WaitAsync(TimeSpan.FromSeconds(10));
Console.WriteLine($"Ready port={listeningPort} ws=ws://127.0.0.1:{webSocketPort}/game login=dev password=dev data={dataDirectory}");
using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    stop.Cancel();
};
if (exitAfter is { } seconds)
{
    stop.CancelAfter(TimeSpan.FromSeconds(seconds));
}

try
{
    await Task.Delay(Timeout.Infinite, stop.Token);
}
catch (OperationCanceledException)
{
}

await host.StopAsync();
if (temporary)
{
    try
    {
        Directory.Delete(dataDirectory, recursive: true);
    }
    catch (IOException)
    {
    }
}

return 0;

/// <summary>A one-map world: a grass field with a pond and a fence, a rat, a sword and some gold.</summary>
internal static class SampleWorld
{
    /// <summary>A map from the game client's cache to use as the start map instead of the sample one.</summary>
    public static string? ClientMapFile { get; set; }

    public const int StartMap = 77;

    public static async Task WriteAsync(string dataDirectory)
    {
        Directory.CreateDirectory(dataDirectory);
        await File.WriteAllTextAsync(Path.Combine(dataDirectory, "classes.ini"), """
            [CLASS1]
            Name=Warrior
            MaleSprite=1,2
            FemaleSprite=3
            Attack=5
            Endurance=5
            StartItemCount=5
            StartItem1=1
            StartValue1=1500000
            StartItem2=2
            StartValue2=1
            StartItem3=3
            StartValue3=25
            StartItem4=4
            StartValue4=1
            StartItem5=1
            StartValue5=250
            StartSpellCount=2
            StartSpell1=1
            StartSpell2=2
            [CLASS2]
            Name=Archer
            MaleSprite=4
            FemaleSprite=5
            Archery=5
            Endurance=3
            """);

        var stores = new LegacyGameContentStores(new LegacyFileLayout(dataDirectory));
        await stores.Items.SaveAsync(1, new ItemDefinition { Name = "Gold".PadRight(20), Type = (byte)ItemType.Currency, Pic = 1, Stackable = 1 });
        await stores.Items.SaveAsync(2, new ItemDefinition { Name = "Bronze Sword".PadRight(20), Type = (byte)ItemType.Weapon, Pic = 2, Data2 = 5 });
        // Inventory, spell book and hotbar windows: a few things to show (the Warrior starts with them).
        await stores.Items.SaveAsync(3, new ItemDefinition
        {
            Name = "Health Potion".PadRight(20), Type = (byte)ItemType.Consume, Pic = 3, Stackable = 1, AddHp = 20, Price = 10,
            Description = "A small red potion.".PadRight(255),
        });
        await stores.Items.SaveAsync(4, new ItemDefinition { Name = "Leather Armor".PadRight(20), Type = (byte)ItemType.Armor, Pic = 4, PDef = 3, Price = 50 });
        await stores.Spells.SaveAsync(1, new SpellDefinition { Name = "Fireball".PadRight(20), Type = (byte)SpellType.DamageHp, Icon = 1, MpCost = 5, Vital = 12, CooldownTime = 3 });
        await stores.Spells.SaveAsync(2, new SpellDefinition { Name = "Heal".PadRight(20), Type = (byte)SpellType.HealHp, Icon = 2, MpCost = 4, Vital = 10, CooldownTime = 5 });
        await stores.Npcs.SaveAsync(1, new NpcDefinition { Name = "Rat".PadRight(20), Sprite = 6, Hp = 5, Level = 1, Behaviour = 0, SpawnSecs = 5 });

        var map = new MapDefinition { Name = "Dev Field".PadRight(20), Moral = 0 };
        for (var x = 0; x <= map.MaxX; x++)
        {
            for (var y = 0; y <= map.MaxY; y++)
            {
                var tile = map.Tiles[x, y];
                tile.Layers[(int)MapLayer.Ground].Tileset = 1;
                tile.Layers[(int)MapLayer.Ground].X = (x + y) % 2;
                if (x is >= 3 and <= 6 && y is >= 3 and <= 5)
                {
                    tile.Layers[(int)MapLayer.Mask].Tileset = 1;
                    tile.Layers[(int)MapLayer.Mask].X = 2;
                    tile.Layers[(int)MapLayer.Mask].Y = 1;
                    tile.Type = (byte)TileType.Blocked;
                }

                if (y == 14 && x is >= 8 and <= 20)
                {
                    tile.Layers[(int)MapLayer.Fringe].Tileset = 1;
                    tile.Layers[(int)MapLayer.Fringe].X = 3;
                    tile.Layers[(int)MapLayer.Fringe].Y = 2;
                }
            }
        }

        // Map effects: an autotiled pond (the blocked mask block), a waterfall, a roof, a strip of panorama in the top
        // right. ORAKE_DEV_EFFECTS (comma separated: rain, storm, snow, fog, tint, night, day) adds more.
        for (var x = 3; x <= 6; x++)
        {
            for (var y = 3; y <= 5; y++)
            {
                var mask = map.Tiles[x, y].Layers[(int)MapLayer.Mask];
                (mask.X, mask.Y) = (0, 4);
                map.Tiles[x, y].Autotile[(int)MapLayer.Mask] = 1;
            }
        }

        for (var y = 2; y <= 5; y++)
        {
            for (var x = 9; x <= 10; x++)
            {
                var tile = map.Tiles[x, y];
                tile.Layers[(int)MapLayer.Mask2].Tileset = 1;
                (tile.Layers[(int)MapLayer.Mask2].X, tile.Layers[(int)MapLayer.Mask2].Y) = (4, 4);
                tile.Autotile[(int)MapLayer.Mask2] = 5;
            }
        }

        for (var x = 14; x <= 16; x++)
        {
            for (var y = 2; y <= 3; y++)
            {
                var roof = map.Tiles[x, y].Layers[(int)MapLayer.Roof];
                (roof.Tileset, roof.X, roof.Y) = (1, 5, 0);
            }
        }

        for (var x = 21; x <= map.MaxX; x++)
        {
            for (var y = 0; y <= 2; y++)
            {
                map.Tiles[x, y].Layers[(int)MapLayer.Ground].Tileset = 0;
            }
        }

        map.Panorama = 1;
        var effects = (Environment.GetEnvironmentVariable("ORAKE_DEV_EFFECTS") ?? string.Empty).Split(',', StringSplitOptions.TrimEntries);
        if (effects.Contains("rain"))
        {
            (map.Weather, map.WeatherIntensity) = (1, 95);
        }

        if (effects.Contains("storm"))
        {
            (map.Weather, map.WeatherIntensity) = (5, 100);
        }

        if (effects.Contains("snow"))
        {
            (map.Weather, map.WeatherIntensity) = (2, 90);
        }

        if (effects.Contains("fog"))
        {
            (map.Fog, map.FogSpeed, map.FogOpacity) = (1, 200, 150);
        }

        if (effects.Contains("tint"))
        {
            (map.Red, map.Green, map.Blue, map.Alpha) = (255, 80, 0, 60);
        }

        map.DayNight = effects.Contains("night") ? (byte)1 : effects.Contains("day") ? (byte)2 : (byte)0;

        if (ClientMapFile is not null)
        {
            // The client's map cache (VB6 SaveMap) has the same layout as the server's map record. Its NPCs and
            // events refer to content this world doesn't have, so they're left out.
            var dayNight = map.DayNight;
            map = Vb6Binary.Read<MapDefinition>(File.ReadAllBytes(ClientMapFile));
            Array.Clear(map.Npcs);
            Array.Clear(map.NpcSpawnType);
            foreach (var tile in map.Tiles)
            {
                if (tile.Type is (byte)TileType.NpcSpawn or (byte)TileType.Event or (byte)TileType.Warp)
                {
                    tile.Type = 0;
                }
            }

            // A revision taken from the file's contents: a different source map never matches what the client cached
            // for the start map, and the same one is reused from the client's cache.
            map.Revision = 100_000 + (int)(BitConverter.ToUInt32(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(ClientMapFile))) % 1_000_000);
            map.DayNight = dayNight;
            map.Up = map.Down = map.Left = map.Right = 0;
            map.BootMap = 0;
            await stores.Maps.SaveAsync(StartMap, map);
            return;
        }

        map.Npcs[1] = 1;
        map.Tiles[18, 6].Type = (byte)TileType.NpcSpawn;
        map.Tiles[18, 6].Data1 = 1;
        map.Tiles[12, 7].Type = (byte)TileType.Item;
        map.Tiles[12, 7].Data1 = 1;
        map.Tiles[12, 7].Data2 = 50;
        map.Tiles[13, 7].Type = (byte)TileType.Item;
        map.Tiles[13, 7].Data1 = 2;
        map.Tiles[13, 7].Data2 = 1;
        await stores.Maps.SaveAsync(StartMap, map);
    }

    /// <summary>Registers dev/dev with a warrior named Dev.</summary>
    public static async Task CreateAccountAsync(int port)
    {
        using var client = new GameClient();
        await client.ConnectAsync("127.0.0.1", port);
        var characterScreen = false;
        var newCharacterScreen = false;
        client.Events.CharacterScreen += () => characterScreen = true;
        client.Events.NewCharacterScreen += () => newCharacterScreen = true;
        client.Login.SendNewAccount("dev", "dev", "dev@example.com");
        await client.WaitUntilAsync(() => characterScreen);
        client.Login.SendRequestNewChar(1);
        await client.WaitUntilAsync(() => newCharacterScreen);
        client.Login.SendAddChar("Dev", Sex.Male, 1, 0);
        await client.WaitUntilAsync(() => client.State.InGame && client.State.CanMove);
        client.Session.Logout();
        await Task.Delay(500);
    }
}
