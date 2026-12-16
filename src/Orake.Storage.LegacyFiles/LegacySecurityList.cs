using Orake.Common.Persistence;
using Orake.Common.Storage;

namespace Orake.Storage.LegacyFiles;

/// <summary><c>Security/Security.ini</c>, cached in memory and written through on every change.</summary>
public sealed class LegacySecurityList : ISecurityList
{
    private readonly LegacyFileLayout _layout;
    private readonly string _path;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private IniFile? _ini;

    public LegacySecurityList(LegacyFileLayout layout)
    {
        _layout = layout;
        _path = layout.Combine("Security", "Security.ini");
    }

    public async Task<string> GetAsync(SecurityListKind kind, string key, CancellationToken cancellationToken = default)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            return (await LoadAsync(cancellationToken)).Get(SectionName(kind), key);
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task SetAsync(SecurityListKind kind, string key, string value, CancellationToken cancellationToken = default)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            var ini = await LoadAsync(cancellationToken);
            ini.Set(SectionName(kind), key, value);
            await _layout.WriteIniAsync(_path, ini, cancellationToken);
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task<IniFile> LoadAsync(CancellationToken cancellationToken) => _ini ??= await _layout.ReadIniAsync(_path, cancellationToken);

    private static string SectionName(SecurityListKind kind) => kind switch
    {
        SecurityListKind.BadProgram => "BADPROG",
        SecurityListKind.Ip => "IP",
        SecurityListKind.Mac => "MAC",
        SecurityListKind.HardDisk => "HD",
        SecurityListKind.AccountLock => "AC LOCK",
        SecurityListKind.Captcha => "CAPTCHAS",
        SecurityListKind.Warn => "WARN",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };
}
