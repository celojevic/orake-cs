using Microsoft.Xna.Framework;
using Orake.Client.Graphics;
using Orake.Client.Ui;
using Orake.Client.Ui.Windows;
using Orake.Common.Game;

namespace Orake.Client.Screens;

/// <summary>
/// Login, registration, the character list and character creation (VB6 <c>frmMenu</c> and <c>Render_Menu</c>). The VB6
/// form's picture boxes become panels where its <c>Form_Resize</c> put them (185, 324, 438x213, black); the text boxes
/// and label buttons keep their positions inside them.
/// </summary>
public sealed class MenuScreen : IScreen
{
    private enum Panel { Login, Register, Characters, NewCharacter, Loading }

    private static readonly Point Origin = new(185, 324);

    private readonly ClientContext _context;
    private readonly MessageBox _messages;
    private readonly OptionsWindow _options;
    private readonly TextBox _loginUser = Box(168, 56);
    private readonly TextBox _loginPassword = Box(168, 80, '*');
    private readonly TextBox _registerUser = Box(168, 64);
    private readonly TextBox _registerPassword = Box(168, 88, '*');
    private readonly TextBox _registerPassword2 = Box(168, 112, '*');
    private readonly TextBox _registerEmail = Box(168, 136);
    private readonly TextBox _characterName = Box(152, 64);
    // VB6 Buttons(7) and Buttons(8): the Login and Register picture buttons above the panel.
    private readonly ImageButton _loginTab = new() { Picture = 7, FallbackText = "Login", Bounds = new Rectangle(272, 297, 126, 25) };
    private readonly ImageButton _registerTab = new() { Picture = 8, FallbackText = "Register", Bounds = new Rectangle(402, 297, 126, 25) };
    private readonly TextButton _loginButton = Button(136, 168, 81, "Login");
    private readonly TextButton _registerButton = Button(184, 184, 81, "Register");
    private readonly TextButton _newCharacter = Button(168, 184, 97, "New Character");
    private readonly TextButton _useCharacter = Button(328, 184, 97, "Use Character");
    private readonly TextButton _deleteCharacter = Button(16, 184, 97, "Del Character");
    private readonly TextButton _create = Button(160, 176, 129, "Create character");
    private readonly TextButton _classPrevious = Button(152, 96, 20, "<");
    private readonly TextButton _classNext = Button(277, 96, 20, ">");
    private readonly TextButton _male = Button(152, 128, 65, "Male");
    private readonly TextButton _female = Button(224, 128, 73, "Female");
    private readonly TextButton _spriteNext = Button(360, 104, 20, ">");
    private readonly TextButton _back = Button(16, 176, 60, "Back");
    // Top right, where VB6 showed the client version: turns music and sound on and off.
    private readonly TextButton _audio = new() { Bounds = new Rectangle(690, 8, 100, 20), LabelStyle = true };
    private Panel _panel = Panel.Login;
    private string _status = string.Empty;
    private int _classIndex = 1;
    private Sex _sex = Sex.Male;
    private int _spriteChoice;
    private bool _deleteArmed;

    /// <summary>VB6 <c>ParallaxX</c> on the menu: how far the background has scrolled left, 0 to -800.</summary>
    private double _parallaxX;

    public MenuScreen(ClientContext context, MessageBox messages, OptionsWindow options)
    {
        _context = context;
        _messages = messages;
        _options = options;
        _audio.Clicked += options.ToggleAudio;
        _loginUser.Text = context.Options.Login ?? string.Empty;
        _loginPassword.Text = context.Options.Password ?? string.Empty;
        _loginUser.Focused = true;
        Chain(_loginUser, _loginPassword);
        Chain(_registerUser, _registerPassword, _registerPassword2, _registerEmail);
        _loginPassword.Submitted += () => _ = LoginAsync();
        _registerEmail.Submitted += () => _ = RegisterAsync();
        _characterName.Submitted += Create;

        _loginTab.HoverSound = () => context.Sound.Play("Cursor1.wav");
        _registerTab.HoverSound = _loginTab.HoverSound;
        _loginTab.Clicked += () => Show(Panel.Login);
        _registerTab.Clicked += () => Show(Panel.Register);
        _loginButton.Clicked += () => _ = LoginAsync();
        _registerButton.Clicked += () => _ = RegisterAsync();
        _newCharacter.Clicked += () => context.Client.Login.SendRequestNewChar();
        _useCharacter.Clicked += UseCharacter;
        _deleteCharacter.Clicked += DeleteCharacter;
        _create.Clicked += Create;
        _classPrevious.Clicked += () => CycleClass(-1);
        _classNext.Clicked += () => CycleClass(1);
        _male.Clicked += () => { _sex = Sex.Male; _spriteChoice = 0; };
        _female.Clicked += () => { _sex = Sex.Female; _spriteChoice = 0; };
        _spriteNext.Clicked += () => _spriteChoice++;
        _back.Clicked += () => Show(Panel.Characters);

        var events = context.Client.Events;
        events.CharacterScreen += () => { _deleteArmed = false; Show(Panel.Characters); };
        events.NewCharacterScreen += () =>
        {
            _classIndex = FirstClass();
            _characterName.Text = string.Empty;
            _characterName.Focused = true;
            Show(Panel.NewCharacter);
        };
        events.LoggedIn += () => { _status = "Receiving game data..."; Show(Panel.Loading); };
        events.Alert += _ => Show(Panel.Login);
        events.Disconnected += () => { if (_panel == Panel.Loading) Show(Panel.Login); };
    }

    /// <summary>Logs in automatically on start (from the command line).</summary>
    /// <summary>After logging out of the game: log in again with the same account, to choose a character.</summary>
    public void ReturnToCharacters()
    {
        Show(Panel.Login);
        _ = LoginAsync();
    }

    public void AutoLogin()
    {
        if (!string.IsNullOrEmpty(_context.Options.Login) && !string.IsNullOrEmpty(_context.Options.Password))
        {
            _ = LoginAsync();
        }
    }

    public void Update(GameTime time)
    {
        var input = _context.Input;
        var elapsed = time.ElapsedGameTime.TotalMilliseconds;
        _parallaxX = StepParallax(_parallaxX, elapsed);
        foreach (var box in Boxes())
        {
            box.Update(input, elapsed);
        }

        foreach (var button in Buttons())
        {
            button.Update(input);
        }

        _audio.Update(input);

        if (_panel is Panel.Login or Panel.Register)
        {
            _loginTab.Update(input);
            _registerTab.Update(input);
        }

        // Character slots: click a face to select it (VB6 picFaces).
        if (_panel == Panel.Characters && input.LeftClicked && !input.MouseHandled)
        {
            for (var slot = 1; slot <= GameConstants.MaxPlayerCharacters; slot++)
            {
                if (input.MouseIn(SlotHitBounds(slot)))
                {
                    _context.Client.Login.SelectedCharacter = slot;
                    _deleteArmed = false;
                    input.MouseHandled = true;
                }
            }
        }
    }

    public void Draw(GameTime time)
    {
        var r = _context.Renderer;
        r.Device.Clear(new Color(20, 24, 32));
        r.Begin();

        // VB6 Render_Menu: the background (GUI 33) scrolling left, twice side by side, and the frame (GUI 31).
        Background(0, 0, BackgroundWidth, 600);
        r.Gui(31, 0, 0);
        if (!r.Textures.HasArt)
        {
            r.RenderText(r.Fonts.Georgia, "Orake Classic", Origin.X + 140, Origin.Y - 70, VbColors.White);
        }

        // VB6 Render_Menu also drew the website link on a plaque in the frame's top-left corner. The site is gone,
        // so the link is left out and the plaque painted over: the background, then the frame's top shading and
        // left edge copied from stretches of the frame next to the plaque.
        if (r.Textures.HasArt)
        {
            Background(9, 12, 134, 42);
            r.RenderTexture(TextureSet.Gui, 31, 9, 12, 150, 12, 134, 6, 134, 6);
            r.RenderTexture(TextureSet.Gui, 31, 0, 12, 0, 60, 18, 42, 18, 42);
        }

        _audio.Text = _options.Options.AudioOn ? "Sound: On" : "Sound: Off";
        _audio.Draw(r, _context.Input);

        var panel = new Rectangle(Origin.X, Origin.Y, 438, 213);
        r.Fill(panel, Color.Black);
        // VB6 Render_Menu drew the Login and Sign Up tabs on every menu panel (the frame image has their plates).
        _loginTab.Draw(r, _context.Input);
        _registerTab.Draw(r, _context.Input);
        switch (_panel)
        {
            case Panel.Login:
                Label("Username:", 80, 56);
                Label("Password:", 80, 80);
                break;
            case Panel.Register:
                Label("Username:", 80, 64);
                Label("Password:", 80, 88);
                Label("Retype:", 80, 112);
                Label("Email:", 80, 136);
                break;
            case Panel.Characters:
                DrawCharacters();
                break;
            case Panel.NewCharacter:
                DrawNewCharacter();
                break;
            case Panel.Loading:
                Label(_status.Length > 0 ? _status : "Loading Game Data...", 16, 168);
                break;
        }

        foreach (var box in Boxes())
        {
            box.Draw(r);
        }

        foreach (var button in Buttons())
        {
            button.Draw(r, _context.Input);
        }

        if (_panel != Panel.Loading && _status.Length > 0)
        {
            r.RenderText(_status, Origin.X + 8, panel.Bottom + 6, VbColors.Yellow);
        }

        _messages.Draw(r);
        r.End();
    }

    private void DrawCharacters()
    {
        var r = _context.Renderer;
        var state = _context.State;
        var selected = _context.Client.Login.SelectedCharacter;
        for (var slot = 1; slot <= GameConstants.MaxPlayerCharacters; slot++)
        {
            // VB6 DrawCharacters: for each character, its face, then its standing sprite and worn items (from
            // SMenuWornEquipment) over it; dimmed unless selected. Empty slots stay black.
            var c = state.Characters[slot];
            if (!c.IsUsed)
            {
                continue;
            }

            Color? tint = slot == selected ? null : new Color(200, 200, 200, 230);
            var x = FacesArea.X + (120 * (slot - 1));
            if (r.Textures.Get(TextureSet.Face, c.Sprite) is { } face)
            {
                r.RenderTexture(face, x + 4, FacesArea.Y + 4, 0, 0, face.Width, face.Height, face.Width, face.Height, tint);
            }

            if (r.Textures.Get(TextureSet.Character, c.Sprite) is not { } body)
            {
                continue;
            }

            var w = body.Width / 8;
            var h = body.Height / 4;
            r.RenderTexture(body, x + 20, FacesArea.Y, 0, 0, w, h, w, h, tint);
            foreach (var equipment in Rendering.EntityRenderer.PaperdollOrder.Skip(1))
            {
                var paperdoll = state.Items.Item(state.MenuEquipment[slot, (int)equipment])?.Paperdoll ?? 0;
                if (paperdoll > 0 && r.Textures.Get(TextureSet.Paperdoll, paperdoll) is { } worn)
                {
                    r.RenderTexture(worn, x + 20, FacesArea.Y, 0, 0, w, h, w, h, tint);
                }
            }
        }

        var chosen = _context.State.Characters[selected];
        var description = chosen.IsUsed
            ? $"#{selected} {chosen.Name.Trim()}, Level {chosen.Level} {(chosen.Sex == Sex.Male ? "Male" : "Female")} {ClassName(chosen.Class)}"
            : $"#{selected} Empty Character Slot";
        if (_deleteArmed)
        {
            description = "Click Del Character again to delete this character.";
        }

        Label(description, 48, 160);
    }

    private void DrawNewCharacter()
    {
        Label("Name:", 80, 64);
        Label("Class:", 80, 96);
        Label("Gender:", 80, 128);
        Label("Outfit:", 320, 84);
        var r = _context.Renderer;
        r.RenderText(ClassName(_classIndex), Origin.X + 176, Origin.Y + 99, VbColors.White);
        r.Outline(new Rectangle(Origin.X + (_sex == Sex.Male ? 152 : 224), Origin.Y + 128, _sex == Sex.Male ? 65 : 73, 17), Color.Yellow, 2);
        DrawSprite(NewCharacterSprite(), Origin.X + 320, Origin.Y + 104);
    }

    /// <summary>Frame 0 of the first row of a character sheet (8 frames x 4 directions, VB6 <c>NewCharacterDrawSprite</c>).</summary>
    private void DrawSprite(int sprite, int x, int y)
    {
        var texture = _context.Renderer.Textures.Get(TextureSet.Character, sprite);
        if (texture is null)
        {
            return;
        }

        var w = texture.Width / 8;
        var h = texture.Height / 4;
        _context.Renderer.RenderTexture(texture, x + ((32 - w) / 2), y + 32 - h, 0, 0, w, h, w, h);
    }

    private int NewCharacterSprite()
    {
        var c = _context.State.Classes[_classIndex];
        var sprites = _sex == Sex.Male ? c.MaleSprites : c.FemaleSprites;
        return sprites.Length == 0 ? 0 : sprites[_spriteChoice % sprites.Length];
    }

    private async Task LoginAsync()
    {
        if (_loginUser.Text.Trim().Length == 0 || _loginPassword.Text.Length == 0)
        {
            _messages.Show("Please enter your username and password.");
            return;
        }

        if (await EnsureConnectedAsync())
        {
            _status = "Logging in...";
            _context.Client.Login.SendLogin(_loginUser.Text.Trim(), _loginPassword.Text);
        }
    }

    private async Task RegisterAsync()
    {
        if (_registerUser.Text.Trim().Length < 3 || _registerPassword.Text.Length < 3)
        {
            _messages.Show("Your name and password must be at least 3 characters long.");
            return;
        }

        if (_registerPassword.Text != _registerPassword2.Text)
        {
            _messages.Show("The passwords don't match.");
            return;
        }

        if (await EnsureConnectedAsync())
        {
            _status = "Creating account...";
            _context.Client.Login.SendNewAccount(_registerUser.Text.Trim(), _registerPassword.Text, _registerEmail.Text.Trim());
        }
    }

    private async Task<bool> EnsureConnectedAsync()
    {
        if (_context.Client.IsConnected)
        {
            return true;
        }

        _status = "Connecting...";
        try
        {
            if (_context.Options.Connector is { } connect)
            {
                _context.Client.Connect(await connect(CancellationToken.None));
            }
            else if (_context.Options.WebSocketUrl is { } url)
            {
                await _context.Client.ConnectWebSocketAsync(url);
            }
            else
            {
                await _context.Client.ConnectAsync(_context.Options.Host, _context.Options.Port);
            }

            _status = string.Empty;
            return true;
        }
        catch (Exception ex)
        {
            _status = string.Empty;
            var server = _context.Options.Connector is not null ? "the Player.IO world" : _context.Options.WebSocketUrl?.ToString() ?? $"{_context.Options.Host}:{_context.Options.Port}";
            _context.Log($"Could not connect to {server}: {ex.Message}");
            _messages.Show("Sorry, the server seems to be down. Please try to reconnect in a few minutes or visit the website.");
            return false;
        }
    }

    private void UseCharacter()
    {
        var login = _context.Client.Login;
        if (!_context.State.Characters[login.SelectedCharacter].IsUsed)
        {
            login.SendRequestNewChar();
            return;
        }

        _status = "Entering the world...";
        Show(Panel.Loading);
        login.SendRequestUseChar();
    }

    private void DeleteCharacter()
    {
        if (!_context.State.Characters[_context.Client.Login.SelectedCharacter].IsUsed)
        {
            return;
        }

        if (!_deleteArmed)
        {
            _deleteArmed = true;
            return;
        }

        _deleteArmed = false;
        _context.Client.Login.SendRequestDelChar();
    }

    private void Create()
    {
        var name = _characterName.Text.Trim();
        if (name.Length < 3)
        {
            _messages.Show("Character name must be at least three characters in length.");
            return;
        }

        _status = "Creating character...";
        _context.Client.Login.SendAddChar(name, _sex, _classIndex, _spriteChoice);
    }

    private void CycleClass(int step)
    {
        var classes = _context.State.Classes;
        for (var i = 0; i < GameConstants.MaxClasses; i++)
        {
            _classIndex = ((_classIndex - 1 + step + GameConstants.MaxClasses) % GameConstants.MaxClasses) + 1;
            if (classes[_classIndex].Name.Trim().Length > 0)
            {
                break;
            }
        }

        _spriteChoice = 0;
    }

    private int FirstClass()
    {
        for (var i = 1; i <= GameConstants.MaxClasses; i++)
        {
            if (_context.State.Classes[i].Name.Trim().Length > 0)
            {
                return i;
            }
        }

        return 1;
    }

    /// <summary>
    /// VB6 <c>MenuLoop</c> moved the background 1 pixel left every pass, wrapping at -800. A pass ended in
    /// <c>Sleep 1</c>, which lasts one Windows timer tick (15.625 ms; VB6 never raised the timer resolution), so the
    /// background moved 64 pixels a second.
    /// </summary>
    public static double StepParallax(double parallaxX, double elapsedMs)
    {
        var x = parallaxX - elapsedMs / ParallaxStepMs;
        return x <= -BackgroundWidth ? x % BackgroundWidth : x;
    }

    private const double ParallaxStepMs = 15.625;
    private const int BackgroundWidth = 800;

    /// <summary>Draws the scrolled background into a part of the screen (wrapping around its right edge).</summary>
    private void Background(int x, int y, int width, int height)
    {
        var r = _context.Renderer;
        var from = (((x - (int)_parallaxX) % BackgroundWidth) + BackgroundWidth) % BackgroundWidth;
        var first = Math.Min(width, BackgroundWidth - from);
        r.RenderTexture(TextureSet.Gui, 33, x, y, from, y, first, height, first, height);
        if (first < width)
        {
            r.RenderTexture(TextureSet.Gui, 33, x + first, y, 0, y, width - first, height, width - first, height);
        }
    }

    private string ClassName(int index) =>
        index is >= 1 and <= GameConstants.MaxClasses ? _context.State.Classes[index].Name.Trim() : string.Empty;

    private void Show(Panel panel)
    {
        _panel = panel;
        if (panel is Panel.Login or Panel.Register or Panel.Characters)
        {
            _status = string.Empty;
        }

        if (panel == Panel.Login)
        {
            _loginUser.Focused = _loginUser.Text.Length == 0;
            _loginPassword.Focused = !_loginUser.Focused;
        }
        else if (panel == Panel.Register)
        {
            _registerUser.Focused = true;
        }
    }

    private IEnumerable<TextBox> Boxes() => _panel switch
    {
        Panel.Login => [_loginUser, _loginPassword],
        Panel.Register => [_registerUser, _registerPassword, _registerPassword2, _registerEmail],
        Panel.NewCharacter => [_characterName],
        _ => [],
    };

    private IEnumerable<TextButton> Buttons() => _panel switch
    {
        Panel.Login => [_loginButton],
        Panel.Register => [_registerButton],
        Panel.Characters => [_newCharacter, _useCharacter, _deleteCharacter],
        Panel.NewCharacter => [_classPrevious, _classNext, _male, _female, _spriteNext, _create, _back],
        _ => [],
    };

    /// <summary>VB6 <c>picFaces</c>: where the character faces are drawn (343x103 at 48,40 in the panel).</summary>
    private static readonly Rectangle FacesArea = new(Origin.X + 48, Origin.Y + 40, 343, 103);

    /// <summary>VB6 <c>IsCharacter</c>: a click picks the slot by thirds of the faces area.</summary>
    private static Rectangle SlotHitBounds(int slot) =>
        new(FacesArea.X + (FacesArea.Width * (slot - 1) / 3), FacesArea.Y, FacesArea.Width / 3, FacesArea.Height);

    private void Label(string text, int x, int y) => _context.Renderer.RenderText(text, Origin.X + x, Origin.Y + y, VbColors.White);

    private static TextBox Box(int x, int y, char? password = null) =>
        new() { Bounds = new Rectangle(Origin.X + x, Origin.Y + y - 2, 185, 19), PasswordChar = password, MaxLength = 40 };

    private static TextButton Button(int x, int y, int width, string text) =>
        new() { Bounds = new Rectangle(Origin.X + x, Origin.Y + y, width, 20), Text = text, LabelStyle = true };

    /// <summary>Tab moves to the next box, wrapping around.</summary>
    private static void Chain(params TextBox[] boxes)
    {
        for (var i = 0; i < boxes.Length; i++)
        {
            var current = boxes[i];
            var next = boxes[(i + 1) % boxes.Length];
            current.TabPressed += () => { current.Focused = false; next.Focused = true; };
        }
    }
}
