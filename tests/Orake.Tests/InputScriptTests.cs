using Microsoft.Xna.Framework.Input;
using Orake.Client.Input;
using Xunit;

namespace Orake.Tests;

public sealed class InputScriptTests
{
    [Fact]
    public void ClickPressesThenReleasesWithHeldKeys()
    {
        var script = InputScript.Parse("click 10 20 LeftControl\n");
        var frames = Enumerable.Range(0, 4).Select(_ => script.Next(16)).ToList();

        Assert.All(frames, f => Assert.Equal((10, 20), (f.Mouse.X, f.Mouse.Y)));
        Assert.Equal([ButtonState.Released, ButtonState.Pressed, ButtonState.Released, ButtonState.Released], frames.Select(f => f.Mouse.LeftButton));
        Assert.True(frames[1].Keys.IsKeyDown(Keys.LeftControl));
        Assert.False(frames[3].Keys.IsKeyDown(Keys.LeftControl));
        Assert.True(script.Done);
    }

    [Fact]
    public void WaitHoldsLaterCommandsAndTypeUnescapes()
    {
        var script = InputScript.Parse("# comment\nwait 0.1\ntype a\\bb\\r\nquit");
        script.Next(16);
        Assert.Equal(string.Empty, script.Next(50).Typed);
        Assert.Equal(string.Empty, script.Next(60).Typed);
        Assert.Equal("a\bb\r", script.Next(16).Typed);
        script.Next(16);
        Assert.True(script.Next(16).Quit);
    }

    [Fact]
    public void BadLineNamesTheLine()
    {
        var e = Assert.Throws<FormatException>(() => InputScript.Parse("wait 1\nclik 1 2"));
        Assert.Contains("line 2", e.Message);
    }
}
