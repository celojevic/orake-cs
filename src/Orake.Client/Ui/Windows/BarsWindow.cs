using System.Globalization;
using Orake.Client.Graphics;
using Orake.Common.Game;

namespace Orake.Client.Ui.Windows;

/// <summary>
/// The top-left status panel and the top-right buttons (VB6 <c>GUI_BARS</c>: <c>DrawGUIBars</c>, <c>Bars_MouseDown</c>,
/// <c>DrawMapNameAndTime</c>, and the "elastic" bar widths of <c>SetBarWidth</c>): name, level, HP, MP, stamina, the rage
/// (special attack) bar, the logout (VB6: shop) and world map buttons, the minimap toggle, the map name and the game clock.
/// </summary>
public sealed class BarsWindow(Hud hud) : HudWindow(hud, GuiWindowId.Bars)
{
    /// <summary>VB6 <c>LaunchOrakeWebsite</c> and <c>LaunchWikiWorldMap</c>.</summary>
    public const string WebsiteUrl = "https://orakeonline.com/", WorldMapUrl = "https://orake.fandom.com/wiki/Map";

    /// <summary>VB6 <c>DrawGUIBars</c>' <c>barWidth</c> ("hardcoded for POT textures").</summary>
    public const int BarWidth = 171;

    /// <summary>VB6's stamina maximum (<c>PlayerStamina</c> runs 0-150).</summary>
    public const int MaxStamina = 150;

    private double _barTimer;

    /// <summary>VB6 <c>BarWidth_GuiHP</c>, <c>_GuiSP</c>, <c>_GuiST</c>, <c>_GuiSC</c>: the widths drawn, easing towards the targets.</summary>
    public int HpWidth { get; private set; }

    public int MpWidth { get; private set; }

    public int StaminaWidth { get; private set; }

    public int RageWidth { get; private set; }

    /// <summary>The bars are drawn whatever the window's visibility, and clicks go on to the map (VB6 had no <c>Exit Sub</c>).</summary>
    public override bool ClickThrough => true;

    /// <summary>VB6 <c>BarWidth_GuiHP_Max</c> etc.: <c>value / max * 171</c>.</summary>
    public static int TargetWidth(int value, int max) =>
        max <= 0 ? 0 : GuiLayout.VbLong(value / (double)max * BarWidth);

    /// <summary>VB6 <c>SetBarWidth</c>: moves a width 10% of the way to its target, at least one pixel.</summary>
    public static int Ease(int target, int width)
    {
        if (target == width)
        {
            return width;
        }

        var step = Math.Max(1, GuiLayout.VbLong(Math.Abs(width - target) / 100.0 * 10));
        return target < width ? width - step : width + step;
    }

    /// <summary>VB6 GameLoop <c>bartmr</c>: eases the bars every 20 ms.</summary>
    public override void Update(double elapsedMs)
    {
        _barTimer += elapsedMs;
        if (_barTimer < 20 || State.Me is not { } me)
        {
            return;
        }

        _barTimer = 0;
        var vitals = State.Combat.Players[State.MyIndex];
        HpWidth = Ease(TargetWidth(vitals.Hp, vitals.MaxHp), HpWidth);
        MpWidth = Ease(TargetWidth(vitals.Mp, vitals.MaxMp), MpWidth);
        RageWidth = Ease(TargetWidth(me.Spec, 100), RageWidth);
        StaminaWidth = Ease(TargetWidth(Hud.World.Stamina, MaxStamina), StaminaWidth);
    }

    private int GuiHeight(int number) => R.Textures.Get(TextureSet.Gui, number)?.Height ?? 0;

    private int GuiWidth(int number) => R.Textures.Get(TextureSet.Gui, number)?.Width ?? 0;

    private (int Width, int Height) ButtonSize(int number) =>
        R.Textures.Get(TextureSet.Button, number) is { } t ? (t.Width, t.Height) : (0, 0);

    /// <summary>The top-right buttons' x (VB6 <c>shopButtonX</c>, <c>mapButtonX</c>, <c>rageBarX</c>).</summary>
    private (int Shop, int Map, int Rage) ButtonsX()
    {
        var sw = Layout.ScreenWidth;
        var shop = ButtonSize(27).Width;
        var map = ButtonSize(37).Width;
        return (sw - shop - 5, sw - map - shop - 12, sw - map - shop - GuiWidth(36) + 28);
    }

    /// <summary>VB6 <c>DrawGUIBars</c>.</summary>
    public override void Draw()
    {
        if (State.Me is not { } me)
        {
            return;
        }

        var (x, y) = (Area.X, Area.Y);
        R.RenderTextureRectangle(x + 3, y + 20, 290, 80);
        R.RenderTexture(TextureSet.Gui, 21, x + 1, y + 17, 0, 0, 285, 126, 285, 126);
        var minimapButton = Context.HudClose ? 18 : 17;
        R.RenderTexture(TextureSet.Button, minimapButton, 303, 60, 0, 0, 19, 19, 19, 19);

        R.RenderText("Click here to Report a Bug!", 120, 5, VbColors.Orange);
        var name = me.Name.Trim();
        R.RenderText(name, x + 110 + 30 - (R.TextWidth(name) / 2), y + 35, VbColors.White);
        var level = "Level: " + me.Level.ToString(CultureInfo.InvariantCulture);
        R.RenderText(level, x + 210 + 30 - (R.TextWidth(level) / 2), y + 35, VbColors.Yellow);

        var vitals = State.Combat.Players[State.MyIndex];
        var hpHeight = GuiHeight(13);
        R.RenderTexture(TextureSet.Gui, 13, x + 114, y + 52, 0, 0, HpWidth, hpHeight, HpWidth, hpHeight);
        var hp = $"{vitals.Hp}/{vitals.MaxHp}";
        R.RenderText(hp, x + 114 + (BarWidth / 2) - (R.TextWidth(hp) / 2), y + 52, VbColors.White);

        var mpHeight = GuiHeight(14);
        R.RenderTexture(TextureSet.Gui, 14, x + 114, y + 71, 0, 0, MpWidth, mpHeight, MpWidth, mpHeight);
        var mp = $"{vitals.Mp}/{vitals.MaxMp}";
        R.RenderText(mp, x + 114 + (BarWidth / 2) - (R.TextWidth(mp) / 2), y + 71, VbColors.White);

        R.RenderTexture(TextureSet.Gui, 46, x + 114, y + 90, 0, 0, StaminaWidth, 5, StaminaWidth, GuiHeight(46));

        var (shopX, mapX, rageX) = ButtonsX();
        var (shopW, shopH) = ButtonSize(27);

        // VB6 had a shop button here that opened the game's website, which is gone. The logout button takes its
        // place, as stacked text (the colours of the right-click menu's text buttons).
        var logoutHover = MouseOver(shopX, y + 50, shopW, shopH);
        var logoutColour = logoutHover ? VbColors.Cyan : VbColors.Yellow;
        foreach (var (line, row) in new[] { ("Log", 0), ("Out", 1) })
        {
            R.RenderText(line, shopX + (shopW / 2) - (R.TextWidth(line) / 2), y + 52 + (row * 15), logoutColour);
        }
        var (mapW, mapH) = ButtonSize(37);
        var mapHover = MouseOver(mapX, y + 50, mapW, mapH);
        R.RenderTexture(mapHover ? TextureSet.ButtonHover : TextureSet.Button, 37, mapX, y + 50, 0, 0, mapW, mapH, mapW, mapH);

        var rageHeight = GuiHeight(36);
        R.RenderTexture(TextureSet.Gui, 36, rageX, y + 50, 0, 0, GuiWidth(36), rageHeight, GuiWidth(36), rageHeight);
        var rageBarHeight = GuiHeight(35);
        R.RenderTexture(TextureSet.Gui, 35, rageX, y + 50, 0, 0, RageWidth, rageBarHeight, RageWidth, rageBarHeight);
        var rage = $"{me.Spec}/100";
        R.RenderText(rage, rageX + (BarWidth / 2) - (R.TextWidth(rage) / 2), y + 50, VbColors.White);
    }

    /// <summary>VB6 <c>Bars_MouseDown</c>: the logout (VB6: shop) and world map buttons, the rage bar (special attack) and the minimap toggle.</summary>
    public override void MouseDown(MouseButton button)
    {
        const int y = 50;
        var (shopX, mapX, rageX) = ButtonsX();
        var (shopW, shopH) = ButtonSize(27);
        var (mapW, mapH) = ButtonSize(37);
        if (MouseOver(shopX, y, shopW, shopH))
        {
            // VB6 frmMain's close box asked this before logoutGame.
            Hud.Window<DialogueWindow>()?.Show("Quit Game", "Are you sure you want to quit game?", DialogueType.Quit, true);
        }

        if (MouseOver(mapX, y, mapW, mapH))
        {
            Hud.OpenUrl(WorldMapUrl);
        }

        // VB6 used the HP bar's target width as the rage button's width; kept.
        var vitals = State.Combat.Players[State.MyIndex];
        if (MouseOver(rageX, y, TargetWidth(vitals.Hp, vitals.MaxHp), 15))
        {
            Hud.World.CheckAttack(spec: true);
        }

        if (MouseOver(Area.X + 303, y, 19, 19))
        {
            Context.HudClose = !Context.HudClose;
        }
    }

    /// <summary>
    /// VB6 <c>DrawMapNameAndTime</c>: the game clock and the map name (red where PvP is allowed, blue for single NPC
    /// fights), the world bless timers and the CTF scores. On a PvP server VB6 forced the map's moral (safe on the
    /// town maps 1, 2, 3, 7, 72 and 76, PvP elsewhere); kept.
    /// </summary>
    public void DrawMapNameAndTime()
    {
        var state = State;
        var (x, y) = (Area.X, Area.Y);
        var map = state.Map;
        if (state.IsPvp)
        {
            var moral = state.MapNumber is 1 or 2 or 3 or 7 or 72 or 76 ? MapMoral.Safe : MapMoral.None;
            map.Moral = (byte)moral;
        }

        var colour = (MapMoral)map.Moral switch
        {
            MapMoral.None or MapMoral.Single => VbColors.BrightRed,
            MapMoral.NpcSingle => VbColors.BrightBlue,
            _ => VbColors.White,
        };

        var session = state.Session;
        R.RenderText($"{session.GameHours:00}:{session.GameMinutes:00}:{session.GameSeconds:00}", x + 38, y + 126, VbColors.White);
        R.RenderText(map.Name.Trim(), x + 38, y + 105, colour);
        if (state.WorldBlessTimer1 > 0)
        {
            R.RenderText("30% Bless: " + SecondsToTime(state.WorldBlessTimer1), x + 38, y + 167, VbColors.Yellow);
        }

        if (state.WorldBlessTimer2 > 0)
        {
            R.RenderText("50% Bless: " + SecondsToTime(state.WorldBlessTimer2), x + 38, y + 187, VbColors.Yellow);
        }

        if (state.Minigames.InDeathMatch)
        {
            R.RenderText("CTF Time: " + session.CtfTime, x + 38, y + 150, VbColors.Cyan);
            R.RenderText("Red Team: " + state.Minigames.RedPoints, x + Layout.ScreenWidth - 200, y + 80, VbColors.Red);
            R.RenderText("BLUE Team: " + state.Minigames.BluePoints, x + Layout.ScreenWidth - 100, y + 80, VbColors.Blue);
        }
    }

    /// <summary>VB6 <c>ConvertSecondToTime</c>: hh:mm:ss, each part capped at 99.</summary>
    public static string SecondsToTime(int seconds)
    {
        var hours = Math.Clamp(seconds / 3600, 0, 99);
        seconds -= hours * 3600;
        var minutes = Math.Clamp(seconds / 60, 0, 99);
        seconds = Math.Clamp(seconds - (minutes * 60), 0, 99);
        return $"{hours:00}:{minutes:00}:{seconds:00}";
    }
}
