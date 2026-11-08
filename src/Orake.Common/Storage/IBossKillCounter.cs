namespace Orake.Common.Storage;

/// <summary>How many times each character has killed each boss NPC.</summary>
public interface IBossKillCounter
{
    /// <summary>Adds one kill and returns the new count.</summary>
    Task<int> AddKillAsync(int npcNum, string characterName, CancellationToken cancellationToken = default);
}
