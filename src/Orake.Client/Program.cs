using Orake.Client;

ClientOptions options;
try
{
    options = ClientOptions.Parse(args);
}
catch (Exception ex) when (ex is ArgumentException or FormatException)
{
    Console.Error.WriteLine(ex.Message);
    return 2;
}

using var game = new OrakeGame(options);
game.Run();
if (game.FailureReason is { } reason)
{
    Console.Error.WriteLine(reason);
    return 1;
}

return 0;
