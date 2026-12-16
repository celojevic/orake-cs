using Orake.Common.Auth;
using Orake.Common.Game;
using Orake.Common.Persistence;
using Orake.GameServer.Features;
using Orake.GameServer.World;
using Orake.Storage.LegacyFiles;

namespace Orake.Tests;

public sealed class Phase2UnitTests : IDisposable
{
    private readonly string _dataDirectory = Path.Combine(Path.GetTempPath(), "orake-tests", Guid.NewGuid().ToString("N"));

    // Sizes worked out by hand from the VB6 in-memory rules (4-byte packing, 2-byte Unicode fixed strings).
    [Theory]
    [InlineData(typeof(AnimationDefinition), 112)]
    [InlineData(typeof(ShopDefinition), 524)]
    [InlineData(typeof(SpellDefinition), 700)]
    [InlineData(typeof(ItemDefinition), 1200)]
    [InlineData(typeof(NpcDefinition), 568)]
    public void InMemorySizesFollowVb6Packing(Type type, int expectedLenB)
    {
        var record = (IVb6Record)Activator.CreateInstance(type)!;
        Assert.Equal(expectedLenB, Vb6MemoryWriter.SizeOf(record));
    }

    [Fact]
    public void InMemoryLayoutAlignsAndUsesUnicodeStrings()
    {
        // Type { B As Byte; D As Double }: VB6 packs to 4, so D starts at 4 and LenB is 12 (C would use 16).
        Assert.Equal(12, Vb6MemoryWriter.SizeOf(new ByteDouble()));

        var anim = new AnimationDefinition { Name = "Hit".PadRight(20) };
        anim.Sprite[1] = 5;
        var bytes = Vb6MemoryWriter.Write(anim);
        Assert.Equal(new byte[] { (byte)'H', 0, (byte)'i', 0, (byte)'t', 0, (byte)' ', 0 }, bytes[..8]);
        Assert.Equal(5, BitConverter.ToInt32(bytes, 84)); // Name 40 + Sound 40, then Sprite(0), Sprite(1)
    }

    [Fact]
    public async Task LegacyAuthenticatorChecksTheStoredPassword()
    {
        var accounts = new LegacyFileAccountStore(new LegacyFileLayout(_dataDirectory));
        var auth = new LegacyAuthenticator(accounts);
        var credentials = new Credentials("dave", "pass123", "", "", "127.0.0.1");

        var account = new Account { Login = "dave".PadRight(12) };
        Assert.True((await auth.RegisterAsync(credentials, "d@e.f", account)).Succeeded);
        Assert.Equal("pass123".PadRight(20), account.Password);
        await accounts.SaveAsync(account);

        Assert.Equal(AuthStatus.LoginTaken, (await auth.RegisterAsync(credentials, "", new Account())).Status);
        Assert.True((await auth.AuthenticateAsync(credentials)).Succeeded);
        Assert.Equal(AuthStatus.InvalidCredentials, (await auth.AuthenticateAsync(new Credentials("dave", "nope", "", "", "127.0.0.1"))).Status);
        Assert.Equal(AuthStatus.InvalidCredentials, (await auth.AuthenticateAsync(new Credentials("nobody", "pass123", "", "", "127.0.0.1"))).Status);
    }

    [Theory]
    [InlineData("Hero", true)]
    [InlineData("Big_Bob 2", true)]
    [InlineData("", false)]
    [InlineData("bad!", false)]
    [InlineData("tab\t", false)]
    public void NamesFollowVb6Rules(string name, bool valid) => Assert.Equal(valid, AccountFeature.IsValidName(name));

    [Fact]
    public void MapChatFilterRemovesControlCharacters()
    {
        Assert.Equal("hi there", ChatFeature.FilterMapChat("hi\u0001 there\n"));
        Assert.Equal("café", ChatFeature.FilterMapChat("café"));
    }

    [Theory]
    [InlineData(1, 100)]     // n = 2:  (50/3) * (8 - 24 + 34 - 12)
    [InlineData(10, 13000)]  // n = 11: (50/3) * (1331 - 726 + 187 - 12)
    public void ExperienceCurveMatchesVb6(int level, int expected)
    {
        var c = new Character();
        c.Stats[(int)Stat.Mining] = level;
        PlayerStats.SetNextLevel(c, Stat.Mining);
        Assert.Equal(expected, c.StatToNextLevel[(int)Stat.Mining]);
    }

    [Theory]
    [InlineData((byte)0b0000_0010, Direction.Up, true)]
    [InlineData((byte)0b0000_0010, Direction.Down, false)]
    [InlineData((byte)0b0001_0000, Direction.Right, true)]
    public void DirectionBlocksUseBitDirectionPlusOne(byte dirBlock, Direction dir, bool blocked) =>
        Assert.Equal(blocked, WorldFeature.IsDirBlocked(dirBlock, (byte)dir));

    public void Dispose()
    {
        if (Directory.Exists(_dataDirectory))
        {
            Directory.Delete(_dataDirectory, recursive: true);
        }
    }

    private sealed class ByteDouble : IVb6Record
    {
        public byte B;
        public double D;

        public void Visit(IVb6Visitor v)
        {
            v.Byte(ref B);
            v.Double(ref D);
        }
    }
}
