using Microsoft.Xna.Framework;

namespace Orake.Client.Rendering;

/// <summary>The small timer steps of the VB6 game loop (<c>GameLoop</c> in <c>modGameLogic</c>) behind the map effects.</summary>
public static class MapEffectsLogic
{
    /// <summary>VB6 <c>WEATHER_TYPE_*</c>.</summary>
    public const int WeatherNone = 0, WeatherRain = 1, WeatherSnow = 2, WeatherHail = 3, WeatherSandstorm = 4, WeatherStorm = 5;

    /// <summary>
    /// VB6 <c>DrawNight</c>'s test: <see cref="Orake.Common.Game.MapDefinition.DayNight"/> 2 is always day, 1 always
    /// night, 0 follows the game clock (night from 18:00 to 05:59).
    /// </summary>
    public static bool IsNight(int gameHours, int dayNight) =>
        dayNight != 2 && (gameHours >= 18 || gameHours < 6 || dayNight == 1);

    /// <summary>VB6 "scroll panoramas" (every 50 ms): one pixel left, back to 0 after a whole screen width.</summary>
    public static int StepParallaxX(int parallaxX, int screenWidth) => parallaxX == -screenWidth ? 0 : parallaxX - 1;

    /// <summary>VB6 "fog scrolling": one pixel up and left, wrapping after 256 (the fog tile size).</summary>
    public static int StepFogOffset(int offset) => offset - 1 < -256 ? 0 : offset - 1;

    /// <summary>VB6 fog timer: the next scroll is <c>255 - CurrentFogSpeed</c> ms later.</summary>
    public static int FogInterval(int fogSpeed) => 255 - fogSpeed;

    /// <summary>VB6 <c>fadetmr</c> (every 30 ms): fade type 1 brightens to 255 by 5s, 0 darkens to 0, 2 holds.</summary>
    public static int StepFade(int fadeType, int fadeAmount) => fadeType switch
    {
        1 when fadeAmount != 255 => fadeAmount + 5,
        0 when fadeAmount != 0 => fadeAmount - 5,
        _ => fadeAmount,
    };

    /// <summary>VB6 <c>D3DColorRGBA</c> for the premultiplied-alpha sprite batch.</summary>
    public static Color Rgba(int r, int g, int b, int a) => new Color(r, g, b) * (Math.Clamp(a, 0, 255) / 255f);

    /// <summary>VB6 <c>D3DColorARGB</c> for the premultiplied-alpha sprite batch.</summary>
    public static Color Argb(int a, int r, int g, int b) => Rgba(r, g, b, a);
}

/// <summary>A weather particle (VB6 <c>WeatherParticleRec</c>), in map pixels.</summary>
public struct WeatherParticle
{
    public int Type;
    public int X;
    public int Y;
    public int Velocity;
    public bool InUse;
}

/// <summary>VB6 <c>WeatherParticle()</c> and <c>ProcessWeather</c> (the particle half; the thunder half is in <see cref="ScreenEffects"/>).</summary>
public sealed class WeatherSystem
{
    /// <summary>VB6 <c>MAX_WEATHER_PARTICLES</c>.</summary>
    public const int MaxParticles = 250;

    private readonly Func<int, int, int> _rand;

    /// <param name="rand">VB6 <c>Rand(low, high)</c>, inclusive at both ends.</param>
    public WeatherSystem(Func<int, int, int>? rand = null)
    {
        _rand = rand ?? ((low, high) => Random.Shared.Next(low, high + 1));
    }

    /// <summary>The particles, 1-based.</summary>
    public WeatherParticle[] Particles { get; } = new WeatherParticle[MaxParticles + 1];

    public void Clear() => Array.Clear(Particles);

    /// <summary>
    /// VB6 <c>ProcessWeather</c>: maybe spawns a particle at the top or left edge of the view (more often at higher
    /// intensity), then moves every particle down-right by its velocity and drops those past the view.
    /// </summary>
    public void Step(int weather, int intensity, int viewLeft, int viewTop, int viewRight, int viewBottom, int screenWidth, int screenHeight)
    {
        if (weather > 0 && _rand(1, 101 - intensity) == 1)
        {
            for (var i = 1; i <= MaxParticles; i++)
            {
                ref var p = ref Particles[i];
                if (p.InUse)
                {
                    continue;
                }

                p.InUse = true;
                p.Type = weather;
                if (_rand(1, 2) == 1)
                {
                    p.Velocity = _rand(8, 14);
                    p.X = (viewLeft * 32) - 32;
                    p.Y = (viewTop * 32) + _rand(-32, screenHeight);
                }
                else
                {
                    p.Velocity = _rand(10, 15);
                    p.X = (viewLeft * 32) + _rand(-32, screenWidth);
                    p.Y = (viewTop * 32) - 32;
                }

                break;
            }
        }

        for (var i = 1; i <= MaxParticles; i++)
        {
            ref var p = ref Particles[i];
            if (!p.InUse)
            {
                continue;
            }

            if (p.X > viewRight * 32 || p.Y > viewBottom * 32)
            {
                p.InUse = false;
            }
            else
            {
                p.X += p.Velocity;
                p.Y += p.Velocity;
            }
        }
    }

    /// <summary>VB6 <c>DrawWeather</c>'s sprite column: storms use the rain drop (column 0), the rest their type - 1.</summary>
    public static int SpriteColumn(int type) => type == MapEffectsLogic.WeatherStorm ? 0 : type - 1;
}
