using Orake.Client.Audio;
using Orake.Client.Core;
using Orake.Client.Core.State;
using Orake.Client.Graphics;
using Orake.Client.Input;
using Orake.Client.Rendering;

namespace Orake.Client;

/// <summary>Everything the screens and components share: the network client, drawing, input, camera, sound.</summary>
public sealed class ClientContext
{
    public ClientContext(ClientOptions options, GameClient client, Renderer renderer, InputState input, SoundPlayer sound)
    {
        Options = options;
        Client = client;
        Renderer = renderer;
        Input = input;
        Sound = sound;
    }

    public ClientOptions Options { get; }

    public GameClient Client { get; }

    public ClientState State => Client.State;

    public Renderer Renderer { get; }

    public InputState Input { get; }

    public SoundPlayer Sound { get; }

    public Camera Camera { get; } = new();

    /// <summary>
    /// Milliseconds since the client started, for the front end's own timers. Times stored by the client core (attack,
    /// flash, chat bubble, blood stamps ...) use <see cref="Environment.TickCount64"/>; compare those with that clock.
    /// </summary>
    public long Tick { get; set; }

    /// <summary>Screen pixel tile under the mouse (VB6 <c>CurX</c>/<c>CurY</c>).</summary>
    public int CursorTileX { get; set; }

    public int CursorTileY { get; set; }

    /// <summary>The world's map renderer (minimap and night switches live here), set by the game screen.</summary>
    public MapRenderer? Map { get; set; }

    /// <summary>The world's entity renderer (name display, crawl key), set by the game screen.</summary>
    public EntityRenderer? Entities { get; set; }

    /// <summary>The DevSuite's menus and editor forms (<see cref="ClientOptions.DevSuite"/>), set by the game screen.</summary>
    public DevSuite.DevSuiteHost? DevSuite { get; set; }

    /// <summary>DevSuite client tool: player and NPC names aren't drawn (VB6 <c>hideNames</c>).</summary>
    public bool HideNames { get; set; }

    /// <summary>DevSuite client tool: our steps aren't checked against the map (VB6 <c>CollisionDisabled</c>).</summary>
    public bool CollisionDisabled { get; set; }

    /// <summary>VB6 <c>InMapEditor</c>: the DevSuite map editor is open (resources draw as cut down).</summary>
    public bool InMapEditor { get; set; }

    /// <summary>Whole-screen effects (overlay), set by the game screen.</summary>
    public ScreenEffects? Effects { get; set; }

    /// <summary>
    /// VB6 <c>HUDClose</c>: the minimap is shown (toggled by the minimap key and the button next to the bars;
    /// <c>Render_Graphics</c> drew the minimap when this is set and the map allows it).
    /// </summary>
    public bool HudClose { get; set; }

    /// <summary>A line for the client's log (console and <c>client.log</c>).</summary>
    public Action<string> Log { get; init; } = _ => { };
}
