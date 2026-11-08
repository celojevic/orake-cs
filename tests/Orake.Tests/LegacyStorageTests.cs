using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Persistence;
using Orake.Common.Protocol;
using Orake.Common.Storage;
using Orake.Storage.LegacyFiles;

namespace Orake.Tests;

public sealed class LegacyStorageTests : IDisposable
{
    private readonly string _dataDirectory = Path.Combine(Path.GetTempPath(), "orake-tests", Guid.NewGuid().ToString("N"));
    private readonly LegacyFileLayout _layout;

    public LegacyStorageTests()
    {
        _layout = new LegacyFileLayout(_dataDirectory);
    }

    [Fact]
    public async Task AccountsSaveLoadAndKeepBackup()
    {
        var store = new LegacyFileAccountStore(_layout);
        var account = new Account { Login = "Bob".PadRight(12), Access = 2 };

        Assert.False(await store.ExistsAsync("bob"));
        await store.SaveAsync(account);

        Assert.True(await store.ExistsAsync("bob"));
        Assert.Equal(2, (await store.LoadAsync("bob"))!.Access);
        Assert.True(File.Exists(Path.Combine(_dataDirectory, "temp_accounts", "Bob.bin")));
        Assert.Null(await store.LoadAsync("nobody"));
    }

    [Theory]
    [InlineData("..")]
    [InlineData("../evil")]
    [InlineData("a\\b")]
    [InlineData("")]
    [InlineData("C:x")]
    public async Task LoginsCannotEscapeTheDataFolder(string login)
    {
        var store = new LegacyFileAccountStore(_layout);
        await Assert.ThrowsAsync<ArgumentException>(() => store.LoadAsync(login));
    }

    [Fact]
    public async Task SavingOneBankTabLeavesTheOthersAlone()
    {
        var store = new LegacyFileAccountStore(_layout);
        var banks = new PlayerBanks();
        for (var tab = 1; tab <= 4; tab++)
        {
            banks.Tabs[tab].Items[1].ItemNum = tab * 100;
        }

        await store.SaveBanksAsync("bob", banks);

        var relayedTab3 = new Bank();
        relayedTab3.Items[1].ItemNum = 333;
        await store.SaveBankTabAsync("bob", 3, relayedTab3);
        var relayedTab2 = new Bank();
        relayedTab2.Items[1].ItemNum = 222;
        await store.SaveBankTabAsync("bob", 2, relayedTab2);

        var loaded = await store.LoadBanksAsync("bob");
        Assert.Equal([0, 100, 222, 333, 400], loaded.Tabs.Select(t => t.Items[1].ItemNum));
        Assert.Equal(2 * 11_880, new FileInfo(Path.Combine(_dataDirectory, "banks", "bob.bin")).Length);
    }

    [Fact]
    public async Task CharacterNamesAreCaseInsensitiveAndRemovable()
    {
        var names = new LegacyCharacterNameRegistry(_layout);
        await names.AddAsync("Hero");
        await names.AddAsync("Villain");

        Assert.True(await names.IsTakenAsync("hero"));
        await names.RemoveAsync("HERO");
        Assert.False(await names.IsTakenAsync("hero"));
        Assert.True(await names.IsTakenAsync("villain"));
    }

    [Fact]
    public async Task GuildsWithoutFileIdAreNotSaved()
    {
        var guilds = new LegacyFileGuildStore(_layout);
        await guilds.SaveAsync(new Guild { FileId = 0, Name = "Ghost" });
        await guilds.SaveAsync(new Guild { FileId = 7, Name = "Knights" });

        Assert.Null(await guilds.LoadAsync(0));
        Assert.Equal("Knights", (await guilds.LoadAsync(7))!.Name);
    }

    [Fact]
    public async Task ContentStoreLoadsMissingEntriesAsClearedDefaults()
    {
        var stores = new LegacyGameContentStores(_layout);
        var sword = new ItemDefinition { Name = "Sword".PadRight(20), Price = 50 };
        await stores.Items.SaveAsync(5, sword);

        var items = await stores.Items.LoadAllAsync();

        Assert.Equal(GameConstants.MaxItems + 1, items.Length);
        Assert.Equal(50, items[5].Price);
        Assert.Equal("None.".PadRight(20), items[6].Sound);
        Assert.True(File.Exists(Path.Combine(_dataDirectory, "Items", "Item5.dat")));
    }

    [Fact]
    public async Task ClassesLoadFromIni()
    {
        Directory.CreateDirectory(_dataDirectory);
        await File.WriteAllTextAsync(Path.Combine(_dataDirectory, "classes.ini"), """
            [CLASS1]
            Name=Warrior
            MaleSprite=1,2, 3
            FemaleSprite=4
            Attack=5
            Slayer=9
            StartItemCount=2
            StartItem1=10
            StartValue1=1
            StartItem2=11
            StartValue2=25
            """);

        var classes = await new LegacyGameContentStores(_layout).LoadClassesAsync();

        Assert.Equal("Warrior", classes[1].Name);
        Assert.Equal([1, 2, 3], classes[1].MaleSprites);
        Assert.Equal(5, classes[1].Stats[(int)Stat.Attack]);
        Assert.Equal(0, classes[1].Stats[(int)Stat.Slayer]); // VB6 never reads Slayer from the ini
        Assert.Equal([0, 10, 11], classes[1].StartItems);
        Assert.Equal(25, classes[1].StartValues[2]);
        Assert.Equal(string.Empty, classes[2].Name);
    }

    [Fact]
    public async Task SecurityListUsesVb6Sections()
    {
        var security = new LegacySecurityList(_layout);
        await security.SetAsync(SecurityListKind.AccountLock, "bob", "1");

        var ini = IniFile.Load(Path.Combine(_dataDirectory, "Security", "Security.ini"));
        Assert.Equal("1", ini.Get("AC LOCK", "BOB"));
        Assert.Equal("1", await new LegacySecurityList(_layout).GetAsync(SecurityListKind.AccountLock, "Bob"));
    }

    [Fact]
    public void RelayedAccountsSurviveGameToMainToGame()
    {
        var account = new Account { Login = "bob".PadRight(12), Password = "secret".PadRight(20), Access = 1, MacAddress = "AA" };
        account.Characters[1].Name = "Hero".PadRight(12);
        account.Characters[1].Spells[70] = 5;
        account.Characters[1].Variables[500] = 42;
        account.Characters[1].Friends[1] = "Alice".PadRight(20);
        account.Characters[1].RandomInventory[35].Prefix = "Shiny".PadRight(20);

        // Game server -> main server -> other game server, each side using its own VB6 encoding rules.
        var fromGame = new PacketWriter();
        RelayWireFormat.WriteAccount(fromGame, account, RelayStyle.GameServer);
        var atMain = RelayWireFormat.ReadAccount(new PacketReader(fromGame.ToArray()), RelayStyle.MainServer);
        var fromMain = new PacketWriter();
        RelayWireFormat.WriteAccount(fromMain, atMain, RelayStyle.MainServer);
        var reader = new PacketReader(fromMain.ToArray());
        var received = RelayWireFormat.ReadAccount(reader, RelayStyle.GameServer);

        Assert.False(reader.HasFailed);
        Assert.Equal(0, reader.Remaining);
        Assert.Equal(account.Login, received.Login);
        Assert.Equal(account.Password, received.Password);
        Assert.Equal(account.Characters[1].Name, received.Characters[1].Name);
        Assert.Equal(5, received.Characters[1].Spells[70]);
        Assert.Equal(42, received.Characters[1].Variables[500]);
        Assert.Equal(account.Characters[1].Friends[1], received.Characters[1].Friends[1]);
        Assert.Equal(account.Characters[1].RandomInventory[35].Prefix, received.Characters[1].RandomInventory[35].Prefix);
        Assert.Equal("AA", received.MacAddress);
    }

    [Theory]
    [InlineData("42", 42)]
    [InlineData(" 7 ", 7)]
    [InlineData("12abc", 12)]
    [InlineData("-3", -3)]
    [InlineData("abc", 0)]
    [InlineData("", 0)]
    [InlineData("2.5", 2)]
    [InlineData("3.5", 4)]
    public void ValMatchesVb6(string text, int expected)
    {
        Assert.Equal(expected, VbConvert.ValInt(text));
    }

    public void Dispose()
    {
        if (Directory.Exists(_dataDirectory))
        {
            Directory.Delete(_dataDirectory, recursive: true);
        }
    }
}
