using Orake.Common.Storage;
using Orake.Common.Text;

namespace Orake.Storage.LegacyFiles;

/// <summary><c>blockip.txt</c> in the data folder: one address per line, compared trimmed and case-insensitively.</summary>
public sealed class LegacyBlockedIpList : IBlockedIpList
{
    private readonly LegacyFileLayout _layout;
    private readonly string _path;
    private readonly SemaphoreSlim _lock = new(1, 1);

    public LegacyBlockedIpList(LegacyFileLayout layout)
    {
        _layout = layout;
        _path = layout.Combine("blockip.txt");
    }

    public async Task<bool> IsBlockedAsync(string ip, CancellationToken cancellationToken = default)
    {
        var wanted = ip.Trim();
        return (await ListAsync(cancellationToken)).Any(entry => string.Equals(entry, wanted, StringComparison.OrdinalIgnoreCase));
    }

    public async Task AddAsync(string ip, CancellationToken cancellationToken = default)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            await _layout.AppendTextAsync(_path, ip + "\r\n", cancellationToken);
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task RemoveAsync(string ip, CancellationToken cancellationToken = default)
    {
        var unwanted = ip.Trim();
        await _lock.WaitAsync(cancellationToken);
        try
        {
            var remaining = (await ReadAsync(cancellationToken))
                .Where(entry => !string.Equals(entry, unwanted, StringComparison.OrdinalIgnoreCase))
                .Select(entry => entry + "\r\n");
            await _layout.WriteTextAsync(_path, string.Concat(remaining), cancellationToken);
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task<IReadOnlyList<string>> ListAsync(CancellationToken cancellationToken = default)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            return await ReadAsync(cancellationToken);
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>VB6 read the file with <c>Input #</c>, which splits on commas and strips quotes.</summary>
    private async Task<List<string>> ReadAsync(CancellationToken cancellationToken)
    {
        var text = await _layout.ReadTextAsync(_path, cancellationToken);
        return text.Split('\n')
            .SelectMany(line => line.TrimEnd('\r').Split(','))
            .Select(field => field.Trim().Trim('"').Trim())
            .Where(field => field.Length > 0)
            .ToList();
    }
}
