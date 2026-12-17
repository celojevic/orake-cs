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
        if (context.Options.DevSuite)
        {
            DevSuite = new DevSuite.DevSuiteHost(context, Hud);
            Orake.Client.DevSuite.Forms.Editors.Register(DevSuite);
            context.DevSuite = DevSuite;
        }
    }

    /// <summary>The DevSuite's menus and forms when running as the DevSuite.</summary>
    public DevSuite.DevSuiteHost? DevSuite { get; }

    public MapRenderer Map { get; }

    public EntityRenderer Entities { get; }

    public ScreenEffects Effects { get; }

    public Hud Hud { get; }

    public void Update(GameTime time)
    {
        var elapsed = time.ElapsedGameTime.TotalMilliseconds;
        var state = _context.State;
        DevSuite?.Update(elapsed);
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

        // Everyone walking is drawn (and the camera follows them) part of the way into their next walk tick, so
        // movement is smooth at any frame rate; the walk timer's own offsets are back once drawing is done.
        var camera = _context.Camera;
        using (Entities.SmoothMovement())
        {
            camera.Update(state);
            DrawWorld(state, r, camera);
        }

        camera.Update(state);
    }

    private void DrawWorld(Orake.Client.Core.State.ClientState state, Orake.Client.Graphics.Renderer r, Camera camera)
    {
        var p = r.Profiler;
        r.Begin();
        using (p.Section("Panorama")) Map.DrawPanorama();
        using (p.Section("Ground layers")) Map.DrawGroundLayers();

        // VB6 drew each event right after its tile's ground, so later tiles' ground could cover any part sticking
        // out of its own tile; now every event is on top of the ground.
        using (p.Section("Events"))
        {
            for (var x = camera.ViewLeft; x <= camera.ViewRight; x++)
            {
                for (var y = camera.ViewTop; y <= camera.ViewBottom; y++)
                {
                    if (Camera.IsValidMapPoint(state, x, y))
                    {
                        Entities.DrawEvent(x, y);
                    }
                }
            }
        }

        using (p.Section("Blood")) Entities.DrawBlood();
        using (p.Section("Map items")) Entities.DrawMapItems();
        using (p.Section("Animations (below)")) Entities.DrawAnimations(0);
        using (p.Section("Rows (players, NPCs, resources)"))
        {
            for (var y = 0; y <= state.Map.MaxY; y++)
            {
                Entities.DrawRow(y);
            }
        }

        using (p.Section("Projectiles")) Entities.DrawProjectiles();
        using (p.Section("Animations (above)")) Entities.DrawAnimations(1);
        using (p.Section("Fringe and roof layers")) Map.DrawFringeLayers();
        using (p.Section("Weather")) Map.DrawWeather();
        using (p.Section("Fog")) Map.DrawFog();
        using (p.Section("Tint")) Map.DrawTint();
        using (p.Section("Bars")) Entities.DrawBars();
        using (p.Section("Hovers")) Entities.DrawHovers();
        using (p.Section("Thunder")) Effects.DrawThunder();
        if (!_context.HideNames)
        {
            using (p.Section("Names")) Entities.DrawNames();
        }

        using (p.Section("Chat bubbles")) Entities.DrawChatBubbles();
        using (p.Section("Action messages")) Entities.DrawActionMessages();
        using (p.Section("Night")) Map.DrawNight();
        using (p.Section("Screen overlay")) Effects.DrawOverlay();
        using (p.Section("Boss message")) Entities.DrawBossMessage();
        using (p.Section("Minimap")) Map.DrawMinimap();
        using (p.Section("Target")) Entities.DrawTarget();
        using (p.Section("Death screen")) Effects.DrawDeath();
        if (DevSuite is not null)
        {
            using (p.Section("DevSuite marks")) DevSuite.DrawOverWorld(r);
        }

        using (p.Section("HUD")) Hud.Draw();
        using (p.Section("Fade and flash")) Effects.DrawFadeAndFlash();
        if (DevSuite is not null)
        {
            using (p.Section("DevSuite")) DevSuite.Draw(r);
        }

        using (p.Section("Cursor")) Hud.DrawCursor();
        r.End();
    }
}
