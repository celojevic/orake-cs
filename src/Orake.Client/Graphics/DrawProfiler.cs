using System.Text;
using Microsoft.Xna.Framework.Graphics;

namespace Orake.Client.Graphics;

/// <summary>
/// Works out where the sprite batch issues draw calls and why. A <see cref="SpriteBatch"/> in deferred mode merges
/// consecutive sprites into one draw call only while they use the same texture, so every texture switch (and every
/// End) costs a call; a texture-sorted batch costs one call per distinct texture. The <see cref="Renderer"/> reports
/// each batch start, sprite and end here, and drawing code labels what it draws with <see cref="Section"/>, so each
/// call is attributed to a section and the texture switch that caused it.
/// <para>
/// The prediction is checked against the device's own count (<see cref="GraphicsDevice.Metrics"/>): a mismatch means
/// something draws without going through the <see cref="Renderer"/>.
/// </para>
/// </summary>
public sealed class DrawProfiler
{
    private readonly List<string> _sections = [];
    private readonly Dictionary<string, SectionStats> _bySection = new();
    private readonly Dictionary<(string Section, string Texture), int> _byTexture = new();
    private readonly List<string> _frameLog = [];
    private readonly Dictionary<Texture2D, int> _sortedTextures = [];
    private Texture2D? _runTexture;
    private string _runSection = string.Empty;
    private int _runSprites;
    private bool _sorted;
    private string _sortedSection = string.Empty;
    private bool _captureFrame;

    /// <summary>Collect while true; nothing is recorded (and sections cost nothing) otherwise.</summary>
    public bool Enabled { get; set; }

    /// <summary>Show the figures on screen (the /drawcalls command).</summary>
    public bool Overlay { get; set; }

    /// <summary>Frames since the statistics were last reset.</summary>
    public int Frames { get; private set; }

    /// <summary>Draw calls predicted for the last finished frame.</summary>
    public int LastFrameCalls { get; private set; }

    /// <summary>Draw calls the device counted for the last finished frame.</summary>
    public int LastFrameDeviceCalls { get; private set; }

    private int _frameCalls;

    private string CurrentSection => _sections.Count == 0 ? "(unlabelled)" : _sections[^1];

    /// <summary>
    /// Labels the draws until the returned scope is disposed: <c>using var _ = profiler.Section("Ground");</c>.
    /// Nested sections are named by their path ("HUD/Inventory").
    /// </summary>
    public Scope Section(string name)
    {
        if (!Enabled)
        {
            return default;
        }

        _sections.Add(_sections.Count == 0 ? name : _sections[^1] + "/" + name);
        return new Scope(this);
    }

    /// <summary>Writes the next frame's draw calls, in order, into <see cref="Report"/>.</summary>
    public void CaptureNextFrame() => _captureFrame = true;

    internal void OnBegin(bool sortedByTexture)
    {
        if (!Enabled)
        {
            return;
        }

        _sorted = sortedByTexture;
        _sortedSection = CurrentSection;
        _runTexture = null;
        _runSprites = 0;
    }

    internal void OnDraw(Texture2D texture, int sprites = 1)
    {
        if (!Enabled)
        {
            return;
        }

        if (_sorted)
        {
            _sortedTextures[texture] = _sortedTextures.GetValueOrDefault(texture) + sprites;
            return;
        }

        if (!ReferenceEquals(texture, _runTexture))
        {
            CloseRun(texture);
            _runTexture = texture;
            _runSection = CurrentSection;
        }

        _runSprites += sprites;
    }

    internal void OnEnd()
    {
        if (!Enabled)
        {
            return;
        }

        if (_sorted)
        {
            foreach (var (texture, sprites) in _sortedTextures)
            {
                Record(_sortedSection, texture, sprites, "sorted batch: one call per texture");
            }

            _sortedTextures.Clear();
            _sorted = false;
            return;
        }

        CloseRun(null);
        _runTexture = null;
    }

    /// <summary>Ends a frame; <paramref name="deviceDrawCalls"/> is the device's count for it, to compare with.</summary>
    public void EndFrame(int deviceDrawCalls)
    {
        if (!Enabled)
        {
            return;
        }

        LastFrameCalls = _frameCalls;
        LastFrameDeviceCalls = deviceDrawCalls;
        _frameCalls = 0;
        Frames++;
        if (_captureFrame && _frameLog.Count > 0)
        {
            _captureFrame = false;
            LastFrame = string.Join('\n', _frameLog);
        }

        _frameLog.Clear();
    }

    /// <summary>Every draw call of the captured frame (<see cref="CaptureNextFrame"/>), in order, with its cause.</summary>
    public string? LastFrame { get; private set; }

    /// <summary>The captured frame, once; null until there is one.</summary>
    public string? TakeLastFrame()
    {
        var frame = LastFrame;
        LastFrame = null;
        return frame;
    }

    /// <summary>Draw calls per frame by section, most first, averaged since the last reset.</summary>
    public IEnumerable<(string Section, double Calls, double Sprites)> Sections() =>
        _bySection
            .OrderByDescending(s => s.Value.Calls)
            .Select(s => (s.Key, s.Value.Calls / (double)Math.Max(1, Frames), s.Value.Sprites / (double)Math.Max(1, Frames)));

    /// <summary>A text report: totals, calls per section, and the textures behind most calls.</summary>
    public string Report(int topTextures = 25)
    {
        var frames = Math.Max(1, Frames);
        var text = new StringBuilder();
        var total = _bySection.Values.Sum(s => s.Calls) / (double)frames;
        text.AppendLine($"Draw calls over {Frames} frames: {total:0.0} per frame predicted; device counted {LastFrameDeviceCalls} last frame (the final scale-to-window pass adds 1).");
        text.AppendLine("By section (calls/frame, sprites/frame):");
        foreach (var (section, calls, sprites) in Sections())
        {
            text.AppendLine($"  {calls,7:0.0}  {sprites,8:0.0}  {section}");
        }

        text.AppendLine($"Textures behind the most calls (calls/frame, section, texture):");
        foreach (var ((section, texture), calls) in _byTexture.OrderByDescending(t => t.Value).Take(topTextures))
        {
            text.AppendLine($"  {calls / (double)frames,7:0.0}  {section}  {texture}");
        }

        return text.ToString();
    }

    public void Reset()
    {
        _bySection.Clear();
        _byTexture.Clear();
        Frames = 0;
    }

    private void CloseRun(Texture2D? next)
    {
        if (_runTexture is null || _runSprites == 0)
        {
            _runSprites = 0;
            return;
        }

        var cause = next is null ? "batch ended" : $"next sprite uses {Name(next)}";
        Record(_runSection, _runTexture, _runSprites, cause);
        _runSprites = 0;
    }

    private void Record(string section, Texture2D texture, int sprites, string cause)
    {
        if (!_bySection.TryGetValue(section, out var stats))
        {
            stats = new SectionStats();
            _bySection[section] = stats;
        }

        stats.Calls++;
        stats.Sprites += sprites;
        var key = (section, Name(texture));
        _byTexture[key] = _byTexture.GetValueOrDefault(key) + 1;
        _frameCalls++;
        if (_captureFrame)
        {
            _frameLog.Add($"{_frameLog.Count + 1,4}. {section}: {Name(texture)} x{sprites} ({cause})");
        }
    }

    private static string Name(Texture2D texture) => string.IsNullOrEmpty(texture.Name) ? $"{texture.Width}x{texture.Height} texture" : texture.Name;

    private sealed class SectionStats
    {
        public int Calls;
        public int Sprites;
    }

    /// <summary>Ends a <see cref="Section"/>.</summary>
    public readonly struct Scope : IDisposable
    {
        private readonly DrawProfiler? _profiler;

        internal Scope(DrawProfiler profiler) => _profiler = profiler;

        public void Dispose()
        {
            if (_profiler is { _sections.Count: > 0 } p)
            {
                p._sections.RemoveAt(p._sections.Count - 1);
            }
        }
    }
}
