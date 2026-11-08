using System.Globalization;
using System.Text;
using Orake.Common.Persistence;
using Orake.Common.Storage;

namespace Orake.Storage.LegacyFiles;

/// <summary>
/// <c>highscores.txt</c>: the VB6 <c>tblHighscores</c> table as tab-separated text with a header row ("Character
/// Name", "Combat Level", one column per stat, "Total Stats").
/// <para>
/// VB6 kept this table in an Access database (<c>highscores.mdb</c>, through Jet OLEDB at a hard-coded path), which
/// .NET can't open portably. To carry old scores over, export <c>tblHighscores</c> from Access as tab-separated
/// text with field names in the first row and save it as <c>highscores.txt</c> in the data folder.
/// </para>
/// </summary>
public sealed class LegacyHighscoreStore : IHighscoreStore
{
    private const string NameColumn = "Character Name";

    private readonly LegacyFileLayout _layout;
    private readonly SemaphoreSlim _lock = new(1, 1);

    public LegacyHighscoreStore(LegacyFileLayout layout)
    {
        _layout = layout;
    }

    private string FilePath => _layout.Combine("highscores.txt");

    public async Task SaveAsync(HighscoreEntry entry, CancellationToken cancellationToken = default)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            var (columns, rows) = await LoadAsync(cancellationToken);
            foreach (var column in entry.Values.Keys)
            {
                if (!columns.Contains(column, StringComparer.OrdinalIgnoreCase))
                {
                    columns.Add(column);
                }
            }

            // Like the VB6 query, the old row of this character is deleted and a new one added at the end.
            rows.RemoveAll(r => string.Equals(r.GetValueOrDefault(NameColumn), entry.CharacterName, StringComparison.OrdinalIgnoreCase));
            var row = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [NameColumn] = entry.CharacterName };
            foreach (var (column, value) in entry.Values)
            {
                row[column] = value.ToString(CultureInfo.InvariantCulture);
            }

            rows.Add(row);

            var text = new StringBuilder();
            text.Append(string.Join('\t', columns)).Append("\r\n");
            foreach (var r in rows)
            {
                text.Append(string.Join('\t', columns.Select(c => Clean(r.GetValueOrDefault(c) ?? string.Empty)))).Append("\r\n");
            }

            await LegacyFileLayout.WriteAtomicAsync(FilePath, Encoding.Latin1.GetBytes(text.ToString()), cancellationToken);
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task<IReadOnlyList<(string Name, int Value)>?> TopAsync(string column, int count, CancellationToken cancellationToken = default)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            var (columns, rows) = await LoadAsync(cancellationToken);
            if (string.Equals(column, NameColumn, StringComparison.OrdinalIgnoreCase) || !columns.Contains(column, StringComparer.OrdinalIgnoreCase))
            {
                return null;
            }

            return rows
                .Select(r => (Name: r.GetValueOrDefault(NameColumn) ?? string.Empty, Value: VbConvert.ValInt(r.GetValueOrDefault(column))))
                .OrderByDescending(r => r.Value)
                .Take(count)
                .ToList();
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task<(List<string> Columns, List<Dictionary<string, string>> Rows)> LoadAsync(CancellationToken cancellationToken)
    {
        var columns = new List<string> { NameColumn };
        var rows = new List<Dictionary<string, string>>();
        if (!File.Exists(FilePath))
        {
            return (columns, rows);
        }

        var lines = (await File.ReadAllTextAsync(FilePath, Encoding.Latin1, cancellationToken))
            .Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length == 0)
        {
            return (columns, rows);
        }

        columns = lines[0].Split('\t').Select(c => c.Trim().Trim('"')).ToList();
        foreach (var line in lines.Skip(1))
        {
            var cells = line.Split('\t');
            var row = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < columns.Count && i < cells.Length; i++)
            {
                row[columns[i]] = cells[i].Trim().Trim('"');
            }

            rows.Add(row);
        }

        return (columns, rows);
    }

    private static string Clean(string value) => value.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
}

/// <summary>
/// VB6 AddLogBug / AddLogSuggestion: <c>Bugs\{name}.ini</c> and <c>Suggestions\{name}.ini</c> next to the data
/// folder, with the report's subject as the section and the time as the key.
/// </summary>
public sealed class LegacyPlayerReportStore : IPlayerReportStore
{
    private readonly LegacyFileLayout _layout;
    private readonly SemaphoreSlim _lock = new(1, 1);

    public LegacyPlayerReportStore(LegacyFileLayout layout)
    {
        _layout = layout;
    }

    public async Task AddAsync(string characterName, bool suggestion, string subject, string text, DateTime time, CancellationToken cancellationToken = default)
    {
        var serverFolder = Path.GetDirectoryName(_layout.DataDirectory) ?? _layout.DataDirectory;
        var path = Path.Combine(serverFolder, suggestion ? "Suggestions" : "Bugs", LegacyFileLayout.SafeName(characterName) + ".ini");
        var key = time.ToString("M/d/yyyy h:mm:ss tt", CultureInfo.InvariantCulture);
        await _lock.WaitAsync(cancellationToken);
        try
        {
            IniFile.Write(path, subject, key, text.Replace('\r', ' ').Replace('\n', ' '));
        }
        finally
        {
            _lock.Release();
        }
    }
}
