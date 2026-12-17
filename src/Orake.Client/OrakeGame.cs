using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Orake.Client.Audio;
using Orake.Client.Core;
using Orake.Client.Graphics;
using Orake.Client.Input;
using Orake.Client.Screens;
using Orake.Client.Ui;
using Orake.Client.Ui.Windows;

namespace Orake.Client;

/// <summary>
/// The KNI (XNA) front end for the ported client. Each frame: handle the packets that arrived
/// (<see cref="GameClient.ProcessIncoming"/>), update input and the current screen, then draw the screen into an
/// 800x600 (by default) render target that is scaled to the window, like the VB6 client's fixed back buffer.
/// </summary>
public sealed class OrakeGame : Game
{
    private readonly ClientOptions _options;
    private readonly GraphicsDeviceManager _graphics;
    private readonly InputState _input = new();
    private readonly MessageBox _messages = new();
    private readonly StreamWriter? _logFile;
    private GameClient _client = null!;
    private ClientContext _context = null!;
    private RenderTarget2D _target = null!;
    private TextureCatalog _textures = null!;
    private SoundPlayer _sound = null!;
    private MenuScreen _menu = null!;
    private GameScreen _game = null!;
    private IScreen _screen = null!;
    private double _enteredGameAt = -1;
    private double _characterScreenAt = -1;
    private Input.InputScript? _script;
    private string? _scriptShot;
    private bool _scriptQuit;
    private double _clock;
    private readonly System.Diagnostics.Stopwatch _perfWatch = new();
    private double _perfUpdateMs, _perfDrawMs, _perfWindowMs;
    private int _perfFrames;
    private readonly List<string> _overlayLines = [];
    private double _overlayWindowMs, _profileWindowMs;
    private bool _capturedFirstFrame;

    public OrakeGame(ClientOptions options)
    {
        _options = options;
        _graphics = new GraphicsDeviceManager(this)
        {
            PreferredBackBufferWidth = options.Width,
            PreferredBackBufferHeight = options.Height,
            SynchronizeWithVerticalRetrace = !options.NoVsync,
            GraphicsProfile = GraphicsProfile.HiDef, // some tilesets are taller than Reach's 2048 pixels
        };

        // One update per drawn frame, as fast as the display refreshes (VB6 ran its loop uncapped too). Movement,
        // animations and timers advance by the elapsed time, so the frame rate doesn't change the game's speed.
        IsFixedTimeStep = false;
        InactiveSleepTime = TimeSpan.Zero; // the world keeps moving when the window loses focus
        IsMouseVisible = true; // starts on the menu (see Update)
        Window.AllowUserResizing = true;
        Window.Title = "Orake Classic";
        try
        {
            _logFile = new StreamWriter(Path.Combine(AppContext.BaseDirectory, "client.log"), append: false) { AutoFlush = true };
        }
        catch (IOException)
        {
            _logFile = null;
        }
    }

    /// <summary>Set when the client exits by itself because of a problem (e.g. a scripted login failed).</summary>
    public string? FailureReason { get; private set; }

    private void Log(string line)
    {
        var stamped = $"{DateTime.Now:HH:mm:ss} {line}";
        Console.WriteLine(stamped);
        _logFile?.WriteLine(stamped);
    }

    protected override void LoadContent()
    {
        _target = new RenderTarget2D(GraphicsDevice, _options.Width, _options.Height);
        _textures = new TextureCatalog(GraphicsDevice, _options.DataDirectory, Log);
        var renderer = new Renderer(GraphicsDevice, _textures, new GameFonts(_textures))
        {
            ScreenWidth = _options.Width,
            ScreenHeight = _options.Height,
        };
        _sound = new SoundPlayer(_options.DataDirectory, Log) { Muted = _options.Mute };
        if (_options.Mute)
        {
            Microsoft.Xna.Framework.Audio.SoundEffect.MasterVolume = 0;
            Microsoft.Xna.Framework.Media.MediaPlayer.IsMuted = true;
        }

        _client = new GameClient(cache: new FileClientCache(_options.DataDirectory, Log), log: Log);
        _context = new ClientContext(_options, _client, renderer, _input, _sound) { Log = Log };
        _context.Camera.Resize(_options.Width, _options.Height);
        _input.ToLogical = ToLogical;
        Window.TextInput += (_, e) => _input.OnTextInput(e.Character, e.Key);

        _game = new GameScreen(_context);
        _menu = new MenuScreen(_context, _messages, _game.Hud.Window<OptionsWindow>()!);
        _screen = _menu;

        var events = _client.Events;
        events.Alert += message =>
        {
            Log($"Server: {message}");
            _messages.Show(message);
            _screen = _menu;
            if (_options.Screenshot is not null)
            {
                FailureReason = message;
            }
        };
        events.EnteredGame += () =>
        {
            _screen = _game;
            _enteredGameAt = _clock;
            foreach (var name in (_options.OpenWindows ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (_game.DevSuite?.OpenByName(name) != true && !_game.Hud.OpenWindowByName(name))
                {
                    Log($"--open-window: unknown window '{name}'.");
                }
            }
        };
        var loggingOut = false;
        _client.Session.LoggedOut += () => loggingOut = true;
        events.Disconnected += () =>
        {
            if (loggingOut)
            {
                // Not VB6 (which went back to the login screen): log in again with the same account, which ends on
                // the character screen.
                loggingOut = false;
                _screen = _menu;
                _menu.ReturnToCharacters();
                return;
            }

            if (_screen == _game)
            {
                _messages.Show("You have lost connection to the server!");
            }

            _screen = _menu;
        };
        var characterChosen = false;
        events.CharacterScreen += () =>
        {
            _characterScreenAt = _clock;
            // --character picks the character on the first visit only, so logging out stops at the character screen.
            if (!characterChosen && _options.Character is { } slot && _options.Login is not null)
            {
                characterChosen = true;
                _client.Login.SendRequestUseChar(slot);
            }
        };

        _context.Renderer.Profiler.Enabled = _options.ProfileDraws;
        if (_options.InputScript is { } script)
        {
            _script = Input.InputScript.Parse(File.ReadAllText(script));
        }

        _menu.AutoLogin();
    }

    protected override void Update(GameTime gameTime)
    {
        _perfWatch.Restart();
        _clock += gameTime.ElapsedGameTime.TotalMilliseconds;
        _context.Tick = (long)_clock;
        _client.ProcessIncoming();
        _client.Update();
        if (_script is not null && _screen == _game)
        {
            PlayScript(gameTime.ElapsedGameTime.TotalMilliseconds);
        }
        else if (_options.Hover is { } hover)
        {
            var released = Microsoft.Xna.Framework.Input.ButtonState.Released;
            _input.Update(default, new Microsoft.Xna.Framework.Input.MouseState(hover.X, hover.Y, 0, released, released, released, released, released));
        }
        else
        {
            _input.Update(IsActive);
        }
        _messages.Update(_input);
        _screen.Update(gameTime);

        // In the world the cursor is drawn by the HUD (VB6 Render_Graphics). The menus were ordinary VB6 forms
        // with the Windows cursor, and nothing draws one there, so show the system cursor.
        IsMouseVisible = _screen != _game;

        if (_options.Screenshot is not null && FailureReason is not null)
        {
            Exit();
        }

        base.Update(gameTime);
        _perfUpdateMs += _perfWatch.Elapsed.TotalMilliseconds;
    }

    protected override void Draw(GameTime gameTime)
    {
        _perfWatch.Restart();
        var profiler = _context.Renderer.Profiler;
        GraphicsDevice.SetRenderTarget(_target);
        using (_screen == _menu ? profiler.Section("Menu") : default)
        {
            _screen.Draw(gameTime);
        }

        if (_screen == _game && _messages.Visible)
        {
            using (profiler.Section("Message box"))
            {
                _context.Renderer.Begin();
                _messages.Draw(_context.Renderer);
                _context.Renderer.End();
            }
        }

        GraphicsDevice.SetRenderTarget(null);
        GraphicsDevice.Clear(Color.Black);
        var batch = _context.Renderer.Batch;
        batch.Begin(samplerState: SamplerState.PointClamp);
        batch.Draw(_target, Letterbox(), Color.White);
        DrawProfilerOverlay(batch);
        batch.End();
        profiler.EndFrame((int)GraphicsDevice.Metrics.DrawCount);
        ReportDrawCalls(gameTime);

        TakeScreenshotIfDue();
        SaveScriptShot();
        base.Draw(gameTime);
        _perfDrawMs += _perfWatch.Elapsed.TotalMilliseconds;
        ReportPerformance(gameTime);
    }

    /// <summary>
    /// The draw call profiler's output: the on-screen overlay's figures once a second (/drawcalls), the full report
    /// in the log every 5 seconds (<c>--profile-draws</c>), and a captured frame (/drawcalls frame).
    /// </summary>
    private void ReportDrawCalls(GameTime gameTime)
    {
        var profiler = _context.Renderer.Profiler;
        if (profiler.TakeLastFrame() is { } frame)
        {
            Log("Draw calls of one frame, in order:\n" + frame);
        }

        if (!profiler.Enabled)
        {
            return;
        }

        _profileWindowMs += gameTime.ElapsedGameTime.TotalMilliseconds;
        _overlayWindowMs += gameTime.ElapsedGameTime.TotalMilliseconds;
        if (_overlayWindowMs >= 1000)
        {
            _overlayWindowMs = 0;
            _overlayLines.Clear();
            _overlayLines.Add($"Draw calls: {profiler.LastFrameCalls} predicted, {profiler.LastFrameDeviceCalls} counted by the device");
            _overlayLines.Add("(the device also counts the final scale-to-window pass and this overlay)");
            foreach (var (section, calls, sprites) in profiler.Sections().Take(18))
            {
                _overlayLines.Add($"{calls,6:0.0} calls {sprites,7:0} sprites  {section}");
            }

            if (!_options.ProfileDraws)
            {
                profiler.Reset();
            }
        }

        if (_options.ProfileDraws && _profileWindowMs >= 5000)
        {
            _profileWindowMs = 0;
            Log(profiler.Report());
            profiler.Reset();
            if (!_capturedFirstFrame)
            {
                _capturedFirstFrame = true;
                profiler.CaptureNextFrame(); // the first report also lists one frame call by call
            }
        }
    }

    /// <summary>The /drawcalls overlay, in window pixels on top of everything; not itself profiled.</summary>
    private void DrawProfilerOverlay(SpriteBatch batch)
    {
        var profiler = _context.Renderer.Profiler;
        if (!profiler.Overlay || _overlayLines.Count == 0)
        {
            return;
        }

        var renderer = _context.Renderer;
        var font = renderer.Fonts.Default;
        var enabled = profiler.Enabled;
        profiler.Enabled = false;
        var width = _overlayLines.Max(font.Width) + 16;
        var white = renderer.Textures.White;
        batch.Draw(white.Texture, new Rectangle(4, 4, width, (_overlayLines.Count * font.LineHeight) + 12), white.Source(0, 0, 1, 1), new Color(0, 0, 0, 200));
        for (var i = 0; i < _overlayLines.Count; i++)
        {
            font.Draw(batch, _overlayLines[i], new Vector2(12, 10 + (i * font.LineHeight)), i == 0 ? Color.Yellow : Color.White);
        }

        profiler.Enabled = enabled;
    }

    /// <summary>With <see cref="ClientOptions.Perf"/>, logs the frame rate and where the frame time goes every 2 seconds.</summary>
    private void ReportPerformance(GameTime gameTime)
    {
        if (!_options.Perf)
        {
            return;
        }

        _perfFrames++;
        _perfWindowMs += gameTime.ElapsedGameTime.TotalMilliseconds;
        if (_perfWindowMs < 2000)
        {
            return;
        }

        var metrics = GraphicsDevice.Metrics;
        Log($"perf: {_perfFrames * 1000 / _perfWindowMs:0.0} fps, update {_perfUpdateMs / _perfFrames:0.00} ms, draw {_perfDrawMs / _perfFrames:0.00} ms, " +
            $"{metrics.DrawCount} draw calls, {metrics.SpriteCount} sprites, {metrics.TextureCount} texture changes (last frame)");
        _perfFrames = 0;
        _perfWindowMs = _perfUpdateMs = _perfDrawMs = 0;
    }

    /// <summary>One frame of <c>--input</c>: the script's mouse, keys and typing replace the real ones.</summary>
    private void PlayScript(double elapsedMs)
    {
        var frame = _script!.Next(elapsedMs);
        foreach (var c in frame.Typed)
        {
            _input.OnTextInput(c, Microsoft.Xna.Framework.Input.Keys.None);
        }

        _input.Update(frame.Keys, frame.Mouse);
        if (frame.Log is not null)
        {
            Log("Script: " + frame.Log);
        }

        _scriptShot ??= frame.Shot;
        _scriptQuit |= frame.Quit;
    }

    private void SaveScriptShot()
    {
        if (_scriptShot is { } path)
        {
            _scriptShot = null;
            using (var file = File.Create(path))
            {
                _target.SaveAsPng(file, _target.Width, _target.Height);
            }

            Log($"Saved screenshot to {path}");
        }

        if (_scriptQuit)
        {
            Exit();
        }
        else if (_script is not null && _screen != _game && _clock > 60_000)
        {
            FailureReason = "Timed out waiting to enter the game.";
            Exit();
        }
    }

    private void TakeScreenshotIfDue()
    {
        if (_options.Screenshot is null)
        {
            return;
        }

        // With an automatic login the timer starts when the world appears (or the character screen, without
        // --character); otherwise from start-up.
        var startedAt = _options.Login is null ? 0 : _options.Character is null ? _characterScreenAt : _enteredGameAt;
        if (startedAt < 0 || _clock - startedAt < _options.ScreenshotAfter * 1000)
        {
            if (_clock > 60_000)
            {
                FailureReason = "Timed out waiting to enter the game.";
                Exit();
            }

            return;
        }

        using (var file = File.Create(_options.Screenshot))
        {
            _target.SaveAsPng(file, _target.Width, _target.Height);
        }

        Log($"Saved screenshot to {_options.Screenshot}");
        Exit();
    }

    /// <summary>The largest rectangle with the logical aspect ratio that fits the window.</summary>
    private Rectangle Letterbox()
    {
        var bounds = GraphicsDevice.PresentationParameters.Bounds;
        var scale = Math.Min(bounds.Width / (float)_options.Width, bounds.Height / (float)_options.Height);
        var width = (int)(_options.Width * scale);
        var height = (int)(_options.Height * scale);
        return new Rectangle((bounds.Width - width) / 2, (bounds.Height - height) / 2, width, height);
    }

    private Point ToLogical(Point window)
    {
        var box = Letterbox();
        if (box.Width == 0 || box.Height == 0)
        {
            return window;
        }

        return new Point((window.X - box.X) * _options.Width / box.Width, (window.Y - box.Y) * _options.Height / box.Height);
    }

    protected override void UnloadContent()
    {
        _client?.Dispose();
        _sound?.Dispose();
        _textures?.Dispose();
        _logFile?.Dispose();
        base.UnloadContent();
    }
}
