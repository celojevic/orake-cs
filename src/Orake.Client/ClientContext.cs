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

    /// <summary>Milliseconds since the client started; use for every timer (VB6 <c>GetTickCount</c>).</summary>
    public long Tick { get; set; }

    /// <summary>Screen pixel tile under the mouse (VB6 <c>CurX</c>/<c>CurY</c>).</summary>
    public int CursorTileX { get; set; }

    public int CursorTileY { get; set; }

    /// <summary>
    /// VB6 <c>HUDClose</c>: the minimap is shown (toggled by the minimap key and the button next to the bars;
    /// <c>Render_Graphics</c> drew the minimap when this is set and the map allows it).
    /// </summary>
    public bool HudClose { get; set; }

    /// <summary>A line for the client's log (console and <c>client.log</c>).</summary>
    public Action<string> Log { get; init; } = _ => { };
}
