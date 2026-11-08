using Orake.Common.Storage;
using Orake.Storage.LegacyFiles;

namespace Orake.Tests;

public sealed class RedeemCodeStoreTests : IDisposable
{
    private readonly string _dataDirectory = Path.Combine(Path.GetTempPath(), "orake-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public void LegacyFileLayoutMatchesVb6Put()
    {
        var bytes = LegacyRedeemCodeFile.Serialize(new RedeemCode(5, 10, "ABC"));
        Assert.Equal(new byte[] { 5, 0, 0, 0, 10, 0, 0, 0, 3, 0, (byte)'A', (byte)'B', (byte)'C' }, bytes);
        Assert.Equal(new RedeemCode(5, 10, "ABC"), LegacyRedeemCodeFile.Parse(bytes));
    }

    [Fact]
    public void LegacyFileToleratesShortFiles()
    {
        Assert.Equal(RedeemCode.Empty, LegacyRedeemCodeFile.Parse([]));
        Assert.Equal(new RedeemCode(1, 0, ""), LegacyRedeemCodeFile.Parse([1, 0, 0, 0]));
    }

    [Fact]
    public async Task LegacyFileStoreReadsExistingVb6Files()
    {
        Directory.CreateDirectory(Path.Combine(_dataDirectory, "codes"));
        await File.WriteAllBytesAsync(Path.Combine(_dataDirectory, "codes", "Code2.dat"), [7, 0, 0, 0, 1, 0, 0, 0, 2, 0, (byte)'X', (byte)'1']);

        var store = new LegacyFileRedeemCodeStore(_dataDirectory, 3);

        Assert.Equal(new RedeemCode(7, 1, "X1"), await store.GetAsync(2));
        Assert.True((await store.GetAsync(1)).IsEmpty);
    }

    [Fact]
    public async Task ClaimIsCaseInsensitiveOneShotAndPersisted()
    {
        var store = new LegacyFileRedeemCodeStore(_dataDirectory, 3);
        await store.SetAsync(3, new RedeemCode(100, 5, "AB12CD34E"));

        Assert.Null(await store.TryClaimAsync("nope"));
        Assert.Null(await store.TryClaimAsync("  "));
        Assert.Equal(new RedeemCode(100, 5, "AB12CD34E"), await store.TryClaimAsync(" ab12cd34e "));
        Assert.Null(await store.TryClaimAsync("AB12CD34E"));

        var reloaded = new LegacyFileRedeemCodeStore(_dataDirectory, 3);
        Assert.True((await reloaded.GetAsync(3)).IsEmpty);
    }

    [Fact]
    public async Task ConcurrentClaimsSucceedOnlyOnce()
    {
        var store = new InMemoryRedeemCodeStore(10);
        await store.SetAsync(1, new RedeemCode(1, 1, "ONCE"));

        var results = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(() => store.TryClaimAsync("ONCE"))));

        Assert.Single(results, r => r is not null);
    }

    public void Dispose()
    {
        if (Directory.Exists(_dataDirectory))
        {
            Directory.Delete(_dataDirectory, recursive: true);
        }
    }
}
