using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Orake.Common.Game;
using Orake.Common.Storage;

namespace Orake.MainServer.Admin;

/// <summary>
/// Operator commands typed into the server console. Replaces the VB6 server form and code editor form.
/// </summary>
public sealed class AdminConsole : BackgroundService
{
    private readonly MainServerHub _hub;
    private readonly IRedeemCodeStore _codes;
    private readonly IHostApplicationLifetime _lifetime;
    private readonly MainServerOptions _options;

    public AdminConsole(MainServerHub hub, IRedeemCodeStore codes, IHostApplicationLifetime lifetime, IOptions<MainServerOptions> options)
    {
        _hub = hub;
        _codes = codes;
        _lifetime = lifetime;
        _options = options.Value;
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
                // Piped input can start with a byte-order mark.
                await ExecuteCommandAsync(line.TrimStart('﻿').Split(' ', StringSplitOptions.RemoveEmptyEntries), stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Console.WriteLine($"Error: {ex.Message}");
            }
        }
    }

    private async Task ExecuteCommandAsync(string[] args, CancellationToken cancellationToken)
    {
        if (args.Length == 0)
        {
            return;
        }

        switch (args[0].ToLowerInvariant())
        {
            case "help":
                PrintHelp();
                break;

            case "servers":
                foreach (var server in await _hub.GetGameServersAsync())
                {
                    Console.WriteLine($"  Server {server.Slot}: {(server.IsConnected ? $"connected ({server.RemoteAddress})" : "not connected")}");
                }

                break;

            case "players":
                var filter = args.Length > 1 ? args[1] : string.Empty;
                var players = (await _hub.GetOnlinePlayersAsync())
                    .Where(p => p.LoginName.StartsWith(filter, StringComparison.OrdinalIgnoreCase))
                    .ToList();
                foreach (var player in players)
                {
                    Console.WriteLine($"  [{player.Slot,3}] server {player.GameServerSlot} | {player.LoginName} ({player.CharacterName})");
                }

                Console.WriteLine($"  {players.Count} online");
                break;

            case "remove" when args.Length == 2:
                var removed = await _hub.RemovePlayerAsync(args[1]);
                Console.WriteLine(removed > 0 ? $"  Removed {removed} entr{(removed == 1 ? "y" : "ies")} for '{args[1]}'." : $"  '{args[1]}' is not online.");
                break;

            case "resync":
                Console.WriteLine($"  Sent the online list to {await _hub.ResyncAsync()} game server(s).");
                break;

            case "code":
                await ExecuteCodeCommandAsync(args[1..], cancellationToken);
                break;

            case "quit":
            case "exit":
                _lifetime.StopApplication();
                break;

            default:
                Console.WriteLine("  Unknown command. Type 'help'.");
                break;
        }
    }

    private async Task ExecuteCodeCommandAsync(string[] args, CancellationToken cancellationToken)
    {
        switch (args.FirstOrDefault()?.ToLowerInvariant())
        {
            case "show" when args.Length == 2:
                var slot = ParseSlot(args[1]);
                var code = await _codes.GetAsync(slot, cancellationToken);
                Console.WriteLine(code.IsEmpty ? $"  [{slot}] (empty)" : $"  [{slot}] {code.Code} -> item {code.ItemNum} x{code.ItemValue}");
                break;

            case "new" when args.Length == 4:
                var newSlot = ParseSlot(args[1]);
                var created = await CreateCodeAsync(newSlot, args[2], args[3], cancellationToken);
                Console.WriteLine($"  [{newSlot}] {created.Code} -> item {created.ItemNum} x{created.ItemValue}");
                break;

            case "range" when args.Length == 5:
                var from = ParseSlot(args[1]);
                var to = ParseSlot(args[2]);
                if (to < from)
                {
                    throw new ArgumentException("'to' must not be lower than 'from'.");
                }

                var generated = new List<string>();
                for (var i = from; i <= to; i++)
                {
                    generated.Add((await CreateCodeAsync(i, args[3], args[4], cancellationToken)).Code);
                }

                var listPath = Path.Combine(_options.GetDataDirectoryPath(), "codelist.txt");
                Directory.CreateDirectory(Path.GetDirectoryName(listPath)!);
                await File.AppendAllLinesAsync(listPath, generated, cancellationToken);
                Console.WriteLine($"  Generated {generated.Count} code(s) in slots {from}-{to}; appended to {listPath}");
                break;

            case "clear" when args.Length == 2:
                var clearSlot = ParseSlot(args[1]);
                await _codes.SetAsync(clearSlot, RedeemCode.Empty, cancellationToken);
                Console.WriteLine($"  [{clearSlot}] cleared");
                break;

            default:
                PrintHelp();
                break;
        }
    }

    private async Task<RedeemCode> CreateCodeAsync(int slot, string item, string value, CancellationToken cancellationToken)
    {
        var itemNum = ParseInRange(item, 1, GameConstants.MaxItems, "item");
        var itemValue = ParseInRange(value, 0, short.MaxValue, "value");
        var code = new RedeemCode(itemNum, itemValue, RedeemCodeGenerator.Generate());
        await _codes.SetAsync(slot, code, cancellationToken);
        return code;
    }

    private int ParseSlot(string text) => ParseInRange(text, 1, _codes.Capacity, "slot");

    private static int ParseInRange(string text, int min, int max, string name)
    {
        if (!int.TryParse(text, out var value) || value < min || value > max)
        {
            throw new ArgumentException($"{name} must be a number from {min} to {max}.");
        }

        return value;
    }

    private static void PrintHelp()
    {
        Console.WriteLine("""
              servers                              list game server connections
              players [loginPrefix]                list online players
              remove <login>                       force a player offline on all servers
              resync                               resend the online list to all game servers
              code show <slot>                     show a redeem code
              code new <slot> <item> <value>       generate a code in a slot
              code range <from> <to> <item> <value>  generate codes for a range of slots (appends codelist.txt)
              code clear <slot>                    delete a code
              quit                                 stop the server
            """);
    }
}
