using Microsoft.Extensions.Logging;
using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Protocol;
using Orake.Common.Storage;
using Orake.Common.Text;
using Orake.GameServer.Networking;
using Orake.GameServer.World;

namespace Orake.GameServer.Features;

/// <summary>Map chat, global chat and private messages (VB6 HandleSayMsg, HandleBroadcastMsg, HandlePlayerMsg).</summary>
public sealed class ChatFeature : IGameFeature
{
    private const string KickMessage = "You have lost connection to the server!";

    private readonly ClientSessions _sessions;
    private readonly ClientListener _clients;
    private readonly GamePackets _packets;
    private readonly IMuteList _mutes;
    private readonly ILogger _chatLog;

    public ChatFeature(ClientSessions sessions, ClientListener clients, GamePackets packets, IMuteList mutes, ILoggerFactory loggers)
    {
        _sessions = sessions;
        _clients = clients;
        _packets = packets;
        _mutes = mutes;
        _chatLog = loggers.CreateLogger("Orake.Chat");
    }

    public void Register(ClientPacketRouter router)
    {
        router.Register(ClientPacket.SayMsg, HandleSayAsync);
        router.Register(ClientPacket.BroadcastMsg, HandleGlobalAsync);
        router.Register(ClientPacket.PlayerMsg, HandleTell);
        router.Register(ClientPacket.EmoteMsg, (_, _) => { }); // disabled in VB6 too
    }

    /// <summary>
    /// Map chat keeps printable ASCII and two extended ranges. (VB6 meant to strip everything else but its
    /// <c>Mid$(Msg, i, 1) = ""</c> replaced nothing, so the filter never worked.)
    /// </summary>
    public static string FilterMapChat(string message) =>
        new(message.Where(c => c is (>= ' ' and <= '~') or (>= (char)128 and <= (char)168) or (>= (char)224 and <= (char)253)).ToArray());

    private static bool IsPrintableAscii(string message) => message.All(c => c is >= ' ' and <= '~');

    /// <summary>VB6 limits chat to 4 messages per 5 seconds and disconnects anyone faster.</summary>
    private bool IsSpamming(ClientSession session)
    {
        if (session.ChatTimer < GameLoop.Now)
        {
            session.ChatTimer = GameLoop.Now + 5000;
            session.ChatCount = 0;
        }

        if (session.ChatCount > 3)
        {
            _clients.AlertMsg(session, KickMessage);
            return true;
        }

        return false;
    }

    private async Task<bool> IsMutedAsync(ClientSession session)
    {
        if (!await _mutes.IsMutedAsync(session.Name))
        {
            return false;
        }

        if (_sessions.IsCurrent(session))
        {
            _packets.PlayerMsg(session, "You are muted.", ChatColor.Red);
        }

        return true;
    }

    private async Task HandleSayAsync(ClientSession session, PacketReader reader)
    {
        var message = reader.ReadString();
        if (!session.IsPlaying || await IsMutedAsync(session) || !_sessions.IsCurrent(session) || IsSpamming(session))
        {
            return;
        }

        if (SayIntercept?.Invoke(session, message) == true)
        {
            return;
        }

        message = FilterMapChat(message);
        var bubble = session.Access < (byte)AccessLevel.Mapper && session.Account!.IsMember == 1 ? ChatColor.Blue : ChatColor.White;
        _packets.SayMsg(session, message, global: false);
        _packets.ChatBubble(session.Map, session.Slot, TargetType.Player, message, bubble);
        session.ChatCount++;
    }

    private async Task HandleGlobalAsync(ClientSession session, PacketReader reader)
    {
        var message = reader.ReadString();
        if (!session.IsPlaying || await IsMutedAsync(session) || !_sessions.IsCurrent(session) || IsSpamming(session))
        {
            return;
        }

        if (!IsPrintableAscii(message))
        {
            return;
        }

        _chatLog.LogInformation("[Global]{Name}: {Message}", session.Name, message);
        if (session.Character!.Level < 5)
        {
            _packets.PlayerMsg(session, "You must be level 5 or above to chat in the Global channel. Press 'F2' to chat in the Map channel.", ChatColor.BrightRed);
            return;
        }

        _packets.SayMsg(session, message, global: true);
        session.ChatCount++;
    }

    private void HandleTell(ClientSession session, PacketReader reader)
    {
        var targetName = reader.ReadString();
        var message = reader.ReadString();
        if (!session.IsPlaying || !IsPrintableAscii(message))
        {
            return;
        }

        var target = _sessions.FindPlayer(targetName);
        if (target == session)
        {
            _packets.BattleMsg(session, "Cannot message yourself.", ChatColor.BrightRed);
            return;
        }

        if (target is null)
        {
            _packets.BattleMsg(session, "Player is not online.", ChatColor.White);
            return;
        }

        var blocked = target.Account!.BlockedPlayers.Skip(1).Any(b => string.Equals(VbString.Trim(b), session.Name, StringComparison.OrdinalIgnoreCase));
        if (blocked)
        {
            return;
        }

        // VB6 picks COLOR_MEMBER for members and COLOR_TELL otherwise; both are BrightGreen.
        const ChatColor color = ChatColor.BrightGreen;
        _packets.PlayerMsg(target, $"From {session.Name}: {message}", color);
        _packets.PlayerMsg(session, $"To {target.Name}: {message}", color);
        _chatLog.LogInformation("{From}>{To}: {Message}", session.Name, target.Name, message);
    }

    /// <summary>Sees map chat before it is sent and returns true to swallow it (owned by the anti-bot challenge).</summary>
    public Func<ClientSession, string, bool>? SayIntercept { get; set; }
}
