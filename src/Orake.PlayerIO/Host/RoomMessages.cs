namespace Orake.PlayerIO.Host;

/// <summary>What a room message carries, read from its arguments. Anyone who can connect can send anything.</summary>
public static class RoomMessages
{
    /// <summary>The stream data of a "p" message (game traffic), given its first argument.</summary>
    /// <returns>Null when the message has none: the room drops the sender.</returns>
    public static byte[]? StreamData(object? first) => first as byte[];
}

/// <summary>An operator message: "ops", key, command, then the command's arguments.</summary>
public sealed class OpsRequest
{
    public const int DefaultLogLines = 200;

    private OpsRequest(string key, string command)
    {
        Key = key;
        Command = command;
    }

    /// <summary>What the sender gave as the operator key; the room compares it with its own.</summary>
    public string Key { get; }

    public string Command { get; }

    /// <summary>log: how many lines.</summary>
    public int Lines { get; private set; } = DefaultLogLines;

    /// <summary>put: the file's path.</summary>
    public string Path { get; private set; } = string.Empty;

    /// <summary>put: the file's contents.</summary>
    public byte[] Data { get; private set; } = new byte[0];

    /// <summary>register, delete-account: the account's login. warp: the character's name.</summary>
    public string Name { get; private set; } = string.Empty;

    /// <summary>warp: where to.</summary>
    public int Map { get; private set; }

    public int X { get; private set; }

    public int Y { get; private set; }

    /// <summary>
    /// The request in a message's arguments, or null when they are not those of a request (a key and a command, and
    /// what the command needs, each of its type): the room refuses the message.
    /// </summary>
    public static OpsRequest? Parse(object?[] args)
    {
        if (args.Length < 2 || args[0] is not string key || args[1] is not string command)
        {
            return null;
        }

        var request = new OpsRequest(key, command);
        switch (command)
        {
            case "log":
                if (args.Length > 2)
                {
                    if (args[2] is not int lines)
                    {
                        return null;
                    }

                    request.Lines = lines;
                }

                return request;
            case "put":
                if (args.Length < 4 || args[2] is not string path || args[3] is not byte[] data)
                {
                    return null;
                }

                request.Path = path;
                request.Data = data;
                return request;
            case "register":
            case "delete-account":
                if (args.Length < 3 || args[2] is not string login)
                {
                    return null;
                }

                request.Name = login;
                return request;
            case "warp":
                if (args.Length < 6 || args[2] is not string name || args[3] is not int map || args[4] is not int x || args[5] is not int y)
                {
                    return null;
                }

                request.Name = name;
                request.Map = map;
                request.X = x;
                request.Y = y;
                return request;
            default:
                return request;
        }
    }
}

/// <summary>Decides what happens to an operator message: only one that gives the room's operator key is run.</summary>
public sealed class OpsDoor
{
    /// <summary>Run the request: it gave the key.</summary>
    public const int Run = 0;

    /// <summary>The request was added to those that wait for the key.</summary>
    public const int Hold = 1;

    /// <summary>How many requests of one connection wait for the key.</summary>
    public const int MaxHeld = 4;

    /// <summary>Refuse the message and disconnect its sender.</summary>
    public const int Refuse = 2;

    private bool _loaded;
    private string? _key;

    /// <summary>
    /// The room has read its operator key from the database; null or empty when it has none. The room then asks
    /// again for the requests that waited.
    /// </summary>
    public void KeyLoaded(string? key)
    {
        _loaded = true;
        _key = key;
    }

    /// <summary>
    /// Until the room knows its key (it reads it as it starts) a request waits, a few per connection, instead of
    /// being refused: a tool that connects to a new room asks that early.
    /// </summary>
    /// <param name="request">The message as a request, null when it was malformed.</param>
    /// <param name="held">The requests of this connection that wait for the key.</param>
    public int Admit(OpsRequest? request, List<OpsRequest> held)
    {
        if (request is null)
        {
            return Refuse;
        }

        if (!_loaded)
        {
            if (held.Count >= MaxHeld)
            {
                return Refuse;
            }

            held.Add(request);
            return Hold;
        }

        return string.IsNullOrEmpty(_key) || request.Key != _key ? Refuse : Run;
    }
}
