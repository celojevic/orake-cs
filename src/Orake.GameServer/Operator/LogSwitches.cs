namespace Orake.GameServer.Operator;

/// <summary>
/// The VB6 server form's log check boxes, as runtime switches on logger categories: "Event Logs"
/// (<c>MakeEventLogs</c>) is <c>Orake.EventLog</c>, "Player Inv Log" (<c>PlayerInvLog</c>, which also gated the market
/// log) is <c>Orake.PlayerLog</c> and <c>Orake.Market</c>, and "Respond Log" (a trace of the last routine that ran,
/// for finding freezes) is Debug-level logging of the game server.
/// </summary>
public sealed class LogSwitches
{
    public const string EventLogCategory = "Orake.EventLog";
    public const string PlayerLogCategory = "Orake.PlayerLog";
    public const string MarketLogCategory = "Orake.Market";
    public const string RespondLogCategory = "Orake.GameServer";

    public bool EventLogs { get; set; } = true;

    public bool InventoryLogs { get; set; } = true;

    public bool RespondLog { get; set; }
}
