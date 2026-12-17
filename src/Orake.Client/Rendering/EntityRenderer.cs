using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Orake.Client.Core.State;
using Orake.Client.Graphics;
using Orake.Common.Game;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.Rendering;

/// <summary>
/// Everything on the map that moves or comes and goes: players, NPCs, pets, events, items, resources, projectiles,
/// animations, blood, names and bars, chat bubbles, action and boss messages, hover and target markers. Also runs the
/// per-frame movement and animation timers the VB6 game loop ran (<c>ProcessMovement</c>, <c>ProcessNpcMovement</c>).
/// </summary>
/// <remarks>
/// Timers use <see cref="Environment.TickCount64"/> rather than <see cref="ClientContext.Tick"/>: the core stamps
/// attacks, flashes, blood, chat bubbles and the boss message with it (as VB6 used <c>GetTickCount64</c>), and the
/// renderer compares against those stamps.
/// </remarks>
public sealed partial class EntityRenderer
{
    private const int PicX = 32, PicY = 32;

    private readonly SpriteAnimation[] _playerAnim = NewAnimations(MaxPlayers);
    private readonly SpriteAnimation[] _npcAnim = NewAnimations(MaxMapNpcs);
    private readonly SpriteAnimation[] _petAnim = NewAnimations(MaxPlayers);
    private double _walkClock;
    private double _animClock;
    private double _barClock;
    private int _myLastX = -1, _myLastY = -1;
    private int _eventAnimFrame;
    private long _eventAnimTimer;

    public EntityRenderer(ClientContext context)
    {
        Context = context;
        IsCrawlKeyDown = () => context.Input.Down(Keys.LeftAlt) || context.Input.Down(Keys.RightAlt);
        var client = context.Client;
        client.Chat.ActionMessageShown += m => ActionMessages.Create(m.Message, (int)m.Color, m.Type, m.X, m.Y, Now);
        client.Animations.AnimationStarted += a => PlayMapSound(SoundEntityAnimation, a.Animation);
        client.Session.MapSoundPlayed += s => PlayMapSound(s.EntityType, s.EntityNum);
        client.World.MapChanging += OnMapChanging;
    }

    private ClientContext Context { get; }

    private ClientState State => Context.State;

    private Renderer R => Context.Renderer;

    private Camera Cam => Context.Camera;

    private static long Now => Environment.TickCount64;

    /// <summary>Floating map text (VB6 <c>ActionMsg()</c>), fed by the ActionMsg packet.</summary>
    public ActionMessages ActionMessages { get; } = new();

    /// <summary>VB6 <c>Options.usernameon</c>: draw player names, guild tags and the items beside the name.</summary>
    public bool ShowPlayerNames { get; set; } = true;

    /// <summary>
    /// VB6 <c>GetAsyncKeyState(Controls.CrawlKey)</c>: while held, item names show on the ground. The default crawl key
    /// is Alt; the keybind code can replace this.
    /// </summary>
    public Func<bool> IsCrawlKeyDown { get; set; }

    /// <summary>VB6 <c>TutType</c>/<c>TutIndex</c> (1 NPC, 2 resource, 3 item): the tutorial marks this NPC, resource or item.</summary>
    public int TutorialType { get; set; }

    public int TutorialIndex { get; set; }

    private static SpriteAnimation[] NewAnimations(int max)
    {
        var array = new SpriteAnimation[max + 1];
        for (var i = 0; i < array.Length; i++)
        {
            array[i] = new SpriteAnimation();
        }

        return array;
    }

    private void OnMapChanging()
    {
        ActionMessages.ClearAll();
        State.Visuals.Projectiles.Clear();
    }

    /// <summary>
    /// Per-frame timers, the parts of VB6 <c>GameLoop</c> that drive what is drawn: the 30 ms walk timer
    /// (<c>ProcessMovement</c>, <c>ProcessPetMovement</c>, <c>ProcessNpcMovement</c>), the 25 ms animation timer
    /// (<c>CheckAnimInstance</c>), the 20 ms elastic bars (<c>SetBarWidth</c>) and projectile flight.
    /// </summary>
    public void Update(double elapsedMs)
    {
        if (State.Me is null)
        {
            return;
        }

        State.Visuals.BloodSpriteCount = Math.Max(1, R.Textures.Get(MiscTexture.Blood).Width / 32);
        PlayFootstep();

        // Catch up at most a quarter second, so a long stall doesn't fast-forward everything.
        _walkClock = Math.Min(_walkClock + elapsedMs, 250);
        while (_walkClock >= EntityRules.WalkIntervalMs)
        {
            _walkClock -= EntityRules.WalkIntervalMs;
            ProcessMovements();
        }

        _animClock = Math.Min(_animClock + elapsedMs, 250);
        while (_animClock >= 25)
        {
            _animClock -= 25;
            for (var i = 1; i <= CombatVisuals.RingSize; i++)
            {
                CheckAnimInstance(i);
            }
        }

        _barClock = Math.Min(_barClock + elapsedMs, 250);
        while (_barClock >= 20)
        {
            _barClock -= 20;
            UpdateBars();
        }

        UpdateProjectiles(elapsedMs);
    }

    /// <summary>
    /// VB6 <c>CheckMovement</c> played <c>footstep.wav</c> each time we stepped. Our steps are started by the input
    /// code through <c>World.Move</c> (which moves us a tile and sets the offset a tile back), so the sound plays here
    /// when that happens.
    /// </summary>
    private void PlayFootstep()
    {
        var me = State.Me!;
        var stepped = _myLastX >= 0 && (me.X != _myLastX || me.Y != _myLastY) && me.Moving != 0
            && Math.Abs(me.XOffset) + Math.Abs(me.YOffset) == PicX;
        if (stepped)
        {
            Context.Sound.Play("footstep.wav");
        }

        _myLastX = me.X;
        _myLastY = me.Y;
    }

    /// <summary>
    /// Until disposed, the moving players, pets and NPCs hold the offsets to draw them at (see
    /// <see cref="EntityRules.DrawnOffset"/>), so everything drawn from them (sprites, names, bars, the camera) moves
    /// every frame. Disposing puts the walk timer's offsets back; the game logic never sees the drawn ones.
    /// </summary>
    public IDisposable SmoothMovement()
    {
        var fraction = _walkClock / EntityRules.WalkIntervalMs;
        var saved = new List<(Action<int, int> Set, int X, int Y)>();

        void Smooth(MovementType moving, int pixels, int x, int y, Action<int, int> set)
        {
            if (moving == 0 || (x == 0 && y == 0))
            {
                return;
            }

            saved.Add((set, x, y));
            set(EntityRules.DrawnOffset(x, pixels, fraction), EntityRules.DrawnOffset(y, pixels, fraction));
        }

        for (var i = 1; i <= PlayerHighIndex; i++)
        {
            var player = State.Players[i];
            if (!player.IsPlaying)
            {
                continue;
            }

            Smooth(player.Moving, EntityRules.PlayerStepPixels(player.Moving), player.XOffset, player.YOffset,
                (x, y) => { player.XOffset = x; player.YOffset = y; });
            var pet = player.Pet;
            if (pet.Alive && pet.Moving == MovementType.Walking)
            {
                Smooth(pet.Moving, EntityRules.PetStepPixels, pet.XOffset, pet.YOffset, (x, y) => { pet.XOffset = x; pet.YOffset = y; });
            }
        }

        var npcs = State.MapNpcs;
        for (var i = 1; i <= npcs.HighIndex; i++)
        {
            var npc = npcs[i];
            if (npc.Moving == MovementType.Walking)
            {
                Smooth(npc.Moving, EntityRules.NpcStepPixels, npc.XOffset, npc.YOffset, (x, y) => { npc.XOffset = x; npc.YOffset = y; });
            }
        }

        return new Restore(saved);
    }

    private sealed class Restore(List<(Action<int, int> Set, int X, int Y)> saved) : IDisposable
    {
        public void Dispose()
        {
            foreach (var (set, x, y) in saved)
            {
                set(x, y);
            }

            saved.Clear();
        }
    }

    /// <summary>One tick of the VB6 walk timer.</summary>
    private void ProcessMovements()
    {
        var high = PlayerHighIndex;
        for (var i = 1; i <= high; i++)
        {
            var player = State.Players[i];
            if (!player.IsPlaying)
            {
                continue;
            }

            // VB6 ProcessMovement.
            EntityRules.Advance(player.Dir, EntityRules.PlayerStepPixels(player.Moving), ref player.XOffset, ref player.YOffset,
                ref player.Moving, _playerAnim[i]);

            // VB6 ProcessPetMovement: pets only animate walking.
            var pet = player.Pet;
            if (pet.Alive && pet.Moving == MovementType.Walking)
            {
                EntityRules.Advance(pet.Dir, EntityRules.PetStepPixels, ref pet.XOffset, ref pet.YOffset, ref pet.Moving, _petAnim[i]);
            }
        }

        // VB6 ProcessNpcMovement: only walking is animated.
        var npcs = State.MapNpcs;
        for (var i = 1; i <= npcs.HighIndex; i++)
        {
            var npc = npcs[i];
            if (npc.Moving == MovementType.Walking)
            {
                EntityRules.Advance(npc.Dir, EntityRules.NpcStepPixels, ref npc.XOffset, ref npc.YOffset, ref npc.Moving, _npcAnim[i]);
            }
        }
    }

    /// <summary>The highest player slot to loop over (VB6 <c>Player_HighIndex</c>), always including ours.</summary>
    private int PlayerHighIndex => Math.Clamp(Math.Max(State.PlayerHighIndex, State.MyIndex), 0, MaxPlayers);

    /// <summary>VB6 <c>IsPlaying(i) And GetPlayerMap(i) = GetPlayerMap(MyIndex)</c>.</summary>
    private bool IsOnMyMap(int index) =>
        index is >= 1 and <= MaxPlayers && State.Players[index].IsPlaying && State.Me is { } me && State.Players[index].Map == me.Map;

    /// <summary>Staff see invisible players (VB6 <c>GetPlayerAccess(MyIndex) &gt; 0</c>).</summary>
    private bool CanSeeInvisible => State.Me is { Access: > 0 };

    /// <summary>VB6 <c>DrawEvent</c> (drawn with the ground tiles).</summary>
    public void DrawEvent(int x, int y)
    {
        var map = State.Map;
        if (x < 0 || x > map.MaxX || y < 0 || y > map.MaxY)
        {
            return;
        }

        var tile = map.Tiles[x, y];
        var index = tile.Data1;
        if (tile.Type != (byte)TileType.Event || index is < 1 or > MaxEvents)
        {
            return;
        }

        var evt = State.Events.Definitions[index];
        int sprite;
        if (evt.Animated == 1)
        {
            // One shared frame for all animated events, 0-1-2 every 400 ms (VB6 eventAnimFrame).
            if (_eventAnimTimer < Now)
            {
                _eventAnimFrame = (_eventAnimFrame + 1) % 3;
                _eventAnimTimer = Now + 400;
            }

            sprite = evt.Graphic[_eventAnimFrame];
        }
        else
        {
            var graphic = State.Events.Graphics[index];
            sprite = graphic < evt.Graphic.Length ? evt.Graphic[graphic] : 0;
        }

        if (Tex(TextureSet.Event, sprite) is not { } texture)
        {
            return;
        }

        var px = (x * PicX) - EntityRules.VbLong(texture.Width / 2.0) + 16;
        var py = (y * PicY) - texture.Height + 32;
        R.RenderTexture(texture, Cam.ToScreenX(px), Cam.ToScreenY(py), 0, 0, texture.Width, texture.Height, texture.Width, texture.Height);
    }

    /// <summary>Pets, players, NPCs and resources standing on row <paramref name="y"/> (VB6 draws row by row so lower rows overlap).</summary>
    /// <remarks>As in VB6, a pet is drawn on its owner's row, just before its owner.</remarks>
    public void DrawRow(int y)
    {
        if (HasAny(TextureSet.Character))
        {
            for (var i = 1; i <= PlayerHighIndex; i++)
            {
                if (!IsOnMyMap(i) || State.Players[i].Y != y)
                {
                    continue;
                }

                var player = State.Players[i];
                if (player.Pet.Alive)
                {
                    DrawPet(i);
                }

                if (State.Combat.Players[i].InDeath)
                {
                    DrawBone(i);
                }
                else if (!player.Invisible || CanSeeInvisible)
                {
                    DrawPlayer(i);
                }
            }

            for (var i = 1; i <= State.MapNpcs.HighIndex; i++)
            {
                if (State.MapNpcs[i].Y == y)
                {
                    DrawNpc(i);
                }
            }
        }

        var resources = State.MapResources;
        if (HasAny(TextureSet.Resource) && resources.Initialized)
        {
            for (var i = 1; i <= resources.Count && i < resources.Nodes.Length; i++)
            {
                if (resources.Nodes[i].Y == y)
                {
                    DrawMapResource(i);
                }
            }
        }
    }

    // ---- Texture helpers ----

    /// <summary>
    /// VB6 checked <c>n &lt; 1 Or n &gt; NumX</c> before drawing. Without the game's art every number has a
    /// placeholder, so everything referenced is drawn.
    /// </summary>
    private bool HasTexture(TextureSet set, int number) =>
        number >= 1 && (number <= R.Textures.Count(set) || !R.Textures.HasArt);

    /// <summary>VB6 <c>NumX &gt; 0</c>.</summary>
    private bool HasAny(TextureSet set) => R.Textures.Count(set) > 0 || !R.Textures.HasArt;

    private GameTexture? Tex(TextureSet set, int number) => HasTexture(set, number) ? R.Textures.Get(set, number) : null;

    /// <summary>VB6 <c>D3DColorRGBA(r, g, b, a)</c> as a premultiplied tint (the textures are premultiplied).</summary>
    private static Color Rgba(int r, int g, int b, int a)
    {
        a = Math.Clamp(a, 0, 255);
        return new Color(Math.Clamp(r, 0, 255) * a / 255, Math.Clamp(g, 0, 255) * a / 255, Math.Clamp(b, 0, 255) * a / 255, a);
    }

    // ---- Sounds ----

    private const int SoundEntityAnimation = 1, SoundEntityItem = 2, SoundEntityNpc = 3, SoundEntityResource = 4, SoundEntitySpell = 5;

    /// <summary>
    /// VB6 <c>PlayMapSound</c>: the sound of an animation, item, NPC, resource or spell. VB6 worked out a volume from
    /// the distance to the tile but never applied it, so sounds play at full volume.
    /// </summary>
    private void PlayMapSound(int entityType, int entityNum)
    {
        if (entityNum <= 0)
        {
            return;
        }

        var sound = entityType switch
        {
            SoundEntityAnimation when entityNum <= MaxAnimations => State.Animations[entityNum].Sound,
            SoundEntityItem when entityNum <= MaxItems => State.Items.Definitions[entityNum].Sound,
            SoundEntityNpc when entityNum <= MaxNpcs => State.Npcs[entityNum].Sound,
            SoundEntityResource when entityNum <= MaxResources => State.Resources[entityNum].Sound,
            SoundEntitySpell when entityNum <= MaxSpells => State.Spells[entityNum].Sound,
            _ => null,
        };

        sound = sound?.TrimEnd('\0').Trim();
        if (!string.IsNullOrEmpty(sound) && sound != "None.")
        {
            Context.Sound.Play(sound);
        }
    }
}
