using Orake.Client.Screens;

namespace Orake.Tests;

public sealed class MenuScreenTests
{
    [Fact]
    public void TheTitleBackgroundScrolls64PixelsASecondAndWrapsAt800()
    {
        Assert.Equal(-64, MenuScreen.StepParallax(0, 1000), 6);
        Assert.Equal(-1, MenuScreen.StepParallax(-799, 31.25), 6); // two steps past -800 wraps to -1
        Assert.Equal(0, MenuScreen.StepParallax(0, 0));
    }
}
