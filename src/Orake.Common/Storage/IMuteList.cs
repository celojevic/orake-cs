using Orake.Common.Game;

namespace Orake.Common.Storage;

/// <summary>Character names that may not chat.</summary>
public interface IMuteList
{
    Task<bool> IsMutedAsync(string characterName, CancellationToken cancellationToken = default);

    Task AddAsync(string characterName, CancellationToken cancellationToken = default);

    Task RemoveAsync(string characterName, CancellationToken cancellationToken = default);
}

/// <summary>The player market listings.</summary>
public interface IMarketStore
{
    Task<GameMarket> LoadAsync(CancellationToken cancellationToken = default);

    Task SaveAsync(GameMarket market, CancellationToken cancellationToken = default);
}
