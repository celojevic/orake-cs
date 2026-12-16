using Microsoft.Extensions.Logging;
using Orake.Common.Game;
using Orake.Common.Storage;
using Orake.GameServer.Networking;

namespace Orake.GameServer;

/// <summary>
/// The main server's part for a single Player.IO world: there is no network of game servers, so the online list is
/// this room's players, redeem codes are claimed from storage here, and relays to other servers have nowhere to go.
/// </summary>
public sealed class MainServerLink
{
    public const int MaxNetworkPlayers = 320;

    /// <summary>The one world is game server number 1.</summary>
    private const byte ServerNumber = 1;

    private const string CodeRedeemedMessage = "Code successfull";
    private const string CodeInvalidMessage = "Code is invalid";
    private const string CodeUnavailableMessage = "Codes are unavailable right now, please try again later";

    private readonly ClientSessions _sessions;
    private readonly IRedeemCodeStore _codes;
    private readonly ILogger<MainServerLink> _logger;

    public MainServerLink(ClientSessions sessions, IRedeemCodeStore codes, ILogger<MainServerLink> logger)
    {
        _sessions = sessions;
        _codes = codes;
        _logger = logger;
    }

    public NetworkPlayer[] Online { get; } = Enumerable.Range(0, MaxNetworkPlayers + 1).Select(_ => new NetworkPlayer()).ToArray();

    public short ServerIndex => ServerNumber;

    public bool IsConnected => true;

    public long LastPingMs => 0;

    public event Action<ClientSession, string>? PlayerMessageReceived;

    public event Action<ClientSession, int, int>? RedeemItemReceived;

    public void AddPlayerOnline(string login, string characterName)
    {
        var slot = Array.FindIndex(Online, 1, p => p.IsEmpty);
        if (slot < 0)
        {
            _logger.LogWarning("Online list is full; {Login} not registered", login);
            return;
        }

        Online[slot].Set(login, characterName, ServerNumber);
    }

    public void RemovePlayerOnline(string login)
    {
        for (var slot = 1; slot <= MaxNetworkPlayers; slot++)
        {
            if (string.Equals(Online[slot].LoginName, login, StringComparison.OrdinalIgnoreCase))
            {
                Online[slot].Clear();
            }
        }
    }

    /// <summary>The server number a login is online on, or 0.</summary>
    public int FindAccountServer(string login) =>
        Online.Skip(1).FirstOrDefault(p => string.Equals(p.LoginName.Trim(), login.Trim(), StringComparison.OrdinalIgnoreCase))?.ServerNum ?? 0;

    /// <summary>The server number a character is online on, or 0.</summary>
    public int FindCharacterServer(string characterName) =>
        Online.Skip(1).FirstOrDefault(p => string.Equals(p.CharacterName.Trim(), characterName.Trim(), StringComparison.OrdinalIgnoreCase))?.ServerNum ?? 0;

    // With a single world there is no other server to keep in step.
    public void SendPlayerData(Account account)
    {
    }

    public void SendBankTab(string login, int tab, Bank bank)
    {
    }

    public void SendGuild(int guildSlot, Guild guild)
    {
    }

    public void SendSecurityEntry(SecurityRelay entry)
    {
    }

    public void SendAddName(string name)
    {
    }

    /// <summary>VB6 sent codes to the main server to claim; here they are claimed from storage directly.</summary>
    public void SendRedeemCode(int playerIndex, string code) => _ = RedeemAsync(playerIndex, code);

    private async Task RedeemAsync(int playerIndex, string code)
    {
        RedeemCode? claimed;
        try
        {
            claimed = await _codes.TryClaimAsync(code);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Redeem code storage failed");
            Tell(playerIndex, CodeUnavailableMessage);
            return;
        }

        if (claimed is null)
        {
            Tell(playerIndex, CodeInvalidMessage);
            return;
        }

        _logger.LogInformation("Player {PlayerIndex} redeemed {Code} (item {Item} x{Value})", playerIndex, claimed.Code, claimed.ItemNum, claimed.ItemValue);
        if (_sessions[playerIndex] is { IsPlaying: true, CurrentCharacter: > 0 } session)
        {
            RedeemItemReceived?.Invoke(session, claimed.ItemNum, claimed.ItemValue);
        }

        Tell(playerIndex, CodeRedeemedMessage);
    }

    private void Tell(int playerIndex, string message)
    {
        if (_sessions[playerIndex] is { IsPlaying: true } session)
        {
            PlayerMessageReceived?.Invoke(session, message);
        }
    }
}
