using Orake.Common.Storage;
using Orake.Common.Text;

namespace Orake.Storage.LegacyFiles;

/// <summary><c>banlist.txt</c>: pairs of fields (IP, banned by) read with VB6 <c>Input #</c> semantics.</summary>
public sealed class LegacyBanList : IBanList
{
    private readonly string _path;

    public LegacyBanList(LegacyFileLayout layout)
    {
        _path = layout.Combine("banlist.txt");
    }

    public async Task<IReadOnlyList<BanListEntry>> ReadAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(_path))
        {
            return [];
        }

        var text = await File.ReadAllTextAsync(_path, VbString.Ansi, cancellationToken);
        var fields = text.Split('\n')
            .Where(line => line.TrimEnd('\r').Length > 0)
            .SelectMany(line => line.TrimEnd('\r').Split(','))
            .Select(field => field.Trim().Trim('"'))
            .ToList();

        // VB6 reads two fields per entry; a missing last field reads as empty.
        var entries = new List<BanListEntry>();
        for (var i = 0; i < fields.Count; i += 2)
        {
            entries.Add(new BanListEntry(fields[i], i + 1 < fields.Count ? fields[i + 1] : string.Empty));
        }

        return entries;
    }

    public Task DestroyAsync(CancellationToken cancellationToken = default)
    {
        File.Delete(_path);
        return Task.CompletedTask;
    }
}
