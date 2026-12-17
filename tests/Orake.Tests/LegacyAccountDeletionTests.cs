using Orake.Common.Game;
using Orake.Storage.LegacyFiles;

namespace Orake.Tests;

public sealed class LegacyAccountDeletionTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "orake-tests", "delete-" + Guid.NewGuid().ToString("N"));
    private readonly LegacyFileLayout _layout;
    private readonly LegacyFileAccountStore _accounts;
    private readonly LegacyCharacterNameRegistry _names;

    public LegacyAccountDeletionTests()
    {
        _layout = new LegacyFileLayout(_dir, new DiskFileSystem());
        _accounts = new LegacyFileAccountStore(_layout);
        _names = new LegacyCharacterNameRegistry(_layout);
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, true);
        }
    }

    [Fact]
    public async Task DeletingAnAccountRemovesItsFilesAndFreesItsCharacterNames()
    {
        var account = new Account { Login = "admin".PadRight(12) };
        account.Characters[1].Name = "Hero".PadRight(account.Characters[1].Name.Length);
        await _accounts.SaveAsync(account);
        await _accounts.SaveBanksAsync("admin", new PlayerBanks());
        await _names.AddAsync("Hero");
        await _names.AddAsync("Other");

        Assert.True(await LegacyAccountDeletion.DeleteAsync(_layout, _accounts, _names, "Admin"));

        Assert.False(await _accounts.ExistsAsync("admin"));
        Assert.False(File.Exists(_layout.BankFile("admin")));
        Assert.False(File.Exists(_layout.MemberBankFile("admin")));
        Assert.False(await _names.IsTakenAsync("Hero"));
        Assert.True(await _names.IsTakenAsync("Other"));
    }

    [Fact]
    public async Task DeletingAMissingAccountSaysSo() =>
        Assert.False(await LegacyAccountDeletion.DeleteAsync(_layout, _accounts, _names, "nobody"));
}
