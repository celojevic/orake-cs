namespace Orake.Common.Storage;

/// <summary>A redeemable code that grants an item. Slots are numbered 1..<see cref="IRedeemCodeStore.Capacity"/>.</summary>
public sealed record RedeemCode(int ItemNum, int ItemValue, string Code)
{
    public static readonly RedeemCode Empty = new(0, 0, string.Empty);

    public bool IsEmpty => string.IsNullOrWhiteSpace(Code);
}

/// <summary>
/// Persistence for redeem codes. Implementations must be thread-safe, and <see cref="TryClaimAsync"/> must be
/// atomic so a code can never be redeemed twice. Choose the implementation in configuration
/// (see <c>MainServer:Storage:Provider</c>).
/// </summary>
public interface IRedeemCodeStore
{
    int Capacity { get; }

    Task<RedeemCode> GetAsync(int slot, CancellationToken cancellationToken = default);

    Task SetAsync(int slot, RedeemCode code, CancellationToken cancellationToken = default);

    /// <summary>
    /// Finds a code (case-insensitive, surrounding spaces ignored), removes it, and returns it.
    /// Returns null if no such code exists.
    /// </summary>
    Task<RedeemCode?> TryClaimAsync(string code, CancellationToken cancellationToken = default);
}
