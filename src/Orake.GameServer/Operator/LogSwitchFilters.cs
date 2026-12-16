using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Orake.GameServer.Operator;

/// <summary>Adds filter rules that read <see cref="LogSwitches"/> on every log call, so toggles apply at once.</summary>
public sealed class LogSwitchFilters : IConfigureOptions<LoggerFilterOptions>
{
    private readonly LogSwitches _switches;

    public LogSwitchFilters(LogSwitches switches)
    {
        _switches = switches;
    }

    public void Configure(LoggerFilterOptions options)
    {
        options.Rules.Add(new LoggerFilterRule(null, LogSwitches.EventLogCategory, null, (_, _, _) => _switches.EventLogs));
        options.Rules.Add(new LoggerFilterRule(null, LogSwitches.PlayerLogCategory, null, (_, _, _) => _switches.InventoryLogs));
        options.Rules.Add(new LoggerFilterRule(null, LogSwitches.MarketLogCategory, null, (_, _, _) => _switches.InventoryLogs));
        options.Rules.Add(new LoggerFilterRule(null, LogSwitches.RespondLogCategory, null,
            (_, _, level) => level >= LogLevel.Information || _switches.RespondLog));
    }
}
