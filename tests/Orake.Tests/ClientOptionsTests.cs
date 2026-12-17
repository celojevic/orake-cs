using Orake.Client;
using Xunit;

namespace Orake.Tests;

public class ClientOptionsTests
{
    [Fact]
    public void UnknownOptionsAreRefusedOnTheCommandLine()
    {
        Assert.Throws<ArgumentException>(() => ClientOptions.Parse(["--v", "1765900000"]));
    }

    [Fact]
    public void AWebPageSkipsOptionsItDoesNotKnow()
    {
        // itch.io adds ?v=<build> to the game's frame address, read as "--v <build>".
        var options = ClientOptions.Parse(["--playerio", "--v", "1765900000", "--login", "gooby", "--flag"], ignoreUnknown: true);

        Assert.True(options.PlayerIO);
        Assert.Equal("gooby", options.Login);
    }
}
