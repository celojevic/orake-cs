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

if (!options.SizeGiven)
{
    // The resolution picked in the options window (VB6 Options.resolution).
    (options.Width, options.Height) = Orake.Client.Ui.GameOptions.ResolutionSize(Orake.Client.Ui.GameOptions.LoadOrCreate(Orake.Client.Ui.GameOptions.DefaultPath).Resolution);
}

if (options.PlayerIO)
{
    options.Connector = Orake.Client.Desktop.PlayerIOConnector.ConnectAsync;
}

using var game = new OrakeGame(options);
game.Run();
if (game.FailureReason is { } reason)
{
    Console.Error.WriteLine(reason);
    return 1;
}

return 0;
