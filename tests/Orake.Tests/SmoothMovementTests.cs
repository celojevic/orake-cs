using Orake.Client.Rendering;

namespace Orake.Tests;

/// <summary>
/// Walking moves 4 pixels every 31.25 ms walk tick (VB6). Drawn as is, a 60 fps screen shows no movement in 44% of
/// frames; drawing each entity the part of its next step that has elapsed makes it move every frame.
/// </summary>
public sealed class SmoothMovementTests
{
    [Theory]
    [InlineData(32, 4, 0.0, 32)]
    [InlineData(32, 4, 0.5, 30)]
    [InlineData(-32, 4, 0.5, -30)]
    [InlineData(2, 4, 0.75, 0)] // never past the tile
    [InlineData(-2, 4, 0.75, 0)]
    [InlineData(0, 4, 0.5, 0)]
    public void TheDrawnOffsetIsThatPartOfTheNextStep(int offset, int pixels, double fraction, int drawn) =>
        Assert.Equal(drawn, EntityRules.DrawnOffset(offset, pixels, fraction));

    [Fact]
    public void AWalkingPlayerMovesEveryFrameAt60Fps()
    {
        // The walk clock as EntityRenderer.Update runs it, one 60 fps frame at a time.
        double clock = 0;
        var offset = 32;
        var pixels = EntityRules.PlayerStepPixels(Orake.Common.Game.MovementType.Walking);
        var last = offset;
        var still = 0;
        for (var frame = 0; frame < 14; frame++)
        {
            clock += 1000.0 / 60;
            while (clock >= EntityRules.WalkIntervalMs)
            {
                clock -= EntityRules.WalkIntervalMs;
                offset = Math.Max(0, offset - pixels);
            }

            var drawn = EntityRules.DrawnOffset(offset, pixels, clock / EntityRules.WalkIntervalMs);
            if (drawn == last)
            {
                still++;
            }

            last = drawn;
        }

        Assert.Equal(0, still);
    }
}
