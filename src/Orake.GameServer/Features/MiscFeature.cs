using Microsoft.Extensions.Logging;
using Orake.Common.Auth;
using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Protocol;
using Orake.Common.Storage;
using Orake.Common.Text;
using Orake.GameServer.Content;
using Orake.GameServer.Networking;
using Orake.GameServer.World;

namespace Orake.GameServer.Features;

/// <summary>
/// Smaller player requests (VB6 HandleChangePass, HandleChangeEmail, HandleBugReport, HandleGetMapName,
/// HandleGetHighscore, HandleRequestPlayerData and the content requests) and slide tiles. Requests VB6 left empty
/// (PlayerInfoRequest, GetStats, RequestTarget, SendTargetRequest) are accepted and ignored.
/// </summary>
public sealed class MiscFeature : IGameFeature
{
    private readonly ClientSessions _sessions;
    private readonly GameContent _content;
    private readonly GamePackets _packets;
    private readonly PlayerPersistence _persistence;
    private readonly IAuthenticator _auth;
    private readonly IPlayerReportStore _reports;
    private readonly HighscoreService _highscores;
    private readonly ILogger<MiscFeature> _logger;

    public MiscFeature(
        ClientSessions sessions,
        GameContent content,
        GamePackets packets,
        PlayerPersistence persistence,
        IAuthenticator auth,
        IPlayerReportStore reports,
        HighscoreService highscores,
        AutoSaveService autoSave,
        WorldFeature world,
        ILogger<MiscFeature> logger)
    {
        _ = autoSave;
        _sessions = sessions;
        _content = content;
        _packets = packets;
        _persistence = persistence;
        _auth = auth;
        _reports = reports;
        _highscores = highscores;
        _logger = logger;

        // VB6 TILE_TYPE_SLIDE: pushes the player towards Data1 (0-3), or onwards in the walking direction.
        world.TileHandlers[TileType.Slide] = (session, tile, dir) =>
        {
            var push = tile.Data1 <= 3 ? tile.Data1 : (int)dir;
            if (push is >= (int)Direction.Up and <= (int)Direction.Right)
            {
                world.ForceMove(session, (Direction)push);
            }

            return true;
        };
    }

    public void Register(ClientPacketRouter router)
    {
        router.Register(ClientPacket.RequestPlayerData, (session, _) =>
        {
            if (session.IsPlaying)
            {
                _sessions.SendToMap(session.Map, _packets.PlayerData(session));
            }
        });
        router.Register(ClientPacket.RequestItems, (session, _) => _packets.ItemDefinitions(session, forced: true));
        router.Register(ClientPacket.RequestNPCS, (session, _) => _packets.NpcDefinitions(session, forced: true));
        router.Register(ClientPacket.RequestResources, (session, _) => _packets.ResourceDefinitions(session, forced: true));
        router.Register(ClientPacket.RequestAnimations, (session, _) => _packets.AnimationDefinitions(session, forced: true));
        router.Register(ClientPacket.ChangePass, HandleChangePassAsync);
        router.Register(ClientPacket.ChangeEmail, HandleChangeEmailAsync);
        router.Register(ClientPacket.BugReport, HandleBugReport);
        router.Register(ClientPacket.GetMapName, HandleGetMapName);
        router.Register(ClientPacket.GetHighscore, HandleGetHighscoreAsync);

        foreach (var empty in new[] { ClientPacket.PlayerInfoRequest, ClientPacket.GetStats, ClientPacket.RequestTarget, ClientPacket.SendTargetRequest })
        {
            router.Register(empty, (_, _) => { });
        }
    }

    /// <summary>
    /// VB6 <c>HandleChangePass</c>, through the authenticator. (VB6 compared the old password ignoring case; the
    /// authenticator compares it like a login does.)
    /// </summary>
    private async Task HandleChangePassAsync(ClientSession session, PacketReader reader)
    {
        var newPassword = reader.ReadString();
        var oldPassword = reader.ReadString();
        if (reader.HasFailed || !session.IsPlaying)
        {
            return;
        }

        var newLength = VbString.TrimToNull(newPassword).Length;
        var oldLength = VbString.TrimToNull(oldPassword).Length;
        if (newLength < 3 || oldLength < 3 || newLength > GameConstants.NameLength || oldLength > GameConstants.NameLength)
        {
            _packets.PlayerMsg(session, "Your account name must be between 3 and 12 characters long. Your password must be between 3 and 20 characters long.", ChatColor.Red);
            return;
        }

        AuthResult result;
        try
        {
            result = await _auth.ChangePasswordAsync(session.Account!, oldPassword, VbString.Trim(newPassword));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Changing the password of {Login} failed", session.Login);
            result = new AuthResult(AuthStatus.Unavailable);
        }

        if (!_sessions.IsCurrent(session))
        {
            return;
        }

        if (result.Succeeded)
        {
            _packets.PlayerMsg(session, "You have successfully changed your password.", ChatColor.Yellow);
            _persistence.SaveAccount(session);
        }
        else
        {
            _packets.PlayerMsg(session, "Invalid password.", ChatColor.Red);
        }
    }

    /// <summary>VB6 <c>HandleChangeEmail</c>: needs the account password.</summary>
    private async Task HandleChangeEmailAsync(ClientSession session, PacketReader reader)
    {
        var email = reader.ReadString();
        var password = reader.ReadString();
        if (reader.HasFailed || !session.IsPlaying)
        {
            return;
        }

        var length = VbString.TrimToNull(email).Length;
        if (length is < 3 or > 254)
        {
            _packets.PlayerMsg(session, "Your email must be between 3 and 254 characters long.", ChatColor.Red);
            return;
        }

        AuthResult result;
        try
        {
            result = await _auth.AuthenticateAsync(new Credentials(session.Login, password, string.Empty, string.Empty, session.Connection.RemoteIp));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Checking the password of {Login} failed", session.Login);
            result = new AuthResult(AuthStatus.Unavailable);
        }

        if (!_sessions.IsCurrent(session) || session.Account is not { } account)
        {
            return;
        }

        if (result.Succeeded)
        {
            account.EmailAddress = VbString.ToFixed(email, GameConstants.EmailLength);
            _packets.PlayerMsg(session, "You have changed your email to: " + email, ChatColor.Yellow);
            _persistence.SaveAccount(session);
        }
        else
        {
            _packets.PlayerMsg(session, "Invalid email.", ChatColor.Red);
        }
    }

    /// <summary>VB6 <c>HandleBugReport</c>: the report goes to the character's bug or suggestion file.</summary>
    private void HandleBugReport(ClientSession session, PacketReader reader)
    {
        var report = reader.ReadString();
        var isSuggestion = reader.ReadByte() != 0;
        var subject = reader.ReadString();
        if (reader.HasFailed || report.Length == 0 || session.Character is null)
        {
            return;
        }

        _packets.PlayerMsg(session, "Thank you for sending this report.", ChatColor.BrightCyan);
        _ = SaveReportAsync(session.Name, isSuggestion, subject, report);
    }

    private async Task SaveReportAsync(string name, bool isSuggestion, string subject, string report)
    {
        try
        {
            await _reports.AddAsync(name, isSuggestion, subject, report, DateTime.Now);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to save the report of {Name}", name);
        }
    }

    private void HandleGetMapName(ClientSession session, PacketReader reader)
    {
        var map = reader.ReadInt32();
        if (reader.HasFailed || !session.IsPlaying || map <= 0 || map > GameConstants.MaxMaps || map >= _content.Maps.Length)
        {
            return;
        }

        var name = VbString.Trim(_content.Maps[map].Name);
        var p = ClientSessions.Packet(ServerPacket.MapName, name.Length + 8);
        p.WriteString(name);
        ClientSessions.SendTo(session, p);
    }

    private async Task HandleGetHighscoreAsync(ClientSession session, PacketReader reader)
    {
        var column = reader.ReadString();
        if (reader.HasFailed || !session.IsPlaying)
        {
            return;
        }

        await _highscores.SendTopAsync(session, column);
    }
}
