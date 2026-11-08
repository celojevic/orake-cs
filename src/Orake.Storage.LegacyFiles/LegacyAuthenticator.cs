using Orake.Common.Auth;
using Orake.Common.Game;
using Orake.Common.Storage;
using Orake.Common.Text;

namespace Orake.Storage.LegacyFiles;

/// <summary>
/// The VB6 behaviour: the password is stored in plain text in the account file and compared after trimming.
/// Kept for compatibility with existing account files; a new deployment should use a provider that hashes.
/// </summary>
public sealed class LegacyAuthenticator : IAuthenticator
{
    private readonly IAccountStore _accounts;

    public LegacyAuthenticator(IAccountStore accounts)
    {
        _accounts = accounts;
    }

    public async Task<AuthResult> AuthenticateAsync(Credentials credentials, CancellationToken cancellationToken = default)
    {
        var account = await _accounts.LoadAsync(credentials.Login, cancellationToken);
        if (account is null)
        {
            return new AuthResult(AuthStatus.InvalidCredentials);
        }

        return VbString.Trim(credentials.Password) == VbString.Trim(account.Password)
            ? AuthResult.Ok
            : new AuthResult(AuthStatus.InvalidCredentials);
    }

    public async Task<AuthResult> RegisterAsync(Credentials credentials, string email, Account newAccount, CancellationToken cancellationToken = default)
    {
        if (await _accounts.ExistsAsync(credentials.Login, cancellationToken))
        {
            return new AuthResult(AuthStatus.LoginTaken);
        }

        newAccount.Password = VbString.ToFixed(credentials.Password, GameConstants.NameLength);
        return AuthResult.Ok;
    }

    public Task<AuthResult> ChangePasswordAsync(Account account, string oldPassword, string newPassword, CancellationToken cancellationToken = default)
    {
        if (VbString.Trim(oldPassword) != VbString.Trim(account.Password))
        {
            return Task.FromResult(new AuthResult(AuthStatus.InvalidCredentials));
        }

        account.Password = VbString.ToFixed(newPassword, GameConstants.NameLength);
        return Task.FromResult(AuthResult.Ok);
    }
}
