namespace Orake.GameServer.Networking;

/// <summary>Per-player state of the admin commands (VB6 <c>tempplayer</c> warn bot fields).</summary>
public sealed partial class ClientSession
{
    /// <summary>The player must type <see cref="WarnBotMessage"/> in map chat before chatting again.</summary>
    public bool GotWarnBot;
    public string WarnBotMessage = string.Empty;
    /// <summary>Seconds since the anti-bot challenge was sent (counts up to 61).</summary>
    public int WarnBotTimer;
}
