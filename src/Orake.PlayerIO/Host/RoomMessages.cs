namespace Orake.PlayerIO.Host;

/// <summary>What a room message carries, read from its arguments. Anyone who can connect can send anything.</summary>
public static class RoomMessages
{
    /// <summary>The stream data of a "p" message (game traffic), given its first argument.</summary>
    public static byte[]? StreamData(object? first) => (byte[]?)first;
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

    /// <summary>register: the account's login. warp: the character's name.</summary>
    public string Name { get; private set; } = string.Empty;

    /// <summary>warp: where to.</summary>
    public int Map { get; private set; }

    public int X { get; private set; }

    public int Y { get; private set; }

    /// <summary>The request in a message's arguments, or null when there is no key and command.</summary>
    public static OpsRequest? Parse(object?[] args)
    {
        if (args.Length < 2)
        {
            return null;
        }

        var request = new OpsRequest((string)args[0]!, (string)args[1]!);
        switch (request.Command)
        {
            case "log":
                if (args.Length > 2)
                {
                    request.Lines = (int)args[2]!;
                }

                break;
            case "put":
                request.Path = (string)args[2]!;
                request.Data = (byte[])args[3]!;
                break;
            case "register":
                request.Name = (string)args[2]!;
                break;
            case "warp":
                request.Name = (string)args[2]!;
                request.Map = (int)args[3]!;
                request.X = (int)args[4]!;
                request.Y = (int)args[5]!;
                break;
        }

        return request;
    }
}
