namespace Orake.Common.Storage;

/// <summary>
/// Where a character was before an event warped it away, so a later event can send it back (VB6 custom scripts 3
/// and 4, <c>playerPositions.ini</c>).
/// </summary>
public interface ISavedPositionStore
{
    Task SaveAsync(string characterName, int map, int x, int y, CancellationToken cancellationToken = default);

    /// <summary>Returns and forgets the saved position, or null if there is none.</summary>
    Task<(int Map, int X, int Y)?> TakeAsync(string characterName, CancellationToken cancellationToken = default);
}
