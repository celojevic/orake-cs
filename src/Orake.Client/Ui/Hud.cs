using System.Diagnostics;
using Microsoft.Xna.Framework;
using Orake.Client.Graphics;
using Orake.Client.Input;
using Orake.Client.Ui.Windows;
using Orake.Common.Game;
using Orake.Client.Platform;

namespace Orake.Client.Ui;

/// <summary>
/// The in-game interface (VB6 <c>DrawGUI</c> and the mouse/keyboard handling in <c>modInput</c>/<c>frmMain</c>): chat,
/// bars, hotbar, menus and every window. Input is handled before the world so the GUI gets clicks first.
/// <para>
/// Windows are <see cref="HudWindow"/>s registered by <see cref="GuiWindowId"/>; the HUD keeps VB6's fixed order for
/// drawing (<see cref="WindowDrawOrder"/>) and for the mouse (window number order, like VB6 <c>HandleMouseDown</c>).
/// Windows that nobody has registered still have a <see cref="GuiLayout"/> entry; when visible they swallow clicks,
/// as VB6's <c>Case Else: Exit Sub</c> did.
/// </para>
/// </summary>
public sealed partial class Hud
{
    /// <summary>VB6 <c>Sound_ButtonHover</c> and <c>Sound_ButtonClick</c>.</summary>
    public const string SoundButtonHover = "Cursor1.wav", SoundButtonClick = "Decision1.wav";

    /// <summary>How close in time two clicks must be to count as a double click (VB6 got <c>Form_DblClick</c> from Windows).</summary>
    public const int DoubleClickMs = 500;

    /// <summary>The windows drawn in the chat box's place while <see cref="InChat"/> (VB6 <c>DrawGUI</c>'s <c>Else</c> branch).</summary>
    public static readonly GuiWindowId[] ChatAreaDrawOrder =
        [GuiWindowId.ChangeName, GuiWindowId.Currency, GuiWindowId.EventChat, GuiWindowId.QuestDialogue, GuiWindowId.RecipeSelector];

    /// <summary>
    /// The VB6 forms shown as in-game windows, drawn after the whole HUD (also while <see cref="HideGui"/>, as the
    /// forms were separate windows). They handle their own input in <see cref="HudWindow.Update"/>.
    /// </summary>
    public static readonly GuiWindowId[] FormDrawOrder =
        [GuiWindowId.GuildAdmin, GuiWindowId.DeathMatch, GuiWindowId.MapReport, GuiWindowId.AdminPanel, GuiWindowId.Video];

    /// <summary>
    /// The windows in VB6 <c>DrawGUI</c> order, after the bars, party frames and map name. The captcha (a separate
    /// form in VB6) is drawn last.
    /// </summary>
    public static readonly GuiWindowId[] WindowDrawOrder =
    [
        GuiWindowId.News, GuiWindowId.Hotbar, GuiWindowId.MarketList, GuiWindowId.MarketTrade, GuiWindowId.Inventory,
        GuiWindowId.Spells, GuiWindowId.Character, GuiWindowId.Options, GuiWindowId.QuestLog, GuiWindowId.RightMenu,
        GuiWindowId.Menu, GuiWindowId.Shop, GuiWindowId.Bank, GuiWindowId.Trade, GuiWindowId.Dialogue, GuiWindowId.Market,
        GuiWindowId.AddMarket, GuiWindowId.NewClass, GuiWindowId.Guild, GuiWindowId.TipsAndTricks, GuiWindowId.Friends,
        GuiWindowId.Pet, GuiWindowId.Captcha,
    ];

    /// <summary>
    /// VB6's input order for typed text: market fields first, then currency, add-market and change-name boxes. The
    /// captcha (a VB6 form with its own text box) comes last.
    /// </summary>
    private static readonly GuiWindowId[] TextInputOrder =
        [GuiWindowId.MarketList, GuiWindowId.MarketTrade, GuiWindowId.Currency, GuiWindowId.AddMarket, GuiWindowId.ChangeName, GuiWindowId.Captcha];

    private readonly HudWindow?[] _windows = new HudWindow?[GuiLayout.WindowCount];
    private readonly List<HudForm> _forms = [];
    private int _lastButtonSound;
    private long _lastLeftClick = -DoubleClickMs;
    private Point _lastLeftClickAt;
    private double _pingTimer;
    private double _fpsTimer;
    private int _frames;

    public Hud(ClientContext context)
    {
        Context = context;
        var r = context.Renderer;
        Layout = new GuiLayout(r.ScreenWidth, r.ScreenHeight);
        Keys = KeyBindings.LoadOrCreate(KeyBindings.DefaultPath);
        ChatText = new ChatBuffer(r.TextWidth);
        Commands = new ChatCommands(context.Client);
        World = new WorldInput(this);

        var client = context.Client;
        client.Chat.ChatLineAdded += line => ChatText.Add(line.Text, line.Color);
        client.Chat.BattleMessage += CreateBattleMsg;
        client.Spells.Notice += text => CreateBattleMsg(text, ChatColor.BrightRed);
        client.Combat.Notice += text => AddText(text, ChatColor.Red); // VB6 SendCancelTransform's AddText
        Commands.BattleMessage += CreateBattleMsg;
        Commands.OpenUrl += OpenUrl;
        Commands.BugReportRequested += RequestBugReport;
        Commands.DrawCallsRequested += argument =>
        {
            var profiler = Context.Renderer.Profiler;
            if (argument == "frame")
            {
                profiler.Enabled = true;
                profiler.CaptureNextFrame();
                return;
            }

            profiler.Overlay = !profiler.Overlay;
            profiler.Enabled = profiler.Overlay || Context.Options.ProfileDraws;
            profiler.Reset();
        };
        client.Events.SecondElapsed += () => World.OneSecondTick();
        client.Quests.QuestCompleted += QuestCompleted;

        Chat = new ChatWindow(this);
        Register(Chat);
        Register(new HotbarWindow(this));
        Register(new MenuWindow(this));
        Bars = new BarsWindow(this);
        Register(Bars);
        Register(new PartyWindow(this));
        Register(new RightMenuWindow(this));
        Register(new TipsAndTricksWindow(this));
        Register(new InventoryWindow(this));
        Register(new SpellsWindow(this));
        Register(new CharacterWindow(this));
        Register(new OptionsWindow(this));
        Register(new QuestLogWindow(this));
        Register(new GuildWindow(this));
        Register(new PetWindow(this));
        Register(new FriendsWindow(this));
        Register(new ShopWindow(this));
        Register(new BankWindow(this));
        Register(new TradeWindow(this));
        Register(new EventChatWindow(this));
        Register(new QuestDialogueWindow(this));

        // W3: market, crafting and the VB6 forms.
        var market = new MarketSession();
        Register(new MarketWindow(this));
        Register(new AddMarketWindow(this));
        Register(new MarketListWindow(this, market));
        Register(new MarketTradeWindow(this, market));
        Register(new RecipeSelectorWindow(this));
        Register(new AdminPanelWindow(this));
        Register(new MapReportWindow(this));
        Register(new DeathMatchWindow(this));
        Register(new GuildAdminWindow(this));
        Register(new VideoWindow(this));

        // W1: the player's own windows and small dialogs.
        Register(new CurrencyWindow(this));
        Register(new ChangeNameWindow(this));
        Register(new DialogueWindow(this));
        Register(new NewClassWindow(this));
        Register(new NewsWindow(this));
        Register(new CaptchaWindow(this));
        var keybinds = new KeybindEditorForm(this);
        RegisterForm(keybinds);
        KeybindEditorRequested += keybinds.Show;
        var bugReport = new BugReportForm(this);
        RegisterForm(bugReport);
        BugReportRequested += bugReport.Show;
    }

    public ClientContext Context { get; }

    /// <summary>VB6 <c>GUIWindow()</c> and <c>Buttons()</c>.</summary>
    public GuiLayout Layout { get; }

    /// <summary>VB6 <c>Controls</c> (modKeybinds), loaded from <see cref="KeyBindings.DefaultPath"/>.</summary>
    public KeyBindings Keys { get; }

    /// <summary>The chat box lines (VB6 <c>ChatTextBuffer</c>).</summary>
    public ChatBuffer ChatText { get; }

    /// <summary>The chat line parser (VB6 <c>HandleKeyPresses</c>' commands) and the chat channel.</summary>
    public ChatCommands Commands { get; }

    /// <summary>Movement, attack, hotbar keys and map clicks.</summary>
    public WorldInput World { get; }

    public ChatWindow Chat { get; }

    public BarsWindow Bars { get; }

    /// <summary>VB6 <c>GlobalX</c>/<c>GlobalY</c>: the mouse in logical screen pixels.</summary>
    public Point Mouse => Context.Input.Mouse;

    /// <summary>VB6 <c>chatOn</c>: the chat line is open for typing.</summary>
    public bool ChatOn => Chat.ChatOn;

    /// <summary>VB6 <c>inChat</c>: another window (currency, dialogue, quest dialogue...) occupies the chat box's place.</summary>
    public bool InChat { get; set; }

    /// <summary>VB6 <c>hideGUI</c> (the GUI key): nothing of the HUD is drawn or clickable.</summary>
    public bool HideGui { get; set; }

    /// <summary>VB6 <c>DragInvSlotNum</c>: the inventory slot being dragged (0 = none). Cleared on every mouse up.</summary>
    public int DragInvSlot { get; set; }

    /// <summary>VB6 <c>DragBankSlotNum</c>.</summary>
    public int DragBankSlot { get; set; }

    /// <summary>VB6 <c>DragSpell</c>: the spell book slot being dragged.</summary>
    public int DragSpell { get; set; }

    /// <summary>VB6 <c>ShowRecipeSelector</c>: the <see cref="GuiWindowId.RecipeSelector"/> window, drawn in the chat area (closed when walking).</summary>
    public bool ShowRecipeSelector
    {
        get => IsVisible(GuiWindowId.RecipeSelector);
        set => SetVisible(GuiWindowId.RecipeSelector, value);
    }

    /// <summary>
    /// A window's text field has the keyboard (VB6 <c>Market_Amount1Set</c> ... <c>Market_SearchSet</c>): movement and the
    /// window keys are off. Cleared on every mouse down, as VB6 did.
    /// </summary>
    public bool TextFieldFocused { get; set; }

    /// <summary>Frames drawn in the last second (VB6 <c>GameFPS</c>).</summary>
    public int Fps { get; private set; }

    /// <summary>/bugreport or the "Report a Bug" text was clicked (VB6 <c>frmBugReport.Show</c>); shows <see cref="BugReportForm"/>.</summary>
    public event Action? BugReportRequested;

    /// <summary>The key binding editor key or the options window's link (VB6 <c>LoadKeybindEditor</c>); shows <see cref="KeybindEditorForm"/>.</summary>
    public event Action? KeybindEditorRequested;

    /// <summary>Adds a window. A later registration for the same <see cref="GuiWindowId"/> replaces the earlier one (stubs are replaced this way).</summary>
    public void Register(HudWindow window) => _windows[(int)window.Id] = window;

    /// <summary>Adds a modal form (a VB6 separate form); see <see cref="HudForm"/>.</summary>
    public void RegisterForm(HudForm form) => _forms.Add(form);

    /// <summary>The registered form of a type, or null.</summary>
    public T? Form<T>() where T : HudForm => _forms.OfType<T>().FirstOrDefault();

    /// <summary>The visible form on top, or null.</summary>
    public HudForm? TopForm => _forms.Where(f => f.Visible).MaxBy(f => f.ShownAt);

    /// <summary>The registered window, or null.</summary>
    public HudWindow? Window(GuiWindowId id) => _windows[(int)id];

    /// <summary>The registered window of a type, or null.</summary>
    public T? Window<T>() where T : HudWindow => _windows.OfType<T>().FirstOrDefault();

    public bool IsVisible(GuiWindowId id) => Layout[id].Visible;

    /// <summary>Opens or closes a window (VB6 <c>GUIWindow(id).visible = ...</c>), running its <see cref="HudWindow.Opened"/>/<see cref="HudWindow.Closed"/>.</summary>
    public void SetVisible(GuiWindowId id, bool visible)
    {
        var area = Layout[id];
        if (area.Visible == visible)
        {
            return;
        }

        area.Visible = visible;
        if (visible)
        {
            Window(id)?.Opened();
        }
        else
        {
            Window(id)?.Closed();
        }
    }

    public void Toggle(GuiWindowId id) => SetVisible(id, !IsVisible(id));

    /// <summary>
    /// VB6 <c>OpenGuiWindow</c>: toggles one of the side panels (1 inventory, 2 spells, 3 character, 4 options,
    /// 5 quest log, 6 guild, 7 pet, 38 friends) and closes the others and the currency box. Toggling the spell book
    /// asks for our spells; opening the quest log or friends list asks for fresh data.
    /// </summary>
    public void OpenGuiWindow(int index)
    {
        SetVisible(GuiWindowId.Inventory, index == 1 && !IsVisible(GuiWindowId.Inventory));
        SetVisible(GuiWindowId.Currency, false);
        InChat = false;
        if (index == 2)
        {
            Toggle(GuiWindowId.Spells);
            Context.Client.Spells.SendRequestSpells();
        }
        else
        {
            SetVisible(GuiWindowId.Spells, false);
        }

        // VB6 closed the character panel in every branch but its own.
        SetVisible(GuiWindowId.Character, index == 3 && !IsVisible(GuiWindowId.Character));
        SetVisible(GuiWindowId.Options, index == 4 && !IsVisible(GuiWindowId.Options));
        if (index == 5)
        {
            Toggle(GuiWindowId.QuestLog);
            Context.Client.Quests.SendQuestLogUpdate();
        }
        else
        {
            SetVisible(GuiWindowId.QuestLog, false);
        }

        SetVisible(GuiWindowId.Guild, index == 6 && !IsVisible(GuiWindowId.Guild));
        SetVisible(GuiWindowId.Pet, index == 7 && !IsVisible(GuiWindowId.Pet));
        if (index == 38)
        {
            Toggle(GuiWindowId.Friends);
            Context.Client.Social.SendUpdateFriendList();
        }
        else
        {
            SetVisible(GuiWindowId.Friends, false);
        }
    }

    /// <summary>VB6's inclusive mouse test (<c>GlobalX &gt;= x And GlobalX &lt;= x + width</c> ...).</summary>
    public bool MouseOver(int x, int y, int width, int height)
    {
        var m = Mouse;
        return m.X >= x && m.X <= x + width && m.Y >= y && m.Y <= y + height;
    }

    /// <summary>VB6 <c>PlaySound</c>.</summary>
    public void PlaySound(string file) => Context.Sound.Play(file);

    /// <summary>VB6 <c>AddText</c>: a line in the chat box (through the core, so it is kept with the other chat lines).</summary>
    public void AddText(string text, ChatColor color) => Context.Client.Chat.AddText(text, color);

    /// <summary>
    /// Draws button <paramref name="number"/> at a screen position in its state, as every VB6 button loop did: the
    /// <c>_c</c> picture while pressed, <c>_h</c> with the hover sound (once) while the mouse is over it, else normal.
    /// </summary>
    public void DrawButton(int number, int x, int y)
    {
        var button = Layout.Buttons[number];
        var r = Context.Renderer;
        var (w, h) = (button.Width, button.Height);
        if (button.State == GuiButton.Clicked)
        {
            r.RenderTexture(TextureSet.ButtonClicked, button.PicNum, x, y, 0, 0, w, h, w, h);
        }
        else if (MouseOver(x, y, w, h))
        {
            r.RenderTexture(TextureSet.ButtonHover, button.PicNum, x, y, 0, 0, w, h, w, h);
            HoverSound(number);
        }
        else
        {
            r.RenderTexture(TextureSet.Button, button.PicNum, x, y, 0, 0, w, h, w, h);
            HoverSoundEnded(number);
        }
    }

    /// <summary>VB6 <c>lastButtonSound</c>: plays the hover sound once when the mouse arrives on control <paramref name="id"/>.</summary>
    public void HoverSound(int id)
    {
        if (_lastButtonSound != id)
        {
            PlaySound(SoundButtonHover);
            _lastButtonSound = id;
        }
    }

    /// <summary>The mouse left control <paramref name="id"/>; its hover sound may play again.</summary>
    public void HoverSoundEnded(int id)
    {
        if (_lastButtonSound == id)
        {
            _lastButtonSound = 0;
        }
    }

    /// <summary>Opens a web page (VB6 <c>Shell "explorer.exe url"</c>, <c>LaunchOrakeWebsite</c>, <c>LaunchWikiWorldMap</c>).</summary>
    public void OpenUrl(string url)
    {
        if (Context.Options.Screenshot is not null)
        {
            return;
        }

        try
        {
            ClientPlatform.OpenUrl(url);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Context.Log($"Could not open {url}: {ex.Message}");
        }
    }

    internal void RequestBugReport() => BugReportRequested?.Invoke();

    /// <summary>VB6 <c>LoadKeybindEditor</c> (the keybinds key, the options window's "Customize Keybinds").</summary>
    public void RequestKeybindEditor() => KeybindEditorRequested?.Invoke();

    /// <summary>Handles GUI input for this frame (sets <c>Input.MouseHandled</c>/<c>KeyboardCaptured</c> when it used them).</summary>
    public void Update(double elapsedMs)
    {
        UpdateTimers(elapsedMs);
        foreach (var window in _windows)
        {
            window?.Update(elapsedMs);
        }

        if (Context.State.Me is null)
        {
            return;
        }

        var input = Context.Input;
        if (TopForm is { } form)
        {
            // A form is modal: it takes the mouse and keyboard (VB6 forms had the focus).
            form.Update(elapsedMs);
            input.MouseHandled = true;
            input.KeyboardCaptured = true;
            return;
        }

        if (!input.KeyboardCaptured)
        {
            HandleKeyPresses();
            HandleGuiKeyUp();
            if (ChatOn || TextFieldFocused || TextWindow() is not null)
            {
                input.KeyboardCaptured = true;
            }
        }

        if (!input.MouseHandled)
        {
            HandleMouse();
        }
    }

    /// <summary>Game keys and clicks on the map: movement, attack, hotbar keys, targeting (VB6 <c>CheckKeys</c>, <c>CheckMovement</c>, <c>CheckAttack</c>, map clicks).</summary>
    public void UpdateWorldInput(double elapsedMs) => World.Update(elapsedMs);

    /// <summary>
    /// The GameLoop timers the HUD owns: ping (VB6 <c>tmr10000</c>) and the FPS counter. Spell cooldowns and the
    /// one-second block (game clock, buffs, CTF time, blessings) run in <see cref="Core.GameClient.Update"/>; the HUD's
    /// part of that second (stamina) hangs off <see cref="Core.ClientEvents.SecondElapsed"/>.
    /// </summary>
    private void UpdateTimers(double elapsedMs)
    {
        _pingTimer += elapsedMs;
        if (Commands.ShowFps && _pingTimer >= 10_000 && Context.State.InGame)
        {
            _pingTimer = 0;
            Context.Client.Session.SendCheckPing();
        }

        _fpsTimer += elapsedMs;
        if (_fpsTimer >= 1000)
        {
            _fpsTimer -= 1000;
            Fps = _frames;
            _frames = 0;
        }
    }

    /// <summary>The visible window that takes typed text, in VB6's order, or null.</summary>
    private HudWindow? TextWindow()
    {
        foreach (var id in TextInputOrder)
        {
            if (IsVisible(id) && Window(id) is { WantsTextInput: true } window)
            {
                return window;
            }
        }

        return null;
    }

    /// <summary>VB6 <c>HandleKeyPresses</c>: typed characters go to a window's text box, or to the chat line.</summary>
    private void HandleKeyPresses()
    {
        var input = Context.Input;
        if (TextWindow() is { } window)
        {
            foreach (var c in input.TypedText)
            {
                window.TextInput(c);
            }

            return;
        }

        Chat.HandleKeys(input);
    }

    /// <summary>The window half of VB6 <c>HandleKeyUp</c>: chat channels, F6, and the window keys.</summary>
    private void HandleGuiKeyUp()
    {
        var input = Context.Input;
        var keys = Keys;
        if (IsVisible(GuiWindowId.ChangeName))
        {
            return;
        }

        if (KeyBindings.WasReleased(input, keys.GlobalChatKey))
        {
            Commands.SwitchChannel(ChatChannel.Broadcast);
        }
        else if (KeyBindings.WasReleased(input, keys.MapChatKey))
        {
            Commands.SwitchChannel(ChatChannel.Map);
        }
        else if (KeyBindings.WasReleased(input, keys.EmoteChatKey))
        {
            Commands.SwitchChannel(ChatChannel.Emote);
        }
        else if (KeyBindings.WasReleased(input, keys.PartyChatKey))
        {
            Commands.SwitchChannel(ChatChannel.Party);
        }
        else if (KeyBindings.WasReleased(input, keys.GuildChatKey))
        {
            Commands.SwitchChannel(ChatChannel.Guild);
        }
        else if (KeyBindings.WasReleased(input, KeyBindings.VkF1 + 5) && Context.State.Me is { Access: > 0 })
        {
            Context.Client.Admin.SendRequestAdminPanel();
            return;
        }

        if (!WindowKeysAllowed)
        {
            return;
        }

        int[][] panelKeys = [keys.InventoryKey, keys.SpellsKey, keys.CharInfoKey, keys.OptionsKey, keys.QuestsKey, keys.GuildKey, keys.PetKey];
        for (var i = 0; i < panelKeys.Length; i++)
        {
            if (KeyBindings.WasReleased(input, panelKeys[i]))
            {
                OpenGuiWindow(i + 1);
            }
        }

        if (KeyBindings.WasReleased(input, keys.GuiKey))
        {
            HideGui = !HideGui;
        }

        if (KeyBindings.WasReleased(input, keys.ShopKey))
        {
            OpenUrl(BarsWindow.WebsiteUrl);
        }

        if (KeyBindings.WasReleased(input, keys.WorldMapKey))
        {
            OpenUrl(BarsWindow.WorldMapUrl);
        }

        if (KeyBindings.WasReleased(input, keys.KeybindsKey))
        {
            RequestKeybindEditor();
        }

        if (KeyBindings.WasReleased(input, keys.CyclePageKey))
        {
            foreach (var id in new[] { GuiWindowId.Spells, GuiWindowId.Character, GuiWindowId.TipsAndTricks })
            {
                if (IsVisible(id))
                {
                    (Window(id) as ICyclePages)?.CyclePage();
                }
            }
        }
    }

    /// <summary>
    /// VB6 <c>HandleKeyUp</c>'s guard for the window and game keys: no market text field, chat closed, no bank, no
    /// change-name or captcha box.
    /// </summary>
    public bool WindowKeysAllowed =>
        !TextFieldFocused && !ChatOn && !Context.State.Economy.InBank && !IsVisible(GuiWindowId.ChangeName)
        && !IsVisible(GuiWindowId.Captcha) && !Context.State.Session.InCaptcha;

    private void HandleMouse()
    {
        var input = Context.Input;
        if (input.LeftClicked)
        {
            var now = Context.Tick;
            var near = Math.Abs(input.Mouse.X - _lastLeftClickAt.X) <= 4 && Math.Abs(input.Mouse.Y - _lastLeftClickAt.Y) <= 4;
            if (now - _lastLeftClick <= DoubleClickMs && near)
            {
                // Windows sends a double click instead of the second mouse down (VB6 Form_DblClick).
                _lastLeftClick = -DoubleClickMs;
                HandleDoubleClick();
            }
            else
            {
                _lastLeftClick = now;
                _lastLeftClickAt = input.Mouse;
                HandleMouseDown(MouseButton.Left);
            }
        }

        if (input.RightClicked)
        {
            HandleMouseDown(MouseButton.Right);
        }

        if (input.LeftReleased)
        {
            HandleMouseUp(MouseButton.Left);
        }

        if (input.RightReleased)
        {
            HandleMouseUp(MouseButton.Right);
        }

        if (input.ScrollDelta != 0)
        {
            HandleMouseScroll(input.ScrollDelta < 0);
        }
    }

    /// <summary>
    /// VB6 <c>HandleMouseDown</c>'s GUI part: the bug report text, the top-left corner (tips and tricks), then the
    /// first visible window under the mouse in window-number order, then the chat scroll buttons. When nothing took
    /// the click, <see cref="WorldInput"/> handles it as a map click.
    /// </summary>
    private void HandleMouseDown(MouseButton button)
    {
        var input = Context.Input;
        var m = Mouse;
        SetVisible(GuiWindowId.News, false);
        TextFieldFocused = false;
        if (HideGui)
        {
            // VB6 did all of its mouse-down handling, the map clicks too, inside "If Not hideGUI".
            input.MouseHandled = true;
            return;
        }

        var bug = Layout.Buttons[51];
        if (bug.Contains(bug.X, bug.Y, m.X, m.Y))
        {
            bug.State = GuiButton.BugClicked;
        }

        // VB6 checked the corner in the window loop's ElseIf for window 1 (the chat box), i.e. whenever the mouse is
        // in the corner and not in the chat box.
        var chat = Layout[GuiWindowId.Chat];
        if (m.X is >= 0 and <= 100 && m.Y is >= 0 and <= 90 && !(chat.Visible && chat.Contains(m.X, m.Y)))
        {
            Window<TipsAndTricksWindow>()?.Show();
            input.MouseHandled = true;
            return;
        }

        for (var i = 1; i < GuiLayout.WindowCount; i++)
        {
            var area = Layout.Windows[i];
            if (!area.Visible || !area.Contains(m.X, m.Y))
            {
                continue;
            }

            var window = _windows[i];
            window?.MouseDown(button);
            if (window is null || !window.ClickThrough)
            {
                input.MouseHandled = true;
                return;
            }
        }

        if (!InChat)
        {
            Chat.ScrollButtonsMouseDown();
        }
    }

    /// <summary>
    /// VB6 <c>HandleMouseUp</c>: buff cancelling (right button), the bug report text, every visible window under the
    /// mouse, then dropping a dragged item on the map, and resetting drags and pressed buttons.
    /// </summary>
    private void HandleMouseUp(MouseButton button)
    {
        var state = Context.State;
        var m = Mouse;
        if (!HideGui)
        {
            if (button == MouseButton.Right)
            {
                CancelBuffsFromBuffBar();
            }

            var bug = Layout.Buttons[51];
            if (bug.Contains(bug.X, bug.Y, m.X, m.Y))
            {
                RequestBugReport();
            }

            for (var i = 1; i < GuiLayout.WindowCount; i++)
            {
                var area = Layout.Windows[i];
                if (area.Visible && area.Contains(m.X, m.Y))
                {
                    _windows[i]?.MouseUp(button);
                }
            }
        }

        var (tileX, tileY) = (Context.CursorTileX, Context.CursorTileY);
        if (DragInvSlot > 0 && tileX >= 0 && tileY >= 0 && tileX <= state.Map.MaxX && tileY <= state.Map.MaxY)
        {
            Context.Client.Crafting.SendDragItemTile(DragInvSlot, tileX, tileY);
        }

        DragInvSlot = 0;
        DragBankSlot = 0;
        DragSpell = 0;
        Layout.ResetClickedButtons();
        Chat.StopScrolling();
    }

    /// <summary>VB6 <c>HandleDoubleClick</c>: the first visible window under the mouse.</summary>
    private void HandleDoubleClick()
    {
        Context.Input.MouseHandled = true;
        if (HideGui)
        {
            return;
        }

        var m = Mouse;
        for (var i = 1; i < GuiLayout.WindowCount; i++)
        {
            var area = Layout.Windows[i];
            if (area.Visible && area.Contains(m.X, m.Y))
            {
                // The double click replaced the second mouse down, so the map doesn't get it either.
                _windows[i]?.DoubleClick();
                return;
            }
        }
    }

    /// <summary>VB6 <c>HandleMouseScroll</c>: every visible window under the mouse until one doesn't use the wheel.</summary>
    private void HandleMouseScroll(bool down)
    {
        if (HideGui)
        {
            return;
        }

        var m = Mouse;
        for (var i = 1; i < GuiLayout.WindowCount; i++)
        {
            var area = Layout.Windows[i];
            if (area.Visible && area.Contains(m.X, m.Y) && _windows[i]?.MouseScroll(down) != true)
            {
                return;
            }
        }
    }

    /// <summary>VB6 <c>DrawGUI</c> (and the FPS/location text <c>Render_Graphics</c> drew after it).</summary>
    public void Draw()
    {
        _frames++;
        if (Context.State.Me is null)
        {
            return;
        }

        if (!HideGui)
        {
            DrawGui();
        }

        foreach (var id in FormDrawOrder)
        {
            if (IsVisible(id))
            {
                DrawWindow(Window(id));
            }
        }

        using (Profiler.Section("Info text")) DrawInfo();
        foreach (var form in _forms.Where(f => f.Visible).OrderBy(f => f.ShownAt))
        {
            using (Profiler.Section(form.GetType().Name))
            {
                form.Draw();
            }
        }
    }

    private Graphics.DrawProfiler Profiler => Context.Renderer.Profiler;

    /// <summary>Draws a window, labelled with its type for the <see cref="Graphics.DrawProfiler"/>.</summary>
    private void DrawWindow(HudWindow? window)
    {
        if (window is null)
        {
            return;
        }

        using (Profiler.Section(window.GetType().Name))
        {
            window.Draw();
        }
    }

    private void DrawGui()
    {
        var r = Context.Renderer;
        var (sw, sh) = (Layout.ScreenWidth, Layout.ScreenHeight);

        // top and bottom shadows
        using (Profiler.Section("Shadows"))
        {
            r.RenderTexture(TextureSet.Gui, 23, 0, 0, 0, 0, sw, 64, 1, 64);
            r.RenderTexture(TextureSet.Gui, 22, 0, sh - 64, 0, 0, sw, 64, 1, 64);
        }

        if (!InChat)
        {
            DrawWindow(Chat);
        }
        else
        {
            foreach (var id in ChatAreaDrawOrder)
            {
                if (IsVisible(id))
                {
                    DrawWindow(Window(id));
                }
            }
        }

        using (Profiler.Section("Battle messages")) DrawBattleMessages();
        DrawWindow(Bars);
        DrawWindow(Window(GuiWindowId.Party));
        using (Profiler.Section("Map name and time")) Bars.DrawMapNameAndTime();
        using (Profiler.Section("Tracked quest")) DrawTrackQuest();

        foreach (var id in WindowDrawOrder)
        {
            if (IsVisible(id))
            {
                DrawWindow(Window(id));
            }
        }

        using (Profiler.Section("Quest complete")) RenderQuestComplete();
        foreach (var window in _windows)
        {
            if (window is { Visible: true })
            {
                using (Profiler.Section(window.GetType().Name + " overlay"))
                {
                    window.DrawOverlay();
                }
            }
        }

        using (Profiler.Section("Buffs")) DrawBuffs();
        using (Profiler.Section("Buff descriptions")) DrawBuffsDesc();
    }

    /// <summary>VB6 <c>Render_Graphics</c>: /fps (<c>BINFO</c>) and /loc (<c>BLoc</c>) text.</summary>
    private void DrawInfo()
    {
        var r = Context.Renderer;
        var state = Context.State;
        if (Commands.ShowFps)
        {
            var text = $"FPS: {Fps} Ping: {state.Session.Ping}";
            var hotbar = Layout[GuiWindowId.Hotbar];
            r.RenderText(text, hotbar.X + hotbar.Width - r.TextWidth(text) - 5, hotbar.Y + hotbar.Height + 40, VbColors.White);
        }

        if (Commands.ShowLocation && state.Me is { } me)
        {
            r.RenderText($"cur x: {Context.CursorTileX} y: {Context.CursorTileY}", 2, 1, VbColors.Yellow);
            r.RenderText($"loc x: {me.X} y: {me.Y}", 2, 15, VbColors.Yellow);
            r.RenderText($"(map #{state.MapNumber})", 2, 27, VbColors.Yellow);
        }
    }

    /// <summary>
    /// The mouse cursor (drawn last; VB6 <c>Render_Graphics</c>): GUI 3, or 59 while picking an item for alchemy,
    /// darkened while a button is held (VB6 <c>mouseState2</c>).
    /// </summary>
    public void DrawCursor()
    {
        var r = Context.Renderer;
        var input = Context.Input;
        var mouse = input.Mouse;
        var tint = input.LeftDown || input.RightDown ? new Color(150, 150, 150) : (Color?)null;
        var picture = Context.State.Combat.PickingAlchemySpellSlot > 0 ? 59 : 3;
        r.RenderTexture(TextureSet.Gui, picture, mouse.X, mouse.Y, 0, 0, 32, 32, 32, 32, tint);
    }
}

/// <summary>A window with pages that the cycle-page key (VB6 X) turns.</summary>
public interface ICyclePages
{
    void CyclePage();
}
