using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Protocol;
using Orake.Common.Text;

namespace Orake.Tests;

public class RelayWireFormatTests
{
    [Fact]
    public void AccountRelayAppliesLegacyTrimmingAndIsStable()
    {
        var account = new Account { Login = VbString.ToFixed("bob", GameConstants.AccountLength), Access = 3, PoisonWarsTimer = 99 };
        account.Characters[2].Name = VbString.ToFixed("Hero", GameConstants.AccountLength);
        account.Characters[2].Stats[(int)Stat.Slayer] = 42;
        account.Characters[2].Switches[GameConstants.MaxEventSwitches] = 1;
        account.Characters[2].Friends[1] = "Alice";
        account.Characters[3].Pet.Alive = true;

        var firstPass = Write(account);
        var reader = new PacketReader(firstPass);

        // Login is sent trimmed; character names keep their 12-char padding, as in VB6.
        Assert.Equal("bob", reader.ReadString());
        var relayed = RelayWireFormat.ReadAccount(new PacketReader(firstPass));
        Assert.False(new PacketReader(firstPass).HasFailed);
        Assert.Equal("Hero        ", relayed.Characters[2].Name);
        Assert.Equal(42, relayed.Characters[2].Stats[(int)Stat.Slayer]);
        Assert.Equal(1, relayed.Characters[2].Switches[GameConstants.MaxEventSwitches]);
        Assert.Equal("Alice".PadRight(GameConstants.NameLength), relayed.Characters[2].Friends[1]);
        Assert.True(relayed.Characters[3].Pet.Alive);
        Assert.Equal(99, relayed.PoisonWarsTimer);

        // Read and write must cover exactly the same fields in the same order.
        Assert.Equal(firstPass, Write(relayed));
    }

    [Fact]
    public void AccountReadConsumesWholePacket()
    {
        var reader = new PacketReader(Write(new Account()));
        RelayWireFormat.ReadAccount(reader);
        Assert.False(reader.HasFailed);
        Assert.Equal(0, reader.Remaining);
    }

    [Fact]
    public void GuildRoundTrips()
    {
        var guild = new Guild { InUse = true, Name = "Knights", Tag = "KNT", RecruitRank = 2, Color = 5 };
        guild.Members[50].Used = true;
        guild.Members[50].UserLogin = "bob";
        guild.Members[50].Rank = 6;
        guild.Ranks[6].Permissions[6] = 1;

        var writer = new PacketWriter();
        RelayWireFormat.WriteGuild(writer, guild);
        var reader = new PacketReader(writer.ToArray());
        var copy = RelayWireFormat.ReadGuild(reader);

        Assert.Equal(0, reader.Remaining);
        Assert.Equal("Knights", copy.Name);
        Assert.Equal("bob", copy.Members[50].UserLogin);
        Assert.Equal(6, copy.Members[50].Rank);
        Assert.Equal(1, copy.Ranks[6].Permissions[6]);
        Assert.Equal(5, copy.Color);

        var again = new PacketWriter();
        RelayWireFormat.WriteGuild(again, copy);
        Assert.Equal(writer.ToArray(), again.ToArray());
    }

    [Fact]
    public void BankRoundTrips()
    {
        var bank = new Bank();
        bank.Items[GameConstants.MaxBank].ItemNum = 1500;
        bank.RandomItems[GameConstants.MaxBank].Prefix = VbString.ToFixed("Shiny", GameConstants.NameLength);

        var writer = new PacketWriter();
        RelayWireFormat.WriteBank(writer, bank);
        var reader = new PacketReader(writer.ToArray());
        var copy = RelayWireFormat.ReadBank(reader);

        Assert.Equal(0, reader.Remaining);
        Assert.Equal(1500, copy.Items[GameConstants.MaxBank].ItemNum);
        Assert.Equal("Shiny", copy.RandomItems[GameConstants.MaxBank].Prefix.TrimEnd());
    }

    private static byte[] Write(Account account)
    {
        var writer = new PacketWriter();
        RelayWireFormat.WriteAccount(writer, account);
        return writer.ToArray();
    }
}
