using System.Globalization;
using Microsoft.Xna.Framework.Input;

namespace Orake.Client.Input;

/// <summary>
/// Scripted mouse and keyboard input (<c>--input script.txt</c>), played from entering the game, to drive windows and
/// editors without a person. One command per line (window positions, <c>#</c> starts a comment):
/// <list type="bullet">
/// <item><c>wait 1.5</c> seconds; <c>move x y</c>; <c>click x y [LeftControl ...]</c> with keys held;
/// <c>rclick x y</c>; <c>dblclick x y</c>; <c>drag x1 y1 x2 y2</c></item>
/// <item><c>key Enter</c> (a <see cref="Keys"/> name); <c>hold LeftAlt</c> / <c>release LeftAlt</c>;
/// <c>type text</c> with <c>\b</c> (backspace), <c>\r</c> (Enter), <c>\t</c> (Tab) and <c>\\</c></item>
/// <item><c>shot file.png</c> saves the screen; <c>log text</c>; <c>quit</c></item>
/// </list>
/// </summary>
public sealed class InputScript
{
    private readonly Queue<Frame> _frames = new();
    private readonly HashSet<Keys> _held = [];
    private int _x, _y;
    private double _waitMs;

    private InputScript()
    {
    }

    /// <summary>One frame of input, plus what to do after it is drawn.</summary>
    public readonly record struct Frame(KeyboardState Keys, MouseState Mouse, string Typed, double WaitMs, string? Shot, string? Log, bool Quit);

    public bool Done => _frames.Count == 0 && _waitMs <= 0;

    public static InputScript Parse(string text)
    {
        var script = new InputScript();
        var lineNumber = 0;
        foreach (var raw in text.Split('\n'))
        {
            lineNumber++;
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            var space = line.IndexOf(' ');
            var command = (space < 0 ? line : line[..space]).ToLowerInvariant();
            var rest = space < 0 ? string.Empty : line[(space + 1)..];
            var args = rest.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            try
            {
                script.Add(command, rest, args);
            }
            catch (Exception e) when (e is FormatException or IndexOutOfRangeException or ArgumentException)
            {
                throw new FormatException($"Input script line {lineNumber}: '{line}': {e.Message}", e);
            }
        }

        return script;
    }

    /// <summary>The next frame's input; null while waiting (the mouse stays where it is, nothing pressed).</summary>
    public Frame Next(double elapsedMs)
    {
        if (_waitMs > 0)
        {
            _waitMs -= elapsedMs;
            return Idle();
        }

        if (!_frames.TryDequeue(out var frame))
        {
            return Idle();
        }

        _waitMs = frame.WaitMs;
        return frame;
    }

    private Frame Idle() => new(new KeyboardState([.. _held]), Mouse(false, false), string.Empty, 0, null, null, false);

    private MouseState Mouse(bool left, bool right) =>
        new(_x, _y, 0, left ? ButtonState.Pressed : ButtonState.Released, ButtonState.Released,
            right ? ButtonState.Pressed : ButtonState.Released, ButtonState.Released, ButtonState.Released);

    private void Push(bool left = false, bool right = false, string typed = "", double waitMs = 0, string? shot = null,
        string? log = null, bool quit = false, IEnumerable<Keys>? extraKeys = null) =>
        _frames.Enqueue(new Frame(new KeyboardState([.. _held, .. extraKeys ?? []]), Mouse(left, right), typed, waitMs, shot, log, quit));

    private void Add(string command, string rest, string[] args)
    {
        int Int(int i) => int.Parse(args[i], CultureInfo.InvariantCulture);
        Keys[] KeysFrom(int start) => args.Skip(start).Select(a => Enum.Parse<Keys>(a, ignoreCase: true)).ToArray();
        switch (command)
        {
            case "wait":
                Push(waitMs: double.Parse(args[0], CultureInfo.InvariantCulture) * 1000);
                break;
            case "move":
                (_x, _y) = (Int(0), Int(1));
                Push();
                break;
            case "click":
            case "rclick":
                (_x, _y) = (Int(0), Int(1));
                var keys = KeysFrom(2);
                Push(extraKeys: keys);
                Push(left: command == "click", right: command == "rclick", extraKeys: keys);
                Push(extraKeys: keys);
                Push();
                break;
            case "dblclick":
                (_x, _y) = (Int(0), Int(1));
                Push();
                Push(left: true);
                Push();
                Push(left: true);
                Push();
                break;
            case "drag":
                (_x, _y) = (Int(0), Int(1));
                Push();
                Push(left: true);
                int x1 = Int(0), y1 = Int(1), x2 = Int(2), y2 = Int(3);
                for (var step = 1; step <= 10; step++)
                {
                    (_x, _y) = (x1 + ((x2 - x1) * step / 10), y1 + ((y2 - y1) * step / 10));
                    Push(left: true);
                }

                Push();
                break;
            case "key":
                var key = Enum.Parse<Keys>(args[0], ignoreCase: true);
                Push(extraKeys: [key]);
                Push();
                break;
            case "hold":
                _held.UnionWith(KeysFrom(0));
                Push();
                break;
            case "release":
                _held.ExceptWith(KeysFrom(0));
                Push();
                break;
            case "type":
                Push(typed: Unescape(rest));
                Push();
                break;
            case "shot":
                Push(shot: rest.Trim());
                break;
            case "log":
                Push(log: rest);
                break;
            case "quit":
                Push(quit: true);
                break;
            default:
                throw new FormatException("unknown command");
        }
    }

    private static string Unescape(string text)
    {
        var result = new System.Text.StringBuilder();
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\\' && i + 1 < text.Length)
            {
                i++;
                result.Append(text[i] switch
                {
                    'b' => '\b',
                    'r' => '\r',
                    't' => '\t',
                    _ => text[i],
                });
            }
            else
            {
                result.Append(text[i]);
            }
        }

        return result.ToString();
    }
}
