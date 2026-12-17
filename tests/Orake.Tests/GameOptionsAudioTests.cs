using Orake.Client.Ui;

namespace Orake.Tests;

public sealed class GameOptionsAudioTests
{
    /// <summary>The title screen's audio toggle turns music and sound off together, and both back on.</summary>
    [Theory]
    [InlineData(true, true, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    public void TheAudioToggleSwitchesMusicAndSoundTogether(bool music, bool sound, bool after)
    {
        var options = new GameOptions { Music = music, Sound = sound };
        options.ToggleAudio();
        Assert.Equal(after, options.Music);
        Assert.Equal(after, options.Sound);
        Assert.Equal(after, options.AudioOn);
    }
}
