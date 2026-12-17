using Orake.Client.Ui.Windows;

namespace Orake.Tests;

public sealed class CharacterWindowTests
{
    /// <summary>
    /// The server sends each skill's experience within its level and the level's total (which only changes on a
    /// level up); "XP TNL" is what's left of it, so it goes down as the experience goes up.
    /// </summary>
    [Theory]
    [InlineData(0, 1500, "XP TNL: 1,500")]
    [InlineData(400, 1500, "XP TNL: 1,100")]
    [InlineData(1499, 1500, "XP TNL: 1")]
    [InlineData(1600, 1500, "XP TNL: 0")]
    public void XpToNextLevelIsWhatIsLeftOfTheLevel(int exp, int levelExp, string line) =>
        Assert.Equal(line, CharacterWindow.XpToNextLevelLine(exp, levelExp));
}
