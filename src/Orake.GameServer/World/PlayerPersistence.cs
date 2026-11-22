using Orake.Common.Storage;
using Orake.GameServer.Networking;

namespace Orake.GameServer.World;

/// <summary>
/// Saving a player (VB6 <c>SavePlayer</c>/<c>SaveBank</c>/<c>SaveBankMember</c>): store the data and relay it to the
/// other game servers through the main server. Saves are fire-and-forget so the game loop never waits on storage;
/// stores take their snapshot synchronously (see <see cref="IAccountStore"/>).
/// </summary>
public sealed class PlayerPersistence
{
    private readonly IAccountStore _accounts;
    private readonly MainServerLink _mainServer;
    private readonly PendingSaves _saves;

    public PlayerPersistence(IAccountStore accounts, MainServerLink mainServer, PendingSaves saves)
    {
        _accounts = accounts;
        _mainServer = mainServer;
        _saves = saves;
    }

    public void SaveAccount(ClientSession session)
    {
        if (session.Account is not { } account || account.LoginName.Length == 0)
        {
            return;
        }

        _saves.Start(() => _accounts.SaveAsync(account), $"account {account.LoginName}");
        _mainServer.SendPlayerData(account);
    }

    public void SaveBanks(ClientSession session)
    {
        if (session.Account is not { } account || account.LoginName.Length == 0)
        {
            return;
        }

        _saves.Start(() => _accounts.SaveBanksAsync(account.LoginName, session.Banks), $"the banks of {account.LoginName}");
        foreach (var tab in new[] { 1, 3, 2, 4 })
        {
            _mainServer.SendBankTab(account.LoginName, tab, session.Banks.Tabs[tab]);
        }
    }
}
