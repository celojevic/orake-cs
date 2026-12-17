// Stress test for the Player.IO world room: bots that play through the game's own client code, each on a Player.IO
// connection of its own, spread over many maps (the whole world is one room). Every bot logs in to its account
// (<prefix>01, <prefix>02, ...; made the first time, then reused, so runs don't fill BigDB), is warped by the operator
// command to a map of its own, then walks about, attacks and says a line in map chat now and then, which times the
// round trip. Every 10 seconds it prints the bots' side (in game, round trips, disconnects) and the room's (the
// operator's "stats": event and tick times, traffic, send backlog).
//
//   dotnet run --project tools/Orake.PlayerIO.Stress -- [--bots 20] [--seconds 120] [--ramp-ms 500]
//       [--maps-from data-local/Data/maps] [--map-count 20] [--instances] [--client-data "<client Data Files copy>"]
//       [--prefix stress] [--packets] [--relog 3]
//
// --relog N instead puts one bot in the game, then logs it out as the Log Out button does and straight back in on a
// new connection, N times, timing each return to the character screen.
//
// --client-data gives the bots a client data folder for their content cache, as a real player's install has; without
// it, every bot is sent the game's whole content on entering, as a brand new player would be. The bots write to it,
// so give a copy. The operator key comes from the ORAKE_OPS_KEY environment variable.

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using Orake.Client;
using Orake.Client.Core;
using Orake.Client.Core.Networking;
using Orake.Client.Core.State;
using Orake.Common.Game;
using PlayerIOClient;

var bots = IntOption("--bots", 20);
var seconds = IntOption("--seconds", 120);
var rampMs = IntOption("--ramp-ms", 500);
var mapCount = IntOption("--map-count", 20);
var prefix = Option("--prefix") ?? "stress";
var clientData = Option("--client-data");
var maps = PickMaps(Option("--maps-from"), mapCount);
var key = Environment.GetEnvironmentVariable("ORAKE_OPS_KEY");
if (string.IsNullOrEmpty(key))
{
    Console.Error.WriteLine("Set ORAKE_OPS_KEY (the room's operator key).");
    return 2;
}

Console.WriteLine($"{bots} bots, {seconds} s, maps {string.Join(",", maps)}{(clientData is null ? ", no client cache" : "")}");
var ops = new Operator(key);
Console.WriteLine("room: " + ops.Ask("stats")); // starts the room's measuring window

if (IntOption("--relog", 0) is > 0 and var relogs)
{
    var bot = new Bot(1, $"{prefix}01", maps[0], clientData);
    await bot.EnterAsync();
    Console.WriteLine($"  {bot.Name} in game");
    for (var i = 1; i <= relogs; i++)
    {
        try
        {
            Console.WriteLine($"  relog {i}: character screen after {await bot.RelogAsync():0} ms");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"  relog {i} failed: {ex.Message}");
            break;
        }

        bot.Client.Login.SendRequestUseChar(1);
        await bot.Client.WaitUntilAsync(() => bot.Client.State.InGame && bot.Client.State.CanMove, TimeSpan.FromSeconds(30));
    }

    bot.Dispose();
    return 0;
}

var stopwatch = Stopwatch.StartNew();
var active = new ConcurrentQueue<Bot>();
var failures = new ConcurrentQueue<string>();
var joins = new ConcurrentBag<double>();
var starting = new ConcurrentBag<Task>();
// Bots join one at a time in the background, while the loop below drives those already in.
var ramp = Task.Run(async () =>
{
    for (var i = 1; i <= bots; i++)
    {
        var bot = new Bot(i, $"{prefix}{i:00}", maps[(i - 1) % maps.Length], clientData);
        starting.Add(Task.Run(async () =>
        {
            try
            {
                var started = Stopwatch.StartNew();
                await bot.EnterAsync();
                var warp = ops.Ask("warp", bot.Name, bot.TargetMap, 10 + (bot.Index % 5), 10 + (bot.Index % 7));
                joins.Add(started.Elapsed.TotalMilliseconds);
                Console.WriteLine($"  {bot.Name} in game after {started.Elapsed.TotalSeconds:0.0} s; {warp}");
                active.Enqueue(bot);
            }
            catch (Exception ex)
            {
                failures.Enqueue($"{bot.Name}: {ex.GetType().Name}: {ex.Message}");
                Console.WriteLine($"  {bot.Name} failed to enter: {ex.Message}");
                bot.Dispose();
            }
        }));
        await Task.Delay(rampMs);
    }
});

// One loop drives every bot that is in game: what a front end does each frame, plus the bot's choices.
var playing = new List<Bot>();
var nextReport = stopwatch.Elapsed + TimeSpan.FromSeconds(10);
var deadline = TimeSpan.FromSeconds(seconds);
while (stopwatch.Elapsed < deadline)
{
    while (active.TryDequeue(out var bot))
    {
        playing.Add(bot);
    }

    var now = Environment.TickCount64;
    foreach (var bot in playing)
    {
        bot.Step(now);
    }

    if (stopwatch.Elapsed >= nextReport)
    {
        nextReport += TimeSpan.FromSeconds(10);
        Report();
    }

    await Task.Delay(20);
}

await ramp;
await Task.WhenAll(starting);
Report();
Console.WriteLine();
Console.WriteLine("SUMMARY");
Console.WriteLine($"  entered: {joins.Count} of {bots}; enter time p50 {Percentile(joins, 50) / 1000:0.0} s, max {Percentile(joins, 100) / 1000:0.0} s");
var allTrips = playing.SelectMany(b => b.RoundTrips).ToList();
Console.WriteLine($"  chat round trips: {allTrips.Count}, p50 {Percentile(allTrips, 50):0} ms, p95 {Percentile(allTrips, 95):0} ms, max {Percentile(allTrips, 100):0} ms, unanswered {playing.Sum(b => b.Unanswered)}");
Console.WriteLine($"  disconnected while playing: {playing.Count(b => b.Disconnected)}; moves {playing.Sum(b => b.Moves)}, attacks {playing.Sum(b => b.Attacks)}");
Console.WriteLine($"  whole maps downloaded: {playing.Sum(b => b.MapDownloads)} (cached copy missing or out of date)");
if (args.Contains("--packets") && playing.FirstOrDefault() is { } first)
{
    Console.WriteLine($"  packets {first.Name} received, most first: " +
        string.Join(", ", first.Packets.OrderByDescending(p => p.Value).Take(15).Select(p => $"{p.Key} {p.Value}")));
}
foreach (var failure in failures)
{
    Console.WriteLine("  failed: " + failure);
}

foreach (var bot in playing)
{
    bot.Dispose();
}

ops.Dispose();
return 0;

void Report()
{
    var trips = playing.SelectMany(b => b.TakeRecentTrips()).ToList();
    Console.WriteLine(
        $"[{stopwatch.Elapsed.TotalSeconds,5:0}s] bots in game {playing.Count(b => !b.Disconnected && b.Client.State.InGame)}/{bots}, " +
        $"maps {playing.Where(b => !b.Disconnected).Select(b => b.Client.State.MapNumber).Distinct().Count()}, " +
        $"chat rtt p50 {Percentile(trips, 50):0} p95 {Percentile(trips, 95):0} max {Percentile(trips, 100):0} ms ({trips.Count}), disconnects {playing.Count(b => b.Disconnected)}");
    try
    {
        Console.WriteLine("        room: " + ops.Ask("stats"));
    }
    catch (Exception ex)
    {
        Console.WriteLine("        room: no answer (" + ex.Message + ")");
    }
}

static double Percentile(IEnumerable<double> values, int percent)
{
    var sorted = values.Order().ToList();
    return sorted.Count == 0 ? 0 : sorted[Math.Clamp((int)Math.Ceiling(percent / 100.0 * sorted.Count) - 1, 0, sorted.Count - 1)];
}

string? Option(string name)
{
    var index = Array.IndexOf(args, name);
    return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
}

int IntOption(string name, int fallback) => Option(name) is { } value ? int.Parse(value, CultureInfo.InvariantCulture) : fallback;

// The biggest map files are the maps with the most in them. Not the instance templates (301-500): the client
// downloads those on every visit (up to ~1 MB each), as VB6 did; --instances keeps them.
int[] PickMaps(string? folder, int count) => folder is null || !Directory.Exists(folder)
    ? Enumerable.Range(1, count).ToArray()
    : new DirectoryInfo(folder).GetFiles("map*.dat")
        .OrderByDescending(f => f.Length)
        .Select(f => int.TryParse(Path.GetFileNameWithoutExtension(f.Name)[3..], out var n) ? n : 0)
        .Where(n => n > 0 && (args.Contains("--instances") || n is <= 300 or > 500))
        .Take(count)
        .ToArray();

/// <summary>The world room on Player.IO, and the bots' password.</summary>
static class World
{
    public const string GameId = "orake-ilwitrjtueqr9kye7addfa";
    public const string RoomType = "World";
    public const string RoomId = "world";
    public const string Password = "stress-bot-1";
}

/// <summary>One bot: a Player.IO connection and the game's client code.</summary>
sealed class Bot(int index, string name, int targetMap, string? clientData) : IDisposable
{
    private readonly Random _random = new(index);
    private readonly List<double> _recentTrips = [];
    private Connection? _connection;
    private long _nextMove;
    private long _nextAttack;
    private long _nextChat;
    private string? _pingToken;
    private long _pingSent;
    private int _pingCount;

    public int Index => index;
    public string Name => name;
    public int TargetMap => targetMap;
    public GameClient Client { get; private set; } = null!;
    public List<double> RoundTrips { get; } = [];
    public bool Disconnected { get; private set; }
    public int Unanswered { get; private set; }
    public int Moves { get; private set; }
    public int Attacks { get; private set; }

    /// <summary>Maps the server sent whole (the bot's cached copy was missing or out of date).</summary>
    public int MapDownloads { get; private set; }

    /// <summary>Packets received, by type (printed for the first bot with --packets).</summary>
    public Dictionary<Orake.Common.Protocol.ServerPacket, int> Packets { get; } = new();

    public async Task EnterAsync()
    {
        string? alert = null;
        var characterScreen = false;
        Connect(a => alert = a, () => characterScreen = true);
        Client.Login.SendLogin(name, World.Password);
        await Client.WaitUntilAsync(() => characterScreen || alert is not null, TimeSpan.FromSeconds(30));
        if (alert is not null)
        {
            // No such account yet: make it, with a character, on a new connection (the server closes this one).
            Dispose();
            alert = null;
            characterScreen = false;
            var newCharacterScreen = false;
            Connect(a => alert = a, () => characterScreen = true);
            Client.Events.NewCharacterScreen += () => newCharacterScreen = true;
            Client.Login.SendNewAccount(name, World.Password, $"{name}@example.invalid");
            await Client.WaitUntilAsync(() => characterScreen || alert is not null, TimeSpan.FromSeconds(30));
            Fail(alert);
            Client.Login.SendRequestNewChar(1);
            await Client.WaitUntilAsync(() => newCharacterScreen || alert is not null, TimeSpan.FromSeconds(30));
            Fail(alert);
            Client.Login.SendAddChar(name, Sex.Male, 1, 0);
        }
        else
        {
            Client.Login.SendRequestUseChar(1);
        }

        await Client.WaitUntilAsync(() => (Client.State.InGame && Client.State.CanMove) || alert is not null, TimeSpan.FromSeconds(60));
        Fail(alert);
        Client.Events.Disconnected += () => Disconnected = true;
        Client.Chat.ChatLineAdded += line =>
        {
            if (_pingToken is not null && line.Text.Contains(_pingToken, StringComparison.Ordinal))
            {
                var ms = (double)(Environment.TickCount64 - _pingSent);
                RoundTrips.Add(ms);
                lock (_recentTrips)
                {
                    _recentTrips.Add(ms);
                }

                _pingToken = null;
            }
        };
        var now = Environment.TickCount64;
        _nextMove = now + _random.Next(500, 1500);
        _nextAttack = now + _random.Next(1000, 3000);
        _nextChat = now + _random.Next(2000, 10000);
    }

    /// <summary>
    /// Logs out as the game's Log Out button does, then straight back in on a new connection, as the front end does
    /// next. Returns the milliseconds until the character screen.
    /// </summary>
    public async Task<double> RelogAsync()
    {
        var started = Stopwatch.StartNew();
        Client.Session.Logout();
        Dispose();
        string? alert = null;
        var characterScreen = false;
        Connect(a => alert = a, () => characterScreen = true);
        Client.Login.SendLogin(name, World.Password);
        await Client.WaitUntilAsync(() => characterScreen || alert is not null, TimeSpan.FromSeconds(60));
        Fail(alert);
        return started.Elapsed.TotalMilliseconds;
    }

    private static void Fail(string? alert)
    {
        if (alert is not null)
        {
            throw new InvalidOperationException("Server said: " + alert);
        }
    }

    private void Connect(Action<string> onAlert, Action onCharacterScreen)
    {
        var client = PlayerIO.Authenticate(World.GameId, "public", new Dictionary<string, string> { ["userId"] = "stress-" + name }, null);
        client.Multiplayer.UseSecureConnections = true; // as the game client
        var connection = client.Multiplayer.CreateJoinRoom(World.RoomId, World.RoomType, true, null, null);
        MessageTransport? transport = null;
        transport = new MessageTransport("Player.IO world", chunk =>
        {
            if (!connection.Connected)
            {
                return false;
            }

            connection.Send("p", chunk);
            return true;
        }, connection.Disconnect);
        connection.OnMessage += (_, message) =>
        {
            if (message.Type == "p")
            {
                transport.Receive(message.GetByteArray(0));
            }
        };
        connection.OnDisconnect += (_, _) => transport.Disconnected();
        connection.Send("join");
        _connection = connection;
        Client = new GameClient(clientData is null ? null : new FileClientCache(clientData));
        Client.Events.Alert += onAlert;
        Client.Events.PacketHandled += packet =>
        {
            Packets[packet] = Packets.GetValueOrDefault(packet) + 1;
            if (packet == Orake.Common.Protocol.ServerPacket.MapData)
            {
                MapDownloads++;
            }
        };
        Client.Events.CharacterScreen += onCharacterScreen;
        Client.Connect(transport);
    }

    /// <summary>One frame: packets in, the client's timers, and maybe a move, an attack or a line of chat.</summary>
    public void Step(long now)
    {
        if (Disconnected)
        {
            return;
        }

        Client.ProcessIncoming();
        Client.Update(now);
        if (!Client.State.InGame)
        {
            return;
        }

        if (now >= _nextMove && Client.State.CanMove)
        {
            _nextMove = now + _random.Next(300, 900);
            Client.World.Move((Direction)_random.Next(4));
            Moves++;
        }

        if (now >= _nextAttack)
        {
            _nextAttack = now + _random.Next(1000, 3000);
            Client.Combat.SendAttack();
            Attacks++;
        }

        if (now >= _nextChat)
        {
            if (_pingToken is not null)
            {
                Unanswered++;
            }

            _nextChat = now + _random.Next(8000, 12000);
            _pingToken = $"{name}#{++_pingCount}";
            _pingSent = now;
            Client.Chat.SendSayMsg("ping " + _pingToken);
        }
    }

    public List<double> TakeRecentTrips()
    {
        lock (_recentTrips)
        {
            var trips = _recentTrips.ToList();
            _recentTrips.Clear();
            return trips;
        }
    }

    public void Dispose()
    {
        try
        {
            _connection?.Disconnect();
        }
        catch (Exception)
        {
            // Already gone.
        }
    }
}

/// <summary>The operator connection: commands and their answers (see Orake.PlayerIO.Ops).</summary>
sealed class Operator : IDisposable
{
    private readonly string _key;
    private readonly Connection _connection;
    private readonly BlockingCollection<PlayerIOClient.Message> _replies = new();
    private readonly object _sync = new();

    public Operator(string key)
    {
        _key = key;
        var client = PlayerIO.Authenticate(World.GameId, "public", new Dictionary<string, string> { ["userId"] = "ops-stress" }, null);
        client.Multiplayer.UseSecureConnections = true; // commands carry the operator key
        _connection = client.Multiplayer.CreateJoinRoom(World.RoomId, World.RoomType, true, null, new Dictionary<string, string> { ["ops"] = "1" });
        _connection.OnMessage += (_, message) =>
        {
            if (message.Type == "ops")
            {
                _replies.Add(message);
            }
        };
    }

    /// <summary>One command at a time, so each answer is matched with its question.</summary>
    public string Ask(string command, params object[] arguments)
    {
        lock (_sync)
        {
            _connection.Send("ops", [_key, command, .. arguments]);
            if (!_replies.TryTake(out var reply, TimeSpan.FromSeconds(30)))
            {
                throw new TimeoutException($"No answer to {command}.");
            }

            return string.Join(" ", Enumerable.Range(1, (int)reply.Count - 1).Select(i => reply[(uint)i]));
        }
    }

    public void Dispose() => _connection.Disconnect();
}
