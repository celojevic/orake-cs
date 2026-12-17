using Orake.Common.Storage;
using Orake.Common.Text;

namespace Orake.Storage.LegacyFiles;

/// <summary>Removes an account for good: its file, its backup, its banks and its characters' names.</summary>
public static class LegacyAccountDeletion
{
    /// <summary>False when there is no such account. The account must not be playing (its next save would bring it back).</summary>
    public static async Task<bool> DeleteAsync(LegacyFileLayout layout, IAccountStore accounts, ICharacterNameRegistry names, string login)
    {
        var account = await accounts.LoadAsync(login);
        if (account is null)
        {
            return false;
        }

        foreach (var character in account.Characters.Skip(1))
        {
            var name = VbString.TrimToNull(character.Name);
            if (name.Length > 0)
            {
                await names.RemoveAsync(name);
            }
        }

        foreach (var path in new[] { layout.AccountFile(login), layout.AccountBackupFile(login), layout.BankFile(login), layout.MemberBankFile(login) })
        {
            await layout.Files.DeleteAsync(path);
        }

        return true;
    }
}
