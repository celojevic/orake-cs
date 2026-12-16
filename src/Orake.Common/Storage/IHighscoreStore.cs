namespace Orake.Common.Storage;

/// <summary>
/// One character's row in the highscore table (VB6 <c>tblHighscores</c>): the character name and a value per
/// column, keyed by the VB6 column names ("Combat Level", "Attack" ... "Slayer", "Total Stats").
/// </summary>
public sealed class HighscoreEntry(string characterName, IReadOnlyDictionary<string, int> values)
{
    public string CharacterName { get; } = characterName;

    public IReadOnlyDictionary<string, int> Values { get; } = values;
}

/// <summary>The highscore table (VB6 SaveHighscore / LoadHighscore).</summary>
public interface IHighscoreStore
{
    /// <summary>Replaces the character's row.</summary>
    Task SaveAsync(HighscoreEntry entry, CancellationToken cancellationToken = default);

    /// <summary>
    /// The best <paramref name="count"/> rows by a column (case-insensitive), highest first, as (name, value). Null
    /// if there is no such column.
    /// </summary>
    Task<IReadOnlyList<(string Name, int Value)>?> TopAsync(string column, int count, CancellationToken cancellationToken = default);
}

/// <summary>Bug reports and suggestions sent from the client (VB6 AddLogBug / AddLogSuggestion).</summary>
public interface IPlayerReportStore
{
    Task AddAsync(string characterName, bool suggestion, string subject, string text, DateTime time, CancellationToken cancellationToken = default);
}
