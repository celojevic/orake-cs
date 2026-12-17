using Orake.Client.Core.Features;
using Orake.Client.Graphics;
using Orake.Client.Input;
using Orake.Common.Game;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.Ui;

/// <summary>
/// The player's control of the character (VB6 <c>CheckKeys</c>/<c>CheckInputKeys</c>, <c>CheckMovement</c>,
/// <c>CanMove</c>, <c>CheckAttack</c>, <c>CheckMapGetItem</c>, the game half of <c>HandleKeyUp</c>, and the map part of
/// <c>HandleMouseDown</c>): movement with run/crawl and stamina, attacking, picking up, hotbar keys, targeting and map
/// clicks. The rules themselves are in <see cref="MovementRules"/>.
/// </summary>
/// <remarks>
/// Deliberate changes from VB6: the attack key is ignored while typing (VB6 polled it with <c>GetKeyState</c>, so typing
/// "f" in the chat attacked); the cancel-transform key sends before clearing the transform (VB6 cleared it first, so
/// its own check always answered "You are not currently transformed.").
/// </remarks>
public sealed class WorldInput(Hud hud)
{
    /// <summary>VB6 <c>PlayerStamina</c>'s maximum.</summary>
    public const int MaxStamina = 150;

    /// <summary>VB6 checked movement and attacks every 25 ms (<c>tmr25</c>).</summary>
    public const int CheckIntervalMs = 25;

    /// <summary>The map VB6 treated specially for projectile timing (Poison Wars).</summary>
    public const int PoisonWarsMap = 131;

    private double _checkTimer;
    private double _staminaTimer;
    private long _lastMoved;
    private long _lastAttack;
    private long _mapGetTimer;
    private long _petSpawnTimer;
    private Direction? _held;
    private bool _altDown;
    private bool _shiftDown;

    /// <summary>VB6 <c>PlayerStamina</c> (0-150): running uses it, it comes back when not running.</summary>
    public int Stamina { get; private set; } = MaxStamina;

    /// <summary>VB6 <c>Options.DisableAuto</c>: the attack key doesn't toggle one-press attack (set by the options window).</summary>
    public bool DisableAutoAttack { get; set; }

    /// <summary>VB6 <c>Threshold</c>, flipped by walking into a threshold tile (or the map editor's Roof button).</summary>
    public bool Threshold { get; set; }

    private ClientContext Context => hud.Context;

    private Core.State.ClientState State => hud.Context.State;

    private InputState Input => hud.Context.Input;

    private long Now => Environment.TickCount64;

    /// <summary>One frame of world input (called while the map is loaded).</summary>
    public void Update(double elapsedMs)
    {
        if (State.Me is not { } me)
        {
            return;
        }

        var keyboard = !Input.KeyboardCaptured;
        CheckInputKeys(keyboard);
        if (keyboard && hud.WindowKeysAllowed)
        {
            HandleGameKeyUp();
        }

        _checkTimer += elapsedMs;
        if (_checkTimer >= CheckIntervalMs)
        {
            _checkTimer = 0;
            if (State.CanMove)
            {
                CheckMovement();
                CheckAttack(spec: false, attackKeyAllowed: keyboard);
            }
        }

        // VB6 staminaTmr: running costs one point every 150 ms.
        _staminaTimer += elapsedMs;
        if (_staminaTimer >= 150)
        {
            _staminaTimer = 0;
            if (!State.Session.InCaptcha && me.Moving == MovementType.Running && Stamina > 0)
            {
                Stamina--;
            }
        }

        if (!Input.MouseHandled && !hud.HideGui)
        {
            if (Input.LeftClicked)
            {
                MapClick(MouseButton.Left);
            }

            if (Input.RightClicked)
            {
                MapClick(MouseButton.Right);
            }
        }
    }

    /// <summary>VB6 GameLoop <c>tmr1000</c>: stamina comes back two points a second when not running.</summary>
    public void OneSecondTick()
    {
        if (State.Me is { } me && me.Moving != MovementType.Running && Stamina < MaxStamina)
        {
            Stamina = Math.Min(MaxStamina, Stamina + 2);
        }
    }

    /// <summary>
    /// VB6 <c>CheckKeys</c> and <c>CheckInputKeys</c>: Shift and Alt, the pickup key, the held movement key (up, right,
    /// down, left: the first held wins and closes the right-click menu) and the rage key.
    /// </summary>
    private void CheckInputKeys(bool keyboard)
    {
        _held = null;
        var input = Input;
        _shiftDown = input.Shift;
        _altDown = input.Down(Microsoft.Xna.Framework.Input.Keys.LeftAlt) || input.Down(Microsoft.Xna.Framework.Input.Keys.RightAlt);
        if (!keyboard || hud.IsVisible(GuiWindowId.Captcha) || hud.IsVisible(GuiWindowId.ChangeName) || hud.TextFieldFocused)
        {
            return;
        }

        var keys = hud.Keys;
        if (KeyBindings.IsDown(input, keys.PickupKey))
        {
            hud.SetVisible(GuiWindowId.RightMenu, false);
            CheckMapGetItem();
        }

        (int[] Keys, Direction Dir)[] moves =
        [
            (keys.MoveUpKey, Direction.Up), (keys.MoveRightKey, Direction.Right),
            (keys.MoveDownKey, Direction.Down), (keys.MoveLeftKey, Direction.Left),
        ];
        foreach (var (bound, dir) in moves)
        {
            if (KeyBindings.IsDown(input, bound))
            {
                _held = dir;
                hud.SetVisible(GuiWindowId.RightMenu, false);
                return;
            }
        }

        if (KeyBindings.IsDown(input, keys.RageKey))
        {
            CheckAttack(spec: true);
        }
    }

    /// <summary>VB6 <c>CheckMovement</c>: steps when a direction is held and <see cref="CanMove"/> allows it, running or crawling by the keys held.</summary>
    private void CheckMovement()
    {
        if (_held is not { } direction || !CanMove(direction))
        {
            return;
        }

        var combat = State.Combat;
        combat.AutoAttack = false;
        if (State.Economy.InTrade > 0)
        {
            Context.Client.Trade.SendDeclineTrade();
        }

        var now = Now;
        if (_lastAttack > now || _lastMoved > now)
        {
            return;
        }

        var keys = hud.Keys;
        var sprint = KeyBindings.IsDown(Input, keys.SprintKey);
        var crawl = KeyBindings.IsDown(Input, keys.CrawlKey);
        var movement = sprint && !crawl ? (Stamina > 0 ? MovementType.Running : MovementType.Walking)
            : crawl && !sprint ? MovementType.Crawling
            : MovementType.Walking;
        Context.Client.World.Move(direction, movement);
        hud.PlaySound("footstep.wav");
        _lastMoved = now + 50;
    }

    /// <summary>
    /// VB6 <c>CanMove</c>: no moving while dead, frozen, stunned, casting, raging, walking already, in a shop, with a
    /// market text field or the change-name box open; walking closes the bank, currency box, market, news, tips,
    /// quest dialogue, market list/trade and recipe choice. Then <see cref="MovementRules.CheckStep"/> decides, sending
    /// the new direction when blocked or asking for the next map at the edge.
    /// </summary>
    private bool CanMove(Direction direction)
    {
        var state = State;
        var me = state.Me!;
        var combat = state.Combat;
        if (combat.Players[state.MyIndex].InDeath || me.IsFrozen || hud.TextFieldFocused || state.Session.InCaptcha
            || me.Moving != 0 || combat.SpellBuffer > 0 || combat.StunDuration > 0 || state.Economy.InShop > 0)
        {
            return false;
        }

        if (state.Economy.InBank)
        {
            state.Economy.InBank = false;
            hud.InChat = false;
            hud.SetVisible(GuiWindowId.Bank, false);
            hud.SetVisible(GuiWindowId.Currency, false);
        }

        if (hud.IsVisible(GuiWindowId.Currency))
        {
            hud.SetVisible(GuiWindowId.Currency, false);
            hud.InChat = false;
        }

        if (combat.InSpec != 0)
        {
            return false;
        }

        if (hud.IsVisible(GuiWindowId.Market) || hud.IsVisible(GuiWindowId.AddMarket))
        {
            hud.SetVisible(GuiWindowId.Market, false);
            hud.SetVisible(GuiWindowId.AddMarket, false);
            hud.Chat.Close();
            hud.InChat = false;
        }

        hud.SetVisible(GuiWindowId.News, false);
        hud.SetVisible(GuiWindowId.TipsAndTricks, false);
        if (hud.IsVisible(GuiWindowId.ChangeName))
        {
            return false;
        }

        if (hud.IsVisible(GuiWindowId.QuestDialogue))
        {
            hud.InChat = false;
            hud.SetVisible(GuiWindowId.QuestDialogue, false);
        }

        hud.SetVisible(GuiWindowId.MarketList, false);
        hud.SetVisible(GuiWindowId.MarketTrade, false);
        if (hud.ShowRecipeSelector)
        {
            hud.ShowRecipeSelector = false;
            hud.InChat = false;
        }

        var world = Context.Client.World;
        var check = MovementRules.CheckStep(state, direction, _altDown && !_shiftDown, () => Threshold = !Threshold, Context.CollisionDisabled);
        if (check.SendDir)
        {
            world.SendPlayerDir();
        }

        if (check.RequestNewMap)
        {
            void Go()
            {
                world.SendPlayerRequestNewMap();
                state.GettingMap = true;
                state.CanMove = false;
            }

            // VB6 MapEditorLeaveMap: the map editor asks whether to save before we leave the map.
            if (Context.DevSuite?.MapEditor?.LeavingMap(Go) != true)
            {
                Go();
            }
        }

        return check.CanMove;
    }

    /// <summary>
    /// VB6 <c>CheckAttack</c>: stops one-press attack when there is nothing to hit (<see cref="MovementRules.ShouldStopAutoAttack"/>),
    /// then attacks while the attack key is held, for the special attack, or with one-press attack on, at the
    /// weapon's speed. Ranged weapons hold movement for 1.5 s after a shot (0.2 s otherwise, and on Poison Wars).
    /// </summary>
    public void CheckAttack(bool spec, bool attackKeyAllowed = true)
    {
        var state = State;
        if (state.Me is not { } me || state.Combat.Players[state.MyIndex].InDeath || me.IsFrozen || state.Session.InCaptcha)
        {
            return;
        }

        var combat = state.Combat;
        if (combat.AutoAttack && MovementRules.ShouldStopAutoAttack(state))
        {
            combat.AutoAttack = false;
        }

        var attackKey = attackKeyAllowed && KeyBindings.IsDown(Input, hud.Keys.AttackKey);
        if (!attackKey && !spec && !combat.AutoAttack)
        {
            return;
        }

        var weapon = state.Items.Item(state.Items.EquipmentOf(state.MyIndex, EquipmentSlot.Weapon));
        if (!Context.Client.Combat.Attack(MovementRules.AttackSpeed(state), spec))
        {
            return;
        }

        var poisonWars = me.Map == PoisonWarsMap;
        if (!poisonWars && weapon is { Projectile: 1 })
        {
            // VB6 started the attack timer two seconds late for projectile weapons.
            combat.Players[state.MyIndex].AttackTimer += 2000;
        }

        _lastAttack = Now + (weapon is { Projectile: > 0 } && !poisonWars ? 1500 : 200);
    }

    /// <summary>VB6 <c>CheckMapGetItem</c>: picks up what is under us, at most every 250 ms, not while typing.</summary>
    private void CheckMapGetItem()
    {
        var state = State;
        if (state.Combat.Players[state.MyIndex].InDeath || state.Me!.IsFrozen || state.Session.InCaptcha)
        {
            return;
        }

        var now = Now;
        if (now > _mapGetTimer + 250 && hud.Chat.Text.Trim().Length == 0)
        {
            _mapGetTimer = now;
            Context.Client.Items.SendMapGetItem();
        }
    }

    /// <summary>
    /// VB6 <c>SendHotbarUse</c>: uses a hotbar slot; a pet whistle can only be used every five minutes
    /// (VB6 <c>PetSpawnTimer</c>). Spells are cast from our spell book by the core.
    /// </summary>
    public void UseHotbar(int slot)
    {
        var state = State;
        if (slot is < 1 or > MaxHotbar)
        {
            return;
        }

        var entry = state.Combat.Hotbar[slot];
        if (entry.Slot == 0)
        {
            return;
        }

        if (entry.SlotType == SpellFeature.HotbarItem && state.Items.Item(entry.Slot) is { Type: (byte)ItemType.Pet } && !TryStartPetSpawn())
        {
            return;
        }

        Context.Client.Spells.UseHotbar(slot);
    }

    /// <summary>
    /// VB6 <c>PetSpawnTimer</c>, shared by the hotbar and the inventory: a pet whistle can be used once every five
    /// minutes. Returns false (with VB6's battle message) while the pet is resting, else starts the wait.
    /// </summary>
    public bool TryStartPetSpawn()
    {
        if (_petSpawnTimer > Now)
        {
            hud.CreateBattleMsg("Your pet needs to rest a while longer!", ChatColor.BrightRed);
            return false;
        }

        _petSpawnTimer = Now + 300_000;
        return true;
    }

    /// <summary>
    /// The game half of VB6 <c>HandleKeyUp</c> (keys act when released): one-press attack, the minimap, cancelling a
    /// transformation, targeting the nearest player, and the hotbar keys.
    /// </summary>
    private void HandleGameKeyUp()
    {
        var input = Input;
        var keys = hud.Keys;
        var state = State;
        if (KeyBindings.WasReleased(input, keys.AttackKey))
        {
            state.Combat.AutoAttack = !DisableAutoAttack && !state.Combat.AutoAttack;
        }
        else if (DisableAutoAttack)
        {
            state.Combat.AutoAttack = false;
        }

        if (KeyBindings.WasReleased(input, keys.MinimapKey))
        {
            Context.HudClose = !Context.HudClose;
        }

        if (KeyBindings.WasReleased(input, keys.CancelTransformKey))
        {
            Context.Client.Combat.SendCancelTransform();
            state.Me!.Transformed = 0;
        }

        if (KeyBindings.WasReleased(input, keys.TargetKey) && NearestPlayer(state) is var nearest and > 0)
        {
            Context.Client.Combat.SendTarget(nearest);
        }

        if (!hud.IsVisible(GuiWindowId.Currency) && !hud.IsVisible(GuiWindowId.AddMarket))
        {
            for (var i = 1; i <= MaxHotbar; i++)
            {
                if (KeyBindings.WasReleased(input, keys.HotbarKey[i]))
                {
                    UseHotbar(i);
                }
            }
        }
    }

    /// <summary>VB6 <c>HandleKeyUp</c>'s target key: the closest visible player on our map, not in our party, within 10 tiles.</summary>
    public static int NearestPlayer(Core.State.ClientState state)
    {
        if (state.Me is not { } me)
        {
            return 0;
        }

        for (var range = 1; range <= 10; range++)
        {
            for (var i = 1; i <= MaxPlayers; i++)
            {
                var other = state.Players[i];
                if (i == state.MyIndex || !other.IsPlaying || other.Invisible || other.Map != me.Map)
                {
                    continue;
                }

                if (Array.IndexOf(state.Party.Members, i, 1) >= 0)
                {
                    continue;
                }

                if (MovementRules.IsInRange(range, me.X, me.Y, other.X, other.Y))
                {
                    return i;
                }
            }
        }

        return 0;
    }

    /// <summary>
    /// The map part of VB6 <c>HandleMouseDown</c>: a left click targets what is on the tile (<c>PlayerSearch</c>; with
    /// the wiki keys held on a resource it opens its wiki page); a right click warps staff there with Shift, else
    /// sends our pet, and on the targeted player opens the right-click menu.
    /// </summary>
    private void MapClick(MouseButton button)
    {
        var state = State;
        var (x, y) = (Context.CursorTileX, Context.CursorTileY);
        var inBounds = x >= 0 && y >= 0 && x <= state.Map.MaxX && y <= state.Map.MaxY;
        var keys = hud.Keys;
        if (button == MouseButton.Left)
        {
            PlayerSearch(x, y);

            // VB6 required both wiki keys (Shift and Alt by default).
            if (inBounds && KeyBindings.IsDown(Input, keys.WikiKey[1]) && KeyBindings.IsDown(Input, keys.WikiKey[2])
                && state.Map.Tiles[x, y].Type == (byte)TileType.Resource && state.Map.Tiles[x, y].Data1 is >= 1 and <= MaxResources and var resource)
            {
                hud.OpenUrl("https://orake.fandom.com/wiki/" + state.Resources[resource].Name.Trim().Replace(' ', '_'));
            }

            return;
        }

        if (_shiftDown)
        {
            if (state.Me!.Access >= (byte)AccessLevel.Mapper && inBounds)
            {
                Context.Client.Admin.SendAdminWarp(x, y);
            }
        }
        else if (state.Me!.Pet.Alive && inBounds)
        {
            Context.Client.Pets.SendPetMove(x, y);
        }

        var combat = state.Combat;
        if (combat.TargetType == TargetType.Player && combat.Target is >= 1 and <= MaxPlayers)
        {
            var target = state.Players[combat.Target];
            if (target.X == x && target.Y == y)
            {
                hud.SetVisible(GuiWindowId.RightMenu, true);
            }
        }
    }

    /// <summary>
    /// VB6 <c>PlayerSearch</c>: asks the server to target what is on a tile. An NPC there sends its frame size (always
    /// 32x32 in VB6's arithmetic); an NPC whose sprite doesn't exist cancels the search, as in VB6.
    /// </summary>
    private void PlayerSearch(int x, int y)
    {
        var state = State;
        if (x < 0 || y < 0 || x > state.Map.MaxX || y > state.Map.MaxY)
        {
            return;
        }

        var size = 0;
        var textures = Context.Renderer.Textures;
        var spriteCount = textures.HasArt ? textures.Count(TextureSet.Character) : int.MaxValue;
        for (var i = 1; i <= MaxMapNpcs - 1; i++)
        {
            var npc = state.MapNpcs[i];
            if (npc.Num is < 1 or > MaxNpcs || npc.X != x || npc.Y != y)
            {
                continue;
            }

            var sprite = state.Npcs[npc.Num].Sprite;
            if (sprite < 1 || sprite > spriteCount)
            {
                return;
            }

            size = 32;
        }

        Context.Client.Combat.SendSearch(x, y, size, size);
    }
}
