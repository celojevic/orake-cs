namespace Orake.Common.Storage;

/// <summary>A redeemable code that grants an item. Slots are numbered 1..<see cref="IRedeemCodeStore.Capacity"/>.</summary>
public sealed class RedeemCode(int itemNum, int itemValue, string code) : IEquatable<RedeemCode>
{
    public static RedeemCode Empty => new(0, 0, string.Empty);

    public int ItemNum { get; } = itemNum;

    public int ItemValue { get; } = itemValue;

    public string Code { get; } = code;

    public bool IsEmpty => string.IsNullOrWhiteSpace(Code);

    public bool Equals(RedeemCode? other) =>
        other is not null && ItemNum == other.ItemNum && ItemValue == other.ItemValue && Code == other.Code;

    public override bool Equals(object? obj) => Equals(obj as RedeemCode);

    public override int GetHashCode() => (ItemNum * 397) ^ ItemValue ^ Code.GetHashCode();

    public override string ToString() => $"RedeemCode {{ ItemNum = {ItemNum}, ItemValue = {ItemValue}, Code = {Code} }}";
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
