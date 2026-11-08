namespace Orake.Common.Storage;

/// <summary>The kinds of entries in the security list (VB6 Security.ini sections).</summary>
public enum SecurityListKind
{
    BadProgram,
    Ip,
    Mac,
    HardDisk,
    AccountLock,
    Captcha,
    Warn,
}

/// <summary>
/// Bans, locks and flags keyed by IP, MAC, hard disk id, login or character name. Values are short codes
/// ("1" = banned/locked). Shared between servers via the main server relay.
/// </summary>
public interface ISecurityList
{
    /// <summary>Returns an empty string if there is no entry.</summary>
    Task<string> GetAsync(SecurityListKind kind, string key, CancellationToken cancellationToken = default);

    Task SetAsync(SecurityListKind kind, string key, string value, CancellationToken cancellationToken = default);
}
