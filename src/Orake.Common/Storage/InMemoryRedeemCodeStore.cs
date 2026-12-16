namespace Orake.Common.Storage;

/// <summary>
/// Keeps codes in memory only; everything is lost on restart. Used for tests and local experiments,
/// and as the in-memory index behind file-backed stores.
/// </summary>
public class InMemoryRedeemCodeStore : IRedeemCodeStore
{
    private readonly RedeemCode[] _codes;
    private readonly SemaphoreSlim _lock = new(1, 1);

    public InMemoryRedeemCodeStore(int capacity)
    {
        _codes = new RedeemCode[capacity + 1];
        for (var i = 0; i < _codes.Length; i++)
        {
            _codes[i] = RedeemCode.Empty;
        }
    }

    public int Capacity => _codes.Length - 1;

    public async Task<RedeemCode> GetAsync(int slot, CancellationToken cancellationToken = default)
    {
        ValidateSlot(slot);
        await EnsureLoadedAsync(cancellationToken);
        return _codes[slot];
    }

    public async Task SetAsync(int slot, RedeemCode code, CancellationToken cancellationToken = default)
    {
        ValidateSlot(slot);
        if (code is null)
        {
            throw new ArgumentNullException(nameof(code));
        }
        await EnsureLoadedAsync(cancellationToken);
        await _lock.WaitAsync(cancellationToken);
        try
        {
            _codes[slot] = code;
            await PersistAsync(slot, code, cancellationToken);
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task<RedeemCode?> TryClaimAsync(string code, CancellationToken cancellationToken = default)
    {
        var wanted = (code ?? string.Empty).Trim(' ');
        if (wanted.Length == 0)
        {
            return null;
        }

        await EnsureLoadedAsync(cancellationToken);
        await _lock.WaitAsync(cancellationToken);
        try
        {
            for (var slot = 1; slot <= Capacity; slot++)
            {
                var candidate = _codes[slot];
                if (string.Equals(candidate.Code.Trim(' '), wanted, StringComparison.OrdinalIgnoreCase))
                {
                    _codes[slot] = RedeemCode.Empty;
                    await PersistAsync(slot, RedeemCode.Empty, cancellationToken);
                    return candidate;
                }
            }

            return null;
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>Loads existing codes into the in-memory index; called once by <see cref="EnsureLoadedAsync"/>.</summary>
    protected virtual Task LoadAsync(Action<int, RedeemCode> setSlot, CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Writes one changed slot to durable storage. Runs under the store's lock.</summary>
    protected virtual Task PersistAsync(int slot, RedeemCode code, CancellationToken cancellationToken) => Task.CompletedTask;

    private Task? _loadTask;

    private Task EnsureLoadedAsync(CancellationToken cancellationToken)
    {
        lock (_codes)
        {
            if (_loadTask is null || _loadTask.IsFaulted || _loadTask.IsCanceled)
            {
                _loadTask = LoadAsync((slot, code) => _codes[slot] = code, cancellationToken);
            }

            return _loadTask;
        }
    }

    private void ValidateSlot(int slot)
    {
        if (slot < 1 || slot > Capacity)
        {
            throw new ArgumentOutOfRangeException(nameof(slot), slot, $"Slot must be between 1 and {Capacity}.");
        }
    }
}
