using System.Text;
using Orake.Common.Game;
using Orake.GameServer.Features;
using Orake.GameServer.Networking;

namespace Orake.GameServer.World;

/// <summary>
/// The anti-bot challenge (VB6 <c>WarnPlayerBot</c>): the player is shown a short code and their map chat is
/// swallowed until they type it. VB6 had no caller for it; <see cref="WarnBot"/> is there for admin tools.
/// </summary>
public sealed class WarnBotService : IGameTicker
{
    private const int CodeLength = 9;
    private const int TimeoutSeconds = 60;

    private readonly ClientSessions _sessions;
    private readonly GamePackets _packets;
    private long _nextSecond;

    public WarnBotService(ClientSessions sessions, GamePackets packets, ChatFeature chat)
    {
        _sessions = sessions;
        _packets = packets;
        chat.SayIntercept = Intercept;
    }

    /// <summary>Sends the challenge to a player.</summary>
    public void WarnBot(ClientSession session)
    {
        if (!session.IsPlaying)
        {
            return;
        }

        // VB6 overwrote the code on each of its 9 rounds, so the code was one character; it is now all 9.
        var code = new StringBuilder();
        for (var i = 0; i < CodeLength; i++)
        {
            if (VbRandom.RandomRounded(0, 1) == 0)
            {
                code.Append((char)('A' + Math.Clamp(VbRandom.RandomRounded(1, 25), 1, 25) - 1));
            }
            else
            {
                code.Append(Math.Clamp(VbRandom.RandomRounded(0, 9), 0, 9));
            }
        }

        session.WarnBotMessage = code.ToString();
        session.WarnBotTimer = 0;
        session.GotWarnBot = true;
        _packets.PlayerMsg(session, $"[System] You have received a bot warning. Please enter '{session.WarnBotMessage.ToLowerInvariant()}'.", ChatColor.White);
    }

    /// <summary>VB6 BuffTimer: counts the seconds since the challenge. Kept: nothing happens when time runs out.</summary>
    public void Tick(long now)
    {
        if (now < _nextSecond)
        {
            return;
        }

        _nextSecond = now + 1000;
        foreach (var session in _sessions.Playing)
        {
            if (session.GotWarnBot && session.WarnBotTimer <= TimeoutSeconds)
            {
                session.WarnBotTimer++;
            }
        }
    }

    private bool Intercept(ClientSession session, string message)
    {
        if (!session.GotWarnBot)
        {
            return false;
        }

        if (!string.Equals(message.Trim(), session.WarnBotMessage.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            _packets.PlayerMsg(session, $"[System] Incorrect code. Please enter '{session.WarnBotMessage.Trim().ToLowerInvariant()}'.", ChatColor.White);
        }
        else
        {
            session.GotWarnBot = false;
            session.WarnBotTimer = 0;
            session.WarnBotMessage = string.Empty;
        }

        return true;
    }
}
