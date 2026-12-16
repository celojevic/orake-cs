using System.Globalization;
using Orake.Common.Persistence;
using Orake.Common.Storage;

namespace Orake.Storage.LegacyFiles;

/// <summary><c>BossKillCounters/{npc}.ini</c>: a section per character with Count and Date.</summary>
public sealed class LegacyBossKillCounter : IBossKillCounter
{
    private readonly LegacyFileLayout _layout;
    private readonly SemaphoreSlim _lock = new(1, 1);

    public LegacyBossKillCounter(LegacyFileLayout layout)
    {
        _layout = layout;
    }

    public async Task<int> AddKillAsync(int npcNum, string characterName, CancellationToken cancellationToken = default)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            var path = _layout.Combine("BossKillCounters", $"{npcNum}.ini");
            var ini = await _layout.ReadIniAsync(path, cancellationToken);
            var count = VbConvert.ValInt(ini.Get(characterName, "Count")) + 1;
            ini.Set(characterName, "Count", " " + count.ToString(CultureInfo.InvariantCulture));
            ini.Set(characterName, "Date", DateTime.Now.ToString("dd/MMM/yyyy HH:mm:ss", CultureInfo.InvariantCulture));
            await _layout.WriteIniAsync(path, ini, cancellationToken);
            return count;
        }
        finally
        {
            _lock.Release();
        }
    }
}
