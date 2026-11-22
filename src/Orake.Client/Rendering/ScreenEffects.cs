using Microsoft.Xna.Framework;
using Orake.Client.Graphics;
using Orake.Client.Core.Features;
using static Orake.Client.Rendering.MapEffectsLogic;

namespace Orake.Client.Rendering;

/// <summary>
/// Whole-screen effects: thunder flash, the dark overlay, "YOU ARE DEAD", fades and flashes (VB6 <c>Render_Graphics</c>,
/// <c>SpecialEffect</c>, the thunder half of <c>ProcessWeather</c> and the fade timer of <c>GameLoop</c>).
/// VB6 stretched <c>Tex_White</c> over the screen; that is <see cref="Renderer.Fill"/> here, so it works without the art.
/// </summary>
public sealed partial class ScreenEffects
{
    /// <summary>VB6 <c>Sound_Thunder</c>.</summary>
    public const string ThunderSound = "Thunder.wav";

    private readonly Func<int, int, int> _rand;
    private long _fadeTimer;
    private long _thunderTimer;

    public ScreenEffects(ClientContext context, Func<int, int, int>? rand = null)
    {
        Context = context;
        _rand = rand ?? ((low, high) => Random.Shared.Next(low, high + 1));
        context.Client.Combat.NewClassOffered += () => OverlayVisible = true;
    }

    private ClientContext Context { get; }

    private Renderer R => Context.Renderer;

    /// <summary>
    /// VB6 <c>DrawThunder</c>: a storm rolls <c>Rand(1, Rand(1, 1000 - intensity * 2))</c> every weather step and the
    /// screen flashes white for the frame when it comes up 1.
    /// </summary>
    public int Thunder { get; private set; }

    /// <summary>
    /// VB6 <c>OverlayVisible</c>: the screen darkens while the class change window is open. Set when the server offers
    /// a class change; cleared when we may move again (VB6 cleared it when a class was picked, which is also when
    /// <c>SendNewClass</c> lets us move).
    /// </summary>
    public bool OverlayVisible { get; set; }

    /// <summary>VB6 game loop: the fade timer (every 30 ms), thunder rolls (with the weather step) and the overlay.</summary>
    public void Update(double elapsedMs)
    {
        var tick = Context.Tick;
        var state = Context.State;
        var session = state.Session;
        if (_fadeTimer < tick)
        {
            session.FadeAmount = StepFade(session.FadeType, session.FadeAmount);
            _fadeTimer = tick + 30;
        }

        if (_thunderTimer < tick)
        {
            var effects = state.Effects;
            if (effects.Weather == WeatherStorm)
            {
                // VB6 commented out "PlaySound Sound_Thunder"; the sound plays with each flash here.
                Thunder = RollThunder(effects.WeatherIntensity, _rand);
                if (Thunder == 1)
                {
                    Context.Sound.Play(ThunderSound);
                }
            }

            _thunderTimer = tick + MapRenderer.WeatherStepMs;
        }

        if (OverlayVisible && state.CanMove)
        {
            OverlayVisible = false;
        }
    }

    /// <summary>The thunder roll of VB6 <c>ProcessWeather</c>; 1 means a flash.</summary>
    public static int RollThunder(int intensity, Func<int, int, int> rand)
    {
        var range = rand(1, Math.Max(1, 1000 - (intensity * 2)));
        return rand(1, range);
    }

    /// <summary>VB6 <c>Render_Graphics</c>: "If DrawThunder = 1": a white flash at 160 alpha, once.</summary>
    public void DrawThunder()
    {
        if (Thunder == 1)
        {
            R.Fill(new Rectangle(0, 0, R.ScreenWidth, R.ScreenHeight), Rgba(255, 255, 255, 160));
            Thunder--;
        }
    }

    /// <summary>VB6 <c>DrawOverlay 150, 0, 0, 0</c> while <c>OverlayVisible</c>.</summary>
    public void DrawOverlay()
    {
        if (OverlayVisible)
        {
            R.Fill(new Rectangle(0, 0, R.ScreenWidth, R.ScreenHeight), Argb(150, 0, 0, 0));
        }
    }

    /// <summary>
    /// VB6: the dark screen and "YOU ARE DEAD" while we're dead (<c>TempPlayer(MyIndex).InDeath</c>). VB6 centred the
    /// text by the width of an empty string, so it started at the centre; it is centred properly here.
    /// </summary>
    public void DrawDeath()
    {
        var state = Context.State;
        if (state.Me is null || !state.Combat.Players[state.MyIndex].InDeath)
        {
            return;
        }

        const string text = "YOU ARE DEAD";
        R.Fill(new Rectangle(0, 0, R.ScreenWidth, R.ScreenHeight), Argb(100, 0, 0, 0));
        R.RenderText(text, (R.ScreenWidth / 2) - (R.TextWidth(text) / 2), (R.ScreenHeight / 2) - 6, VbColors.Red);
    }

    /// <summary>
    /// VB6 <c>FadeAmount</c> (the fader image at that alpha, see <see cref="SessionFeature.EffectFadeIn"/>) and
    /// <c>FlashTimer</c> (an opaque white screen for 150 ms after <see cref="SessionFeature.EffectFlash"/>).
    /// </summary>
    public void DrawFadeAndFlash()
    {
        var session = Context.State.Session;
        if (session.FadeAmount > 0)
        {
            R.RenderTexture(MiscTexture.Fade, 0, 0, 0, 0, R.ScreenWidth, R.ScreenHeight, 32, 32, Rgba(255, 255, 255, session.FadeAmount));
        }

        // The core stamps the flash with Environment.TickCount64.
        if (session.ScreenFlashUntil > Environment.TickCount64)
        {
            R.Fill(new Rectangle(0, 0, R.ScreenWidth, R.ScreenHeight), Color.White);
        }
    }
}
