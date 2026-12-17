using System.Globalization;
using Orake.Client.Graphics;
using Orake.Common.Game;

namespace Orake.Client.Ui.Windows;

/// <summary>
/// The options panel (VB6 <c>DrawOptions</c>, <c>Options_MouseDown</c>/<c>MouseUp</c>, <c>setOptionsState</c>):
/// music and sound on/off and volume, player names, one-press attack, global chat, the resolution and the key binding
/// editor. Every change is saved at once (VB6 <c>SaveOptions</c>) to <see cref="GameOptions.DefaultPath"/>; the saved
/// options are applied when the HUD starts.
/// </summary>
/// <remarks>
/// The toggles show the option itself (VB6 kept it in the button's state, which a click that ended off the button left
/// showing "off"). VB6 changed the resolution at once; here the choice is saved and used the next time the client
/// starts (unless <c>--width</c>/<c>--height</c> are given). VB6 also forced the music volume to 80 at start-up,
/// ignoring the saved value; the saved value is used.
/// </remarks>
public sealed class OptionsWindow : HudWindow
{
    /// <summary>The toggle buttons: music, sound, names, one-press attack, mute global (VB6 18, 19, 20, 37, 61).</summary>
    public static readonly int[] ToggleButtons = [18, 19, 20, 37, 61];

    /// <summary>Music louder/quieter, sound louder/quieter (VB6 45-48).</summary>
    public static readonly int[] VolumeButtons = [45, 46, 47, 48];

    /// <summary>Resolution left/right (VB6 52, 53).</summary>
    public static readonly int[] ResolutionButtons = [52, 53];

    private const string KeybindsText = "Customize Keybinds";

    private readonly string _path;

    /// <summary>The toggles and arrows the mouse went down on (VB6 set their state to 3 until the mouse came up).</summary>
    private readonly HashSet<int> _pressed = [];

    public OptionsWindow(Hud hud, string? path = null)
        : base(hud, GuiWindowId.Options)
    {
        _path = path ?? GameOptions.DefaultPath;
        Options = GameOptions.LoadOrCreate(_path);
        Apply();
    }

    /// <summary>The saved options (VB6 <c>Options</c>, <c>musicVol</c>, <c>soundVol</c>, <c>resolution</c>).</summary>
    public GameOptions Options { get; }

    /// <summary>VB6's volume buttons: steps of 10 between 0 and 100.</summary>
    public static int StepVolume(int volume, bool louder) => louder ? (volume < 100 ? volume + 10 : volume) : (volume > 0 ? volume - 10 : volume);

    /// <summary>VB6's resolution arrows: wrap around 0..<see cref="GameOptions.MaxResolution"/>.</summary>
    public static int StepResolution(int resolution, bool right) =>
        right ? (resolution >= GameOptions.MaxResolution ? 0 : resolution + 1) : (resolution <= 0 ? GameOptions.MaxResolution : resolution - 1);

    /// <summary>Keeps the player-name option on the entity renderer (it is created after the HUD) and the toggles' states in step.</summary>
    public override void Update(double elapsedMs)
    {
        if (Context.Entities is { } entities)
        {
            entities.ShowPlayerNames = Options.UsernameOn;
        }

        if (_pressed.Count > 0 && !Input.LeftDown && !Input.RightDown && !Input.LeftReleased && !Input.RightReleased)
        {
            // The mouse came up somewhere else.
            _pressed.Clear();
            SyncButtons();
        }
    }

    /// <summary>VB6 <c>DrawOptions</c>.</summary>
    public override void Draw()
    {
        var (x, y, width, height) = (Area.X, Area.Y, Area.Width, Area.Height);
        R.RenderTexture(TextureSet.Gui, 7, x, y, 0, 0, width, height, width, height);
        R.RenderText("Options", x + (width / 2f) - (R.TextWidth("Options") / 2f), y + 5, VbColors.White);
        R.RenderText("Volume: " + Options.MusicVolume.ToString(CultureInfo.InvariantCulture), x + 150, y + 42, VbColors.White);
        R.RenderText("Volume: " + Options.SoundVolume.ToString(CultureInfo.InvariantCulture), x + 150, y + 72, VbColors.White);

        var (resWidth, resHeight) = GameOptions.ResolutionSize(Options.Resolution);
        R.RenderText("Resolution:", x + 136, y + 154, VbColors.White);
        R.RenderText(resWidth.ToString(CultureInfo.InvariantCulture) + "x" + resHeight.ToString(CultureInfo.InvariantCulture), x + 151, y + 171, VbColors.White);

        R.RenderText(KeybindsText, x + 130, y + 104, OverKeybindsText() ? VbColors.Yellow : VbColors.White);

        foreach (var number in VolumeButtons)
        {
            var b = Layout.Buttons[number];
            var (bx, by) = (x + b.X, y + b.Y + 6);
            R.RenderTexture(TextureSet.Button, b.PicNum, bx, by, 0, b.State == GuiButton.Clicked ? 32 : 0, b.Width, b.Height, b.Width, b.Height);
            if (Mouse.X >= bx && Mouse.X <= bx + b.Width - 15 && Mouse.Y >= by - 1 && Mouse.Y <= by + b.Height - 15 && b.State != GuiButton.Clicked)
            {
                R.RenderTexture(TextureSet.ButtonHover, b.PicNum, bx, by, 0, 0, b.Width, b.Height, b.Width, b.Height);
            }
        }

        var georgia = R.Fonts.Georgia;
        foreach (var number in ToggleButtons)
        {
            var b = Layout.Buttons[number];
            var (bx, by) = (x + b.X, y + b.Y);
            var label = number switch
            {
                18 => "Music:",
                19 => "Sound:",
                20 => "UserNames On:",
                37 => "Disable Auto:",
                _ => "Mute Global:",
            };
            R.RenderText(georgia, label, x + 10, by + 8, VbColors.White);
            DrawStateButton(number, bx, by);
        }

        foreach (var number in ResolutionButtons)
        {
            var b = Layout.Buttons[number];
            DrawStateButton(number, x + b.X, y + b.Y);
        }
    }

    /// <summary>VB6 <c>Options_MouseDown</c>: marks the button under the mouse as pressed (state 3).</summary>
    public override void MouseDown(MouseButton button)
    {
        _pressed.Clear();
        foreach (var number in ToggleButtons.Concat(ResolutionButtons))
        {
            var b = Layout.Buttons[number];
            if (b.Contains(Area.X + b.X, Area.Y + b.Y, Mouse.X, Mouse.Y))
            {
                _pressed.Add(number);
            }
        }

        SyncButtons();
    }

    /// <summary>VB6 <c>Options_MouseUp</c>: changes the option under the mouse and saves.</summary>
    public override void MouseUp(MouseButton button)
    {
        foreach (var number in VolumeButtons)
        {
            if (!OverVolumeButton(number))
            {
                continue;
            }

            switch (number)
            {
                case 45:
                    Options.MusicVolume = StepVolume(Options.MusicVolume, true);
                    break;
                case 46:
                    Options.MusicVolume = StepVolume(Options.MusicVolume, false);
                    break;
                case 47:
                    Options.SoundVolume = StepVolume(Options.SoundVolume, true);
                    break;
                default:
                    Options.SoundVolume = StepVolume(Options.SoundVolume, false);
                    break;
            }

            Apply();
            Hud.PlaySound(Hud.SoundButtonClick);
            Save();
        }

        foreach (var number in ToggleButtons)
        {
            var b = Layout.Buttons[number];
            var (bx, by) = (Area.X + b.X, Area.Y + b.Y);
            if (Mouse.X < bx + 2 || Mouse.X > bx + b.Width - 6 || Mouse.Y < by + 2 || Mouse.Y > by + b.Height - 6 || !_pressed.Contains(number))
            {
                continue;
            }

            Toggle(number);
            Hud.PlaySound(Hud.SoundButtonClick);
        }

        foreach (var number in ResolutionButtons)
        {
            var b = Layout.Buttons[number];
            var (bx, by) = (Area.X + b.X, Area.Y + b.Y);
            if (Mouse.X < bx || Mouse.X > bx + b.Width - 15 || Mouse.Y < by || Mouse.Y > by + b.Height - 15)
            {
                continue;
            }

            Options.Resolution = StepResolution(Options.Resolution, number == 53);
            Hud.PlaySound(Hud.SoundButtonClick);
            Save();
            var (w, h) = GameOptions.ResolutionSize(Options.Resolution);
            Hud.CreateBattleMsg($"{w}x{h} will be used the next time the game starts.", ChatColor.Yellow);
        }

        if (OverKeybindsText())
        {
            Hud.RequestKeybindEditor();
        }

        _pressed.Clear();
        SyncButtons();
    }

    /// <summary>VB6 <c>Options_MouseUp</c>'s toggle cases.</summary>
    private void Toggle(int number)
    {
        switch (number)
        {
            case 18:
                Options.Music = !Options.Music;
                Context.Sound.MusicEnabled = Options.Music;
                if (Options.Music)
                {
                    Context.Sound.PlayMusic(State.Map.Music.Trim());
                }
                else
                {
                    Context.Sound.StopMusic();
                }

                break;
            case 19:
                Options.Sound = !Options.Sound;
                break;
            case 20:
                Options.UsernameOn = !Options.UsernameOn;
                break;
            case 37:
                Options.DisableAuto = !Options.DisableAuto;
                break;
            default:
                Options.MuteGlobal = !Options.MuteGlobal;
                break;
        }

        Apply();
        Save();
    }

    /// <summary>The title screen's audio toggle: music and sound together, saved like the window's own toggles.</summary>
    public void ToggleAudio()
    {
        Options.ToggleAudio();
        if (!Options.Music)
        {
            Context.Sound.StopMusic();
        }

        Apply();
        Save();
    }

    /// <summary>Puts the options into effect (VB6 read <c>Options</c> where it needed them).</summary>
    private void Apply()
    {
        var sound = Context.Sound;
        sound.MusicEnabled = Options.Music;
        sound.SoundEnabled = Options.Sound;
        sound.MusicVolume = Options.MusicVolume;
        sound.SoundVolume = Options.SoundVolume;
        Client.Chat.MuteGlobal = Options.MuteGlobal;
        Hud.World.DisableAutoAttack = Options.DisableAuto;
        if (Options.DisableAuto)
        {
            State.Combat.AutoAttack = false;
        }

        if (Context.Entities is { } entities)
        {
            entities.ShowPlayerNames = Options.UsernameOn;
        }

        SyncButtons();
    }

    /// <summary>VB6 <c>setOptionsState</c>: an option that is on shows its button in state 2; a pressed one is in state 3.</summary>
    private void SyncButtons()
    {
        bool[] on = [Options.Music, Options.Sound, Options.UsernameOn, Options.DisableAuto, Options.MuteGlobal];
        for (var i = 0; i < ToggleButtons.Length; i++)
        {
            Layout.Buttons[ToggleButtons[i]].State = _pressed.Contains(ToggleButtons[i]) ? GuiButton.BugClicked : on[i] ? GuiButton.Clicked : GuiButton.Normal;
        }
    }

    private void Save()
    {
        if (!Options.TrySave(_path))
        {
            Context.Log($"Could not save the options to {_path}.");
        }
    }

    /// <summary>The toggles and arrows: state 2 draws the lower half (the "on" picture), hover uses the hover picture.</summary>
    private void DrawStateButton(int number, int x, int y)
    {
        var b = Layout.Buttons[number];
        var sy = b.State == GuiButton.Clicked ? 32 : 0;
        R.RenderTexture(TextureSet.Button, b.PicNum, x, y, 0, sy, b.Width, b.Height, b.Width, b.Height);
        if (MouseOver(x, y, b.Width, b.Height))
        {
            R.RenderTexture(TextureSet.ButtonHover, b.PicNum, x, y, 0, sy, b.Width, b.Height, b.Width, b.Height);
            Hud.HoverSound(number);
        }
        else
        {
            Hud.HoverSoundEnded(number);
        }
    }

    private bool OverVolumeButton(int number)
    {
        var b = Layout.Buttons[number];
        var (bx, by) = (Area.X + b.X, Area.Y + b.Y + 6);
        return Mouse.X >= bx && Mouse.X <= bx + b.Width - 15 && Mouse.Y >= by && Mouse.Y <= by + b.Height - 15;
    }

    private bool OverKeybindsText() => MouseOver(Area.X + 130, Area.Y + 104, R.TextWidth(KeybindsText), 14);
}
