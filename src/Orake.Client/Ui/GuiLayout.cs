using Microsoft.Xna.Framework;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.Ui;

/// <summary>The in-game windows (VB6 <c>GUIType</c>, <c>GUI_CHAT</c> = 1 ... <c>GUI_MARKETTRADE</c> = 32). Values index <see cref="GuiLayout.Windows"/>.</summary>
public enum GuiWindowId
{
    Chat = 1,
    Hotbar,
    Menu,
    Bars,
    Inventory,
    Spells,
    Character,
    Options,
    Party,
    Description,
    MainMenu,
    Shop,
    Bank,
    Trade,
    Currency,
    Dialogue,
    EventChat,
    QuestLog,
    QuestDialogue,
    RightMenu,
    Market,
    AddMarket,
    NewClass,
    News,
    Guild,
    TipsAndTricks,
    Friends,
    Pet,
    Captcha,
    ChangeName,
    MarketList,
    MarketTrade,

    // ---- Not VB6 GUI windows: appended after the VB6 ids so those keep their numbers (and their mouse order). ----

    /// <summary>The recipe choice drawn in the chat box's place (VB6 <c>ShowRecipeSelector</c>/<c>DrawRecipeSelector</c>); same area as <see cref="Chat"/>.</summary>
    RecipeSelector,

    // The VB6 client's separate forms, shown as in-game windows. They take their clicks and keys in Update (before
    // the window-number loop) and are drawn after everything else (Hud.FormDrawOrder).

    /// <summary>VB6 <c>frmAdminPanel</c>.</summary>
    AdminPanel,

    /// <summary>VB6 <c>frmMapReport</c>.</summary>
    MapReport,

    /// <summary>VB6 <c>frmDM</c> (deathmatch / capture the flag team choice).</summary>
    DeathMatch,

    /// <summary>VB6 <c>frmGuildAdmin</c>.</summary>
    GuildAdmin,

    /// <summary>VB6 <c>frmVideo</c>.</summary>
    Video,
}

/// <summary>A window's area and visibility (VB6 <c>GUIWindowRec</c>).</summary>
public sealed class GuiWindow
{
    public int X;
    public int Y;
    public int Width;
    public int Height;
    public bool Visible;

    public Rectangle Bounds => new(X, Y, Width, Height);

    /// <summary>
    /// VB6's hit test, used everywhere in modInput: <c>X &gt;= .X And X &lt;= .X + .width</c> (both edges inclusive, so
    /// one pixel wider and taller than <see cref="Bounds"/>).
    /// </summary>
    public bool Contains(int x, int y) => x >= X && x <= X + Width && y >= Y && y <= Y + Height;
}

/// <summary>A GUI button (VB6 <c>ButtonRec</c>): its picture number in <c>graphics\gui\Mountain\buttons</c> and its state.</summary>
public sealed class GuiButton
{
    /// <summary>VB6 <c>.State</c> values: 0 normal, 2 pressed (the mouse went down on it); 3 is used by the bug report button.</summary>
    public const byte Normal = 0, Clicked = 2, BugClicked = 3;

    public byte State;
    public int X;
    public int Y;
    public int Width;
    public int Height;
    public bool Visible;
    public int PicNum;

    /// <summary>VB6's inclusive hit test for the button placed at (<paramref name="left"/>, <paramref name="top"/>).</summary>
    public bool Contains(int left, int top, int x, int y) => x >= left && x <= left + Width && y >= top && y <= top + Height;
}

/// <summary>
/// The window rectangles and the button table of VB6 <c>InitialiseGUI</c> (modGeneral), recomputed for the screen size.
/// Both arrays are 1-based like the VB6 ones: <see cref="Windows"/>[<see cref="GuiWindowId"/>] and <see cref="Buttons"/>[1..74].
/// <para>
/// Button coordinates are relative to the window that draws them (e.g. the menu buttons to <see cref="GuiWindowId.Menu"/>,
/// the chat scroll buttons to the chat box), except where VB6 stored screen positions (49-51, 25/26 for trade).
/// </para>
/// </summary>
public sealed class GuiLayout
{
    /// <summary>VB6 <c>GUI_Count</c>: one more than the last window (ids are contiguous from 1, so this follows additions).</summary>
    public static readonly int WindowCount = Enum.GetValues<GuiWindowId>().Length + 1;

    /// <summary>VB6 <c>MAX_BUTTONS</c>.</summary>
    public const int MaxButtons = 74;

    /// <summary>VB6 <c>HotbarTop</c>: the hotbar slot's icon offset used for hit tests.</summary>
    public const int HotbarTop = 2;

    /// <summary>The buttons of the bottom-right menu, in VB6 <c>DrawMenu</c>/<c>Menu_MouseDown</c> order (7 and 8 map to 38 and 44).</summary>
    public static readonly int[] MenuButtons = [1, 2, 3, 4, 5, 6, 38, 44];

    public GuiLayout(int screenWidth = 800, int screenHeight = 600)
    {
        for (var i = 0; i < Windows.Length; i++)
        {
            Windows[i] = new GuiWindow();
        }

        for (var i = 0; i < Buttons.Length; i++)
        {
            Buttons[i] = new GuiButton();
        }

        Initialise(screenWidth, screenHeight);
    }

    public int ScreenWidth { get; private set; }

    public int ScreenHeight { get; private set; }

    /// <summary>VB6 <c>GUIWindow()</c>, indexed by <see cref="GuiWindowId"/> (index 0 unused).</summary>
    public GuiWindow[] Windows { get; } = new GuiWindow[WindowCount];

    /// <summary>VB6 <c>Buttons()</c>, 1-based (index 0 unused; 54-60 are unused in VB6 too).</summary>
    public GuiButton[] Buttons { get; } = new GuiButton[MaxButtons + 1];

    public GuiWindow this[GuiWindowId id] => Windows[(int)id];

    /// <summary>VB6 <c>InitialiseGUI</c>: sets every window rectangle, its starting visibility, and the button table.</summary>
    public void Initialise(int screenWidth, int screenHeight)
    {
        ScreenWidth = screenWidth;
        ScreenHeight = screenHeight;
        var sw = screenWidth;
        var sh = screenHeight;

        Set(GuiWindowId.Chat, 0, sh - 147, 457, 147, true);
        var hotbarWidth = (36 + 9) * (MaxHotbar - 1);
        Set(GuiWindowId.Hotbar, sw - hotbarWidth, 13, hotbarWidth, 36, true);
        Set(GuiWindowId.Menu, sw - 326, sh - 48, 326, 48, true);
        Set(GuiWindowId.Bars, 0, 0, sw, 80, true);
        var menuHeight = this[GuiWindowId.Menu].Height;
        foreach (var side in new[] { GuiWindowId.Inventory, GuiWindowId.Spells, GuiWindowId.Character, GuiWindowId.Options })
        {
            Set(side, sw - 251, sh - 202 - menuHeight, 251, 202, false);
        }

        Set(GuiWindowId.Party, sw - 140, 60, 140, 202, false);
        Set(GuiWindowId.Description, 0, 0, 190, 126, false);
        Set(GuiWindowId.MainMenu, 152, 204, 495, 332, false);
        Set(GuiWindowId.Shop, Centre(sw, 252), Centre(sh, 317), 252, 317, false);

        // Bank: don't overlap the inventory.
        var bankX = Centre(sw, 480);
        if (bankX + 480 > this[GuiWindowId.Inventory].X)
        {
            bankX = VbLong((sw / 2.0) - (480 / 2.0) - 72);
        }

        Set(GuiWindowId.Bank, bankX, Centre(sh, 384), 480, 384, false);
        Set(GuiWindowId.Trade, Centre(sw, 480), Centre(sh, 384), 480, 384, false);
        foreach (var chatArea in new[] { GuiWindowId.Currency, GuiWindowId.Dialogue, GuiWindowId.EventChat, GuiWindowId.QuestDialogue, GuiWindowId.ChangeName })
        {
            Set(chatArea, 0, sh - 147, 457, 147, false);
        }

        Set(GuiWindowId.QuestLog, sw - 251, sh - 202 - menuHeight, 251, 202, false);
        Set(GuiWindowId.RightMenu, 0, 0, 110, 145, false);
        Set(GuiWindowId.Market, Centre(sw, 252), 45, 252, 317, false);
        Set(GuiWindowId.AddMarket, 520, 45, 252, 317, false);
        Set(GuiWindowId.NewClass, 196, 202, 408, 196, false);
        Set(GuiWindowId.News, 0, 0, 320, 320, false);
        Set(GuiWindowId.Guild, sw - 251, sh - 202 - menuHeight, 251, 202, false);
        Set(GuiWindowId.TipsAndTricks, Centre(sw, 800), Centre(sh, 600), 800, 600, false);
        Set(GuiWindowId.Friends, sw - 251, sh - 202 - menuHeight, 251, 202, false);
        Set(GuiWindowId.Pet, sw - 251, sh - 202 - menuHeight, 251, 202, false);
        Set(GuiWindowId.MarketList, Centre(sw, 596), Centre(sh, 444), 596, 444, false);

        // Market trade: don't overlap the inventory.
        var marketTradeX = Centre(sw, 486);
        if (marketTradeX + 486 > this[GuiWindowId.Inventory].X)
        {
            marketTradeX = 32;
        }

        Set(GuiWindowId.MarketTrade, marketTradeX, Centre(sh, 266), 486, 266, false);
        Set(GuiWindowId.Captcha, 0, 0, 330, 180, false);
        InitialiseForms(sw, sh);

        InitialiseButtons();
    }

    /// <summary>
    /// The windows that are not in VB6 <c>InitialiseGUI</c>: the recipe selector (the chat box's place) and the VB6
    /// forms, centred at their form sizes (VB6 <c>StartUpPosition = CenterOwner</c>).
    /// </summary>
    private void InitialiseForms(int sw, int sh)
    {
        Set(GuiWindowId.RecipeSelector, 0, sh - 147, 457, 147, false);
        Set(GuiWindowId.AdminPanel, Centre(sw, 380), Centre(sh, 412), 380, 412, false);
        Set(GuiWindowId.MapReport, Centre(sw, 312), Centre(sh, 396), 312, 396, false);
        Set(GuiWindowId.DeathMatch, Centre(sw, 296), Centre(sh, 200), 296, 200, false);
        Set(GuiWindowId.GuildAdmin, Centre(sw, 282), Centre(sh, 362), 282, 362, false);
        Set(GuiWindowId.Video, Centre(sw, 320), Centre(sh, 120), 320, 120, false);
    }

    private void InitialiseButtons()
    {
        // main menu: inventory, skills, character, options, trade (quest log), party (guild)
        for (var i = 1; i <= 6; i++)
        {
            Button(i, 46 + ((i - 1) * 40), 6, 36, 36, true, i);
        }

        Button(7, 272, 297, 126, 25, true, 7); // menu - login
        Button(8, 402, 297, 126, 25, true, 8); // menu - register

        // add stat buttons. VB6 placed them at Y = 147 + ((I - 16) * 15) and 147 + ((I - 19) * 15), above the window; kept.
        for (var i = 9; i <= 11; i++)
        {
            Button(i, 80, 147 + ((i - 16) * 15), 12, 11, true, 9);
        }

        for (var i = 12; i <= 13; i++)
        {
            Button(i, 165, 147 + ((i - 19) * 15), 12, 11, true, 9);
        }

        Button(14, 49, 276, 69, 31, true, 10); // shop buy
        Button(15, 127, 276, 69, 31, true, 11); // shop sell
        Button(16, 168, 276, 69, 31, true, 12); // shop exit
        Button(17, 180, 24, 69, 31, true, 12); // party invite
        Button(18, 98, 32, 32, 32, true, 14); // music on
        Button(19, 98, 64, 32, 32, true, 14); // sound on
        Button(20, 98, 96, 32, 32, true, 14); // debug on
        Button(21, 425, 15, 19, 19, true, 15); // chat scroll up
        Button(22, 425, 104, 19, 19, true, 16); // chat scroll down
        Button(23, 3, 26, 19, 19, true, 17); // scroll left
        Button(24, 230, 26, 19, 19, true, 18); // scroll right
        var trade = this[GuiWindowId.Trade];
        Button(25, trade.X + 165, trade.Y + 335, 69, 31, true, 13); // accept trade (screen position)
        Button(26, trade.X + 245, trade.Y + 335, 69, 31, true, 19); // decline trade (screen position)

        // quest buttons
        for (var i = 27; i <= 32; i++)
        {
            Button(i, 85 + ((i - 27) * (12 + 5)), 180, 12, 11, true, 9);
        }

        Button(33, 331, 400, 19, 19, true, 17); // menu scroll left
        Button(34, 450, 400, 19, 19, true, 18); // menu scroll right
        Button(35, 225, 120, 19, 19, true, 15); // guild up
        Button(36, 225, 170, 19, 19, true, 16); // guild down
        Button(37, 98, 128, 32, 32, true, 14); // disable one-press attack
        Button(38, 6, 6, 36, 36, false, 20); // friends (hidden in VB6)
        Button(39, 50, 169, 69, 32, true, 21); // add friend
        Button(40, 125, 169, 69, 32, true, 22); // delete friend
        Button(41, 56, 109, 32, 32, true, 23); // pet attack on sight
        Button(42, 111, 109, 32, 32, true, 24); // pet guard
        Button(43, 166, 109, 32, 32, true, 25); // pet do nothing
        Button(44, 286, 6, 36, 36, true, 26); // pet
        Button(45, 225, 32, 32, 32, true, 18); // music louder
        Button(46, 131, 32, 32, 32, true, 17); // music lower
        Button(47, 225, 64, 32, 32, true, 18); // sound louder
        Button(48, 131, 64, 32, 32, true, 17); // sound lower
        Button(49, 760, 550, 32, 64, true, 14); // menu music toggle (screen position)
        Button(50, 760, 550, 32, 32, true, 14);
        Button(51, 120, 5, 120, 15, true, 22); // bug report text (screen position)
        Button(52, 131, 170, 32, 32, true, 17); // resolution left
        Button(53, 225, 170, 32, 32, true, 18); // resolution right

        // 54-60 are free and unused.
        for (var i = 54; i <= 60; i++)
        {
            Buttons[i] = new GuiButton();
        }

        Button(61, 98, 160, 32, 32, true, 14); // mute global
        Button(62, 85 + (6 * (12 + 5)), 180, 12, 11, true, 9);
        Button(63, 564, 8, 21, 22, true, 28); // market list
        Button(64, 548, 413, 16, 16, true, 30);
        Button(65, 566, 413, 16, 16, true, 29);
        Button(66, 14, 413, 90, 22, true, 31);
        Button(67, 248, 413, 90, 22, true, 32);
        Button(68, 384, 236, 90, 22, true, 33);
        Button(69, 141, 90, 90, 22, true, 34);
        Button(70, 141, 90, 90, 22, true, 35);
        Button(71, 141, 90, 90, 22, true, 36);
        Button(72, 141, 220, 90, 22, true, 34);
        Button(73, 141, 220, 90, 22, true, 35);
        Button(74, 141, 220, 90, 22, true, 36);
    }

    /// <summary>VB6 <c>resetClickedButtons</c>: every button back to normal except the option toggles (18, 19, 20, 37, 61).</summary>
    public void ResetClickedButtons()
    {
        for (var i = 1; i <= MaxButtons; i++)
        {
            if (i is not (18 or 19 or 20 or 37 or 61))
            {
                Buttons[i].State = GuiButton.Normal;
            }
        }
    }

    /// <summary>The screen position of menu button <paramref name="button"/> (VB6 <c>DrawMenu</c>: relative to the screen's bottom-right).</summary>
    public Point MenuButtonPosition(int button)
    {
        var menu = this[GuiWindowId.Menu];
        return new Point(ScreenWidth - menu.Width + Buttons[button].X, ScreenHeight - menu.Height + Buttons[button].Y);
    }

    /// <summary>The menu button under a point, or 0 (VB6 <c>Menu_MouseDown</c>).</summary>
    public int MenuButtonAt(int x, int y)
    {
        foreach (var number in MenuButtons)
        {
            var button = Buttons[number];
            var at = MenuButtonPosition(number);
            if (button.Visible && button.Contains(at.X, at.Y, x, y))
            {
                return number;
            }
        }

        return 0;
    }

    /// <summary>The screen position of a chat scroll button (21 up, 22 down), relative to the chat box (VB6 <c>DrawGUI</c>).</summary>
    public Point ChatButtonPosition(int button) =>
        new(Buttons[button].X, ScreenHeight - this[GuiWindowId.Chat].Height + Buttons[button].Y);

    /// <summary>The left edge of hotbar slot <paramref name="slot"/> (VB6 <c>DrawHotbar</c>/<c>IsHotbarSlot</c>).</summary>
    public int HotbarSlotX(int slot) => ((slot - 1) * (5 + 36)) + (ScreenWidth - (MaxHotbar * (5 + 36)));

    /// <summary>VB6 <c>IsHotbarSlot</c>: the hotbar slot whose 32x32 icon is under the point, or 0.</summary>
    public int HotbarSlotAt(int x, int y)
    {
        var top = this[GuiWindowId.Hotbar].Y + HotbarTop;
        for (var i = 1; i <= MaxHotbar; i++)
        {
            var left = HotbarSlotX(i);
            if (x >= left && x <= left + 32 && y >= top && y <= top + 32)
            {
                return i;
            }
        }

        return 0;
    }

    /// <summary>VB6 <c>(ScreenSize / 2) - (size / 2)</c> assigned to a Long.</summary>
    private static int Centre(int screen, int size) => VbLong((screen / 2.0) - (size / 2.0));

    /// <summary>A Double assigned to a VB6 Long: rounds half to even.</summary>
    public static int VbLong(double value) => (int)Math.Round(value, MidpointRounding.ToEven);

    private void Set(GuiWindowId id, int x, int y, int width, int height, bool visible)
    {
        var w = this[id];
        w.X = x;
        w.Y = y;
        w.Width = width;
        w.Height = height;
        w.Visible = visible;
    }

    private void Button(int index, int x, int y, int width, int height, bool visible, int pic)
    {
        var b = Buttons[index];
        b.State = GuiButton.Normal;
        b.X = x;
        b.Y = y;
        b.Width = width;
        b.Height = height;
        b.Visible = visible;
        b.PicNum = pic;
    }
}
