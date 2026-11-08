namespace Orake.Common.Storage;

/// <summary>
/// Saves the names of the global event switches and variables (edited in the event editor). They are loaded with
/// the rest of the content through <see cref="IGameContentStores"/>.
/// </summary>
public interface IEventNameStore
{
    /// <summary>Saves switch names; <paramref name="names"/> is 1-based.</summary>
    Task SaveSwitchNamesAsync(IReadOnlyList<string> names, CancellationToken cancellationToken = default);

    /// <summary>Saves variable names; <paramref name="names"/> is 1-based.</summary>
    Task SaveVariableNamesAsync(IReadOnlyList<string> names, CancellationToken cancellationToken = default);
}
