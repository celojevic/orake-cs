using Orake.Common.Game;
using Orake.Common.Persistence;
using Orake.Common.Storage;
using Orake.Common.Text;

namespace Orake.Storage.LegacyFiles;

/// <summary><c>accounts/mutelist.txt</c>, one name per line (VB6 <c>Input #</c> semantics, case-insensitive).</summary>
public sealed class LegacyMuteList : IMuteList
{
    private readonly LegacyFileLayout _layout;
    private readonly string _path;
    private readonly SemaphoreSlim _lock = new(1, 1);

    public LegacyMuteList(LegacyFileLayout layout)
    {
        _layout = layout;
        _path = layout.Combine("accounts", "mutelist.txt");
    }

    public async Task<bool> IsMutedAsync(string characterName, CancellationToken cancellationToken = default)
    {
        var wanted = characterName.Trim();
        return (await ReadAsync(cancellationToken)).Any(n => string.Equals(n, wanted, StringComparison.OrdinalIgnoreCase));
    }

    public async Task AddAsync(string characterName, CancellationToken cancellationToken = default)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            await _layout.AppendTextAsync(_path, characterName + "\r\n", cancellationToken);
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task RemoveAsync(string characterName, CancellationToken cancellationToken = default)
    {
        var unwanted = characterName.Trim();
        await _lock.WaitAsync(cancellationToken);
        try
        {
            var remaining = (await ReadAsync(cancellationToken))
                .Where(n => !string.Equals(n, unwanted, StringComparison.OrdinalIgnoreCase))
                .Select(n => n + "\r\n");
            await _layout.WriteTextAsync(_path, string.Concat(remaining), cancellationToken);
        }
        finally
        {
            _lock.Release();
        }
    }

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

/// <summary><c>market_data.dat</c>: the whole market as one VB6 record. Saves are written one at a time, in order.</summary>
public sealed class LegacyMarketStore : IMarketStore
{
    private readonly ILegacyFileSystem _files;
    private readonly string _path;
    private readonly SemaphoreSlim _lock = new(1, 1);

    public LegacyMarketStore(LegacyFileLayout layout)
    {
        _files = layout.Files;
        _path = layout.Combine("market_data.dat");
    }

    public async Task<GameMarket> LoadAsync(CancellationToken cancellationToken = default) =>
        _files.Exists(_path)
            ? Vb6Binary.Read<GameMarket>(await _files.ReadAllBytesAsync(_path, cancellationToken))
            : new GameMarket();

    public async Task SaveAsync(GameMarket market, CancellationToken cancellationToken = default)
    {
        var data = Vb6Binary.Write(market);
        await _lock.WaitAsync(cancellationToken);
        try
        {
            await _files.WriteAllBytesAsync(_path, data, cancellationToken);
        }
        finally
        {
            _lock.Release();
        }
    }
}
