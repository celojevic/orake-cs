using Microsoft.Xna.Framework.Audio;
using Orake.Common.Game;
using Orake.Client.Platform;

namespace Orake.Client.Rendering;

/// <summary>
/// The map's looping sounds (VB6 <c>MapSounds()</c>, <c>CacheNewMapSounds</c>, <c>RemoveAllMapSounds</c>,
/// <c>UpdateSounds</c>, <c>CalculateSoundVolume</c>): every sound tile loops its WAV, louder the closer we are, silent
/// from 256 px away.
/// <para>
/// As in VB6, the map's background sound (<c>Map.BGS</c>) is not played: VB6 tested <c>Trim$(Map.BGS) = Null</c>,
/// which is never true, so it never started one.
/// </para>
/// </summary>
public sealed class MapSounds(ClientContext context) : IDisposable
{
    private readonly List<(int X, int Y, SoundEffectInstance Instance)> _playing = [];
    private readonly Dictionary<string, SoundEffect?> _effects = new(StringComparer.OrdinalIgnoreCase);
    private long _timer;

    /// <summary>VB6 <c>CacheNewMapSounds</c>.</summary>
    public void CacheNewMapSounds(MapDefinition map)
    {
        RemoveAllMapSounds();
        if (!context.Sound.SoundEnabled)
        {
            return;
        }

        for (var x = 0; x <= map.MaxX; x++)
        {
            for (var y = 0; y <= map.MaxY; y++)
            {
                var tile = map.Tiles[x, y];
                if (tile.Type != (byte)TileType.Sound || Load(tile.Data4.Trim()) is not { } effect)
                {
                    continue;
                }

                try
                {
                    var instance = effect.CreateInstance();
                    instance.IsLooped = true;
                    instance.Volume = Volume(x, y);
                    instance.Play();
                    _playing.Add((x, y, instance));
                }
                catch (Exception ex) when (ex is NoAudioHardwareException or InvalidOperationException)
                {
                    // No audio device, or too many sounds: skip it.
                }
            }
        }
    }

    /// <summary>VB6 <c>UpdateSounds</c> (every 15 ms): follows our position.</summary>
    public void Update(long tick)
    {
        if (_timer >= tick || _playing.Count == 0)
        {
            return;
        }

        _timer = tick + 15;
        foreach (var (x, y, instance) in _playing)
        {
            instance.Volume = context.Sound.SoundEnabled ? Volume(x, y) : 0;
        }
    }

    /// <summary>VB6 <c>RemoveAllMapSounds</c>.</summary>
    public void RemoveAllMapSounds()
    {
        foreach (var (_, _, instance) in _playing)
        {
            instance.Stop();
            instance.Dispose();
        }

        _playing.Clear();
    }

    /// <summary>VB6 <c>CalculateSoundVolume</c> on a 0-1 scale.</summary>
    private float Volume(int x, int y)
    {
        var state = context.State;
        return state.Me is { } me ? SoundVolume((me.X * 32) + me.XOffset, (me.Y * 32) + me.YOffset, x, y) : 1f;
    }

    /// <summary>
    /// VB6 <c>CalculateSoundVolume</c>: full volume at the tile's centre, fading linearly to nothing at 256 px. VB6
    /// bumped a rounded-down 0 to 1 (out of 100) so a sound in range never went silent; this keeps that floor.
    /// </summary>
    public static float SoundVolume(int listenerX, int listenerY, int tileX, int tileY)
    {
        var dx = listenerX - ((tileX * 32) + 16);
        var dy = listenerY - ((tileY * 32) + 16);
        var distance = Math.Sqrt((dx * dx) + (dy * dy));
        if (distance >= 256)
        {
            return 0;
        }

        return (float)Math.Max(0.01, 1 - (distance / 256));
    }

    private SoundEffect? Load(string file)
    {
        if (file.Length == 0)
        {
            return null;
        }

        if (!_effects.TryGetValue(file, out var effect))
        {
            var path = Path.Combine(context.Options.DataDirectory, "sound", file);
            if (!ClientPlatform.Files.IsReady(path))
            {
                // Still downloading (in the browser): silent until it arrives, rather than the game waiting for it.
                ClientPlatform.Files.Fetch(path);
                return null;
            }

            effect = null;
            if (ClientPlatform.Files.Exists(path))
            {
                try
                {
                    using var stream = new MemoryStream(ClientPlatform.Files.ReadAllBytes(path));
                    effect = SoundEffect.FromStream(stream);
                }
                catch (Exception ex)
                {
                    context.Log($"Could not load map sound '{file}': {ex.Message}");
                }
            }

            _effects[file] = effect;
        }

        return effect;
    }

    public void Dispose()
    {
        RemoveAllMapSounds();
        foreach (var effect in _effects.Values)
        {
            effect?.Dispose();
        }
    }
}
