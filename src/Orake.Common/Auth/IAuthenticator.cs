using Orake.Common.Game;

namespace Orake.Common.Auth;

/// <summary>What a client presents when logging in or registering.</summary>
/// <param name="Login">The account name typed by the player.</param>
/// <param name="Password">The password typed by the player (or a token, for providers that use one).</param>
/// <param name="MacAddress">Client-reported MAC address (used for bans).</param>
/// <param name="HardwareId">Client-reported hard disk id (used for bans).</param>
/// <param name="RemoteIp">The connection's IP address.</param>
public sealed class Credentials(string login, string password, string macAddress, string hardwareId, string remoteIp)
{
    public string Login { get; } = login;
    public string Password { get; } = password;
    public string MacAddress { get; } = macAddress;
    public string HardwareId { get; } = hardwareId;
    public string RemoteIp { get; } = remoteIp;
}

public enum AuthStatus
{
    Success,
    /// <summary>Unknown login or wrong password (reported to the player the same way, on purpose).</summary>
    InvalidCredentials,
    /// <summary>Registration only: the login is taken.</summary>
    LoginTaken,
    /// <summary>The provider could not be reached or failed.</summary>
    Unavailable,
}

public sealed class AuthResult(AuthStatus status, string? detail = null)
{
    public static AuthResult Ok => new(AuthStatus.Success);

    public AuthStatus Status { get; } = status;

    public string? Detail { get; } = detail;

    public bool Succeeded => Status == AuthStatus.Success;
}

/// <summary>
/// Verifies who a player is. The game server owns the account <i>data</i> (characters, items) through
/// <c>IAccountStore</c>; the authenticator only owns <i>credentials</i>, so it can be swapped (e.g. for PlayFab)
/// without touching game logic. Choose the implementation in configuration.
/// <para>
/// A provider that checks the same login/password the existing client sends works with the unchanged VB6 client.
/// A provider that needs a token (e.g. a PlayFab session ticket) needs a client update to send it in the password field.
/// </para>
/// </summary>
public interface IAuthenticator
{
    /// <summary>Checks credentials for an existing account.</summary>
    Task<AuthResult> AuthenticateAsync(Credentials credentials, CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates credentials for a new account. <paramref name="newAccount"/> is the record the game is about to
    /// save; providers that keep the password with the account (the legacy files) fill it in, others leave it blank.
    /// </summary>
    Task<AuthResult> RegisterAsync(Credentials credentials, string email, Account newAccount, CancellationToken cancellationToken = default);

    /// <summary>Changes a password, when the provider supports it.</summary>
    Task<AuthResult> ChangePasswordAsync(Account account, string oldPassword, string newPassword, CancellationToken cancellationToken = default);
}
