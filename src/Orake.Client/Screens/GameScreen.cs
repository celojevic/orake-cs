using Microsoft.Xna.Framework;
using Orake.Client.Rendering;
using Orake.Client.Ui;

namespace Orake.Client.Screens;

/// <summary>The world (VB6 <c>frmMain</c> and <c>Render_Graphics</c>).</summary>
public sealed class GameScreen : IScreen
{
    private readonly ClientContext _context;

    public GameScreen(ClientContext context)
    {
        _context = context;
        Map = new MapRenderer(context);
        Entities = new EntityRenderer(context);
        Effects = new ScreenEffects(context);
        Hud = new Hud(context);
        context.Map = Map;
        context.Entities = Entities;
        context.Effects = Effects;
        context.Client.Events.MapLoaded += Map.OnMapLoaded;
        context.Client.Events.MapMusic += context.Sound.PlayMusic;
    }

    public MapRenderer Map { get; }

    public EntityRenderer Entities { get; }

    public ScreenEffects Effects { get; }

    public Hud Hud { get; }

    public void Update(GameTime time)
    {
        var elapsed = time.ElapsedGameTime.TotalMilliseconds;
        var state = _context.State;
        Hud.Update(elapsed);
        if (!state.GettingMap && state.Me is not null)
        {
            Hud.UpdateWorldInput(elapsed);
        }

        Entities.Update(elapsed);
        Map.Update(elapsed);
        Effects.Update(elapsed);
        _context.Camera.Update(state);
        var (tileX, tileY) = _context.Camera.ToTile(_context.Input.Mouse.X, _context.Input.Mouse.Y);
        _context.CursorTileX = tileX;
        _context.CursorTileY = tileY;
    }

    /// <summary>VB6 <c>Render_Graphics</c>, in the same order.</summary>
    public void Draw(GameTime time)
    {
        var state = _context.State;
        var r = _context.Renderer;
        r.Device.Clear(Color.Black);
        if (state.GettingMap || state.Me is null)
        {
            return;
        }

        var camera = _context.Camera;
        r.Begin();
        Map.DrawPanorama();
        for (var x = camera.ViewLeft; x <= camera.ViewRight; x++)
        {
            for (var y = camera.ViewTop; y <= camera.ViewBottom; y++)
            {
                if (Camera.IsValidMapPoint(state, x, y))
                {
                    Map.DrawGround(x, y);
                    Entities.DrawEvent(x, y);
                }
            }
        }

        Entities.DrawBlood();
        Entities.DrawMapItems();
        Entities.DrawAnimations(0);
        for (var y = 0; y <= state.Map.MaxY; y++)
        {
            Entities.DrawRow(y);
        }

        Entities.DrawProjectiles();
        Entities.DrawAnimations(1);
        for (var x = camera.ViewLeft; x <= camera.ViewRight; x++)
        {
            for (var y = camera.ViewTop; y <= camera.ViewBottom; y++)
            {
                if (Camera.IsValidMapPoint(state, x, y))
                {
                    Map.DrawFringe(x, y);
                }
            }
        }

        Map.DrawWeather();
        Map.DrawFog();
        Map.DrawTint();
        Entities.DrawBars();
        Entities.DrawHovers();
        Effects.DrawThunder();
        Entities.DrawNames();
        Entities.DrawChatBubbles();
        Entities.DrawActionMessages();
        Map.DrawNight();
        Effects.DrawOverlay();
        Entities.DrawBossMessage();
        Map.DrawMinimap();
        Entities.DrawTarget();
        Effects.DrawDeath();
        Hud.Draw();
        Effects.DrawFadeAndFlash();
        Hud.DrawCursor();
        r.End();
    }
}
