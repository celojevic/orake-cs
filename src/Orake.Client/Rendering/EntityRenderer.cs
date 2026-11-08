namespace Orake.Client.Rendering;

/// <summary>
/// Everything on the map that moves or comes and goes: players, NPCs, pets, events, items, resources, projectiles,
/// animations, blood, names and bars, chat bubbles, action and boss messages, hover and target markers. Also runs the
/// per-frame movement and animation timers the VB6 game loop ran (<c>ProcessMovement</c>, <c>ProcessNpcMovement</c>).
/// </summary>
public sealed partial class EntityRenderer(ClientContext context)
{
    private ClientContext Context { get; } = context;

    /// <summary>Per-frame timers: walking offsets, animation frames, message lifetimes.</summary>
    public void Update(double elapsedMs)
    {
    }

    /// <summary>VB6 <c>DrawEvent</c> (drawn with the ground tiles).</summary>
    public void DrawEvent(int x, int y)
    {
    }

    public void DrawBlood()
    {
    }

    public void DrawMapItems()
    {
    }

    /// <summary>VB6 <c>DrawAnimation i, layer</c> for every animation instance on that layer (0 below, 1 above).</summary>
    public void DrawAnimations(int layer)
    {
    }

    /// <summary>Pets, players, NPCs and resources standing on row <paramref name="y"/> (VB6 draws row by row so lower rows overlap).</summary>
    public void DrawRow(int y)
    {
    }

    public void DrawProjectiles()
    {
    }

    /// <summary>VB6 <c>DrawBars</c>: HP/MP/cast bars over players and NPCs.</summary>
    public void DrawBars()
    {
    }

    /// <summary>VB6 <c>DrawHover</c> for the player or NPC under the mouse.</summary>
    public void DrawHovers()
    {
    }

    /// <summary>VB6 <c>DrawPlayerName</c>, <c>DrawPetName</c>, <c>DrawNpcName</c>.</summary>
    public void DrawNames()
    {
    }

    public void DrawChatBubbles()
    {
    }

    public void DrawActionMessages()
    {
    }

    public void DrawBossMessage()
    {
    }

    /// <summary>VB6 <c>DrawTarget</c> on our current target.</summary>
    public void DrawTarget()
    {
    }
}
