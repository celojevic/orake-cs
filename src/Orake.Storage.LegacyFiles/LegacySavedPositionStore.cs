using System.Globalization;
using Orake.Common.Storage;

namespace Orake.Storage.LegacyFiles;

/// <summary><c>playerPositions.ini</c>: a section per character with PlayerMap, PlayerX and PlayerY.</summary>
public sealed class LegacySavedPositionStore : ISavedPositionStore
{
    private readonly LegacyFileLayout _layout;
    private readonly SemaphoreSlim _lock = new(1, 1);

    public LegacySavedPositionStore(LegacyFileLayout layout)
    {
        _layout = layout;
    }

    private string Path => _layout.Combine("playerPositions.ini");

    public async Task SaveAsync(string characterName, int map, int x, int y, CancellationToken cancellationToken = default)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            var ini = await _layout.ReadIniAsync(Path, cancellationToken);
            ini.Set(characterName, "PlayerMap", map.ToString(CultureInfo.InvariantCulture));
            ini.Set(characterName, "PlayerX", x.ToString(CultureInfo.InvariantCulture));
            ini.Set(characterName, "PlayerY", y.ToString(CultureInfo.InvariantCulture));
            await _layout.WriteIniAsync(Path, ini, cancellationToken);
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task<(int Map, int X, int Y)?> TakeAsync(string characterName, CancellationToken cancellationToken = default)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            var ini = await _layout.ReadIniAsync(Path, cancellationToken);
            var map = ini.Get(characterName, "PlayerMap");
            var x = ini.Get(characterName, "PlayerX");
            var y = ini.Get(characterName, "PlayerY");
            ini.Set(characterName, "PlayerMap", string.Empty);
            ini.Set(characterName, "PlayerX", string.Empty);
            ini.Set(characterName, "PlayerY", string.Empty);
            await _layout.WriteIniAsync(Path, ini, cancellationToken);
            return int.TryParse(map, NumberStyles.Integer, CultureInfo.InvariantCulture, out var m)
                && int.TryParse(x, NumberStyles.Integer, CultureInfo.InvariantCulture, out var px)
                && int.TryParse(y, NumberStyles.Integer, CultureInfo.InvariantCulture, out var py)
                ? (m, px, py)
                : null;
        }
        finally
        {
            _lock.Release();
        }
    }
}
