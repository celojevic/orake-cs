namespace Orake.Common.Storage;

/// <summary>The news text edited in the DevSuite news editor.</summary>
public interface INewsStore
{
    /// <summary>Replaces the news text.</summary>
    Task SaveAsync(string text, CancellationToken cancellationToken = default);
}
