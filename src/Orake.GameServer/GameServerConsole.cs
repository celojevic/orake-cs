using Microsoft.Extensions.Hosting;
using Orake.GameServer.Operator;

namespace Orake.GameServer;

/// <summary>Reads operator commands from the console; <see cref="ServerCommands"/> runs them on the game loop.</summary>
public sealed class GameServerConsole : BackgroundService
{
    private readonly ServerCommands _commands;

    public GameServerConsole(ServerCommands commands)
    {
        _commands = commands;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        Console.WriteLine("Type 'help' for commands.");
        while (!stoppingToken.IsCancellationRequested)
        {
            var line = await Task.Run(Console.ReadLine, stoppingToken).WaitAsync(stoppingToken);
            if (line is null)
            {
                return; // stdin closed (e.g. running as a service): keep the server running without a console.
            }

            try
            {
                foreach (var output in await _commands.ExecuteAsync(line, stoppingToken))
                {
                    Console.WriteLine($"  {output}");
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Console.WriteLine($"  Error: {ex.Message}");
            }
        }
    }
}
