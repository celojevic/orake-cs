// Operator commands for the Player.IO world room. The room checks every command against its operator key, which it
// makes on first start and writes to the game's error log on the Player.IO dashboard.
//
//   dotnet run --project tools/Orake.PlayerIO.Ops -- <command>
//     status                        players, files in BigDB, pending saves
//     stats                         how hard the room works: event and tick times, traffic (since the last stats)
//     log [lines] [wait seconds]    the room's recent log, optionally after staying in the room a while
//     put <local file> <data path>  store one file of the data folder (e.g. accounts/name.bin)
//     import-account <data folder> <login>
//                                   copy an account from a legacy data folder: account, banks, character names
//     delete-account <login>        remove an account for good: account, banks, character names (not while it plays)
//
// The key comes from the ORAKE_OPS_KEY environment variable.

using PlayerIOClient;

const string GameId = "orake-ilwitrjtueqr9kye7addfa";
const string RoomType = "World";
const string RoomId = "world";

var key = Environment.GetEnvironmentVariable("ORAKE_OPS_KEY");
if (string.IsNullOrEmpty(key) || args.Length == 0)
{
    Console.Error.WriteLine("Set ORAKE_OPS_KEY and give a command: status | stats | log [lines] [wait seconds] | put <file> <path> | import-account <data folder> <login> | delete-account <login>");
    return 2;
}

var client = PlayerIO.Authenticate(GameId, "public", new Dictionary<string, string> { ["userId"] = "ops" }, null);
client.Multiplayer.UseSecureConnections = true; // commands carry the operator key
var connection = client.Multiplayer.CreateJoinRoom(RoomId, RoomType, true, null, new Dictionary<string, string> { ["ops"] = "1" });
var replies = new System.Collections.Concurrent.BlockingCollection<Message>();
connection.OnMessage += (_, message) =>
{
    if (message.Type == "ops")
    {
        replies.Add(message);
    }
};
connection.OnDisconnect += (_, reason) => Console.Error.WriteLine($"Disconnected: {reason}");

try
{
    switch (args[0])
    {
        case "status":
        case "stats":
            Console.WriteLine(Ask(args[0]));
            break;
        case "log":
            if (args.Length > 2)
            {
                // Stay in the room meanwhile, so it doesn't close (and lose its log) when the last player leaves.
                // The room drops a connection that hasn't shown the operator key in its first half minute.
                Ask("status");
                Thread.Sleep(TimeSpan.FromSeconds(double.Parse(args[2], System.Globalization.CultureInfo.InvariantCulture)));
            }

            Console.WriteLine(Ask("log", args.Length > 1 ? int.Parse(args[1]) : 200));
            break;
        case "put" when args.Length == 3:
            Put(args[1], args[2]);
            break;
        case "delete-account" when args.Length == 2:
            Console.WriteLine(Ask("delete-account", args[1]));
            break;
        case "import-account" when args.Length == 3:
            ImportAccount(args[1], args[2]);
            break;
        default:
            Console.Error.WriteLine($"Unknown command: {string.Join(' ', args)}");
            return 2;
    }

    return 0;
}
finally
{
    connection.Disconnect();
}

string Ask(string command, params object[] arguments)
{
    connection.Send("ops", [key, command, .. arguments]);
    if (!replies.TryTake(out var reply, TimeSpan.FromSeconds(30)))
    {
        throw new TimeoutException($"No answer to {command}.");
    }

    return string.Join(" ", Enumerable.Range(1, (int)reply.Count - 1).Select(i => reply[(uint)i]));
}

void Put(string file, string path)
{
    var answer = Ask("put", path.Replace('\\', '/'), File.ReadAllBytes(file));
    Console.WriteLine(answer);
    if (!answer.EndsWith(" ok", StringComparison.Ordinal))
    {
        throw new InvalidOperationException($"Storing {path} failed.");
    }
}

void ImportAccount(string dataFolder, string login)
{
    foreach (var folder in new[] { "accounts", "banks", "banks_m" })
    {
        var file = Path.Combine(dataFolder, folder, login + ".bin");
        if (File.Exists(file))
        {
            Put(file, $"{folder}/{login}.bin");
        }
    }

    Console.WriteLine(Ask("register", login));
}
