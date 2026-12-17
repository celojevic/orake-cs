using Microsoft.Xna.Framework.Audio;
using Microsoft.Xna.Framework.Media;
using Orake.Client.Platform;

namespace Orake.Client.Audio;

/// <summary>
/// Sound effects and music (VB6 <c>modSound</c> on FMOD). Effects are WAV files from <c>Data Files\sound</c>; music is
/// streamed from <c>Data Files\music</c> (KNI plays .ogg and .mp3 there; .mid/.mod/.s3m/.wma that FMOD
/// handled are skipped with a log line). Missing files are ignored, like VB6.
/// </summary>
public sealed class SoundPlayer : IDisposable
{
    private readonly string _soundDirectory;
    private readonly string _musicDirectory;
    private readonly Action<string> _log;
    private readonly Dictionary<string, SoundEffect?> _effects = new(StringComparer.OrdinalIgnoreCase);
    private Song? _song;
    private string? _songName;
    private int _musicVolume = 100;

    public SoundPlayer(string dataDirectory, Action<string> log)
    {
        _soundDirectory = Path.Combine(dataDirectory, "sound");
        _musicDirectory = Path.Combine(dataDirectory, "music");
        _log = log;
    }

    private bool _soundEnabled = true;
    private bool _musicEnabled = true;

    /// <summary>Nothing plays, whatever the options say (<see cref="ClientOptions.Mute"/>).</summary>
    public bool Muted { get; init; }

    /// <summary>VB6 <c>Options.Sound</c>.</summary>
    public bool SoundEnabled
    {
        get => _soundEnabled && !Muted;
        set => _soundEnabled = value;
    }

    /// <summary>VB6 <c>Options.Music</c>.</summary>
    public bool MusicEnabled
    {
        get => _musicEnabled && !Muted;
        set => _musicEnabled = value;
    }

    /// <summary>VB6 <c>soundVol</c> (0-100): scales every effect.</summary>
    public int SoundVolume { get; set; } = 100;

    /// <summary>VB6 <c>musicVol</c> (0-100; VB6 <c>FSOUND_SetVolume 0, musicVol</c>).</summary>
    public int MusicVolume
    {
        get => _musicVolume;
        set
        {
            _musicVolume = Math.Clamp(value, 0, 100);
            try
            {
                MediaPlayer.Volume = _musicVolume / 100f;
            }
            catch (Exception ex) when (ex is NoAudioHardwareException or InvalidOperationException)
            {
                // No audio device.
            }
        }
    }

    /// <summary>VB6 <c>PlaySound</c>. Volume 0-1, pan -1..1 (VB6 panned map sounds by position).</summary>
    public void Play(string file, float volume = 1f, float pan = 0f)
    {
        if (!SoundEnabled || string.IsNullOrWhiteSpace(file) || file.Trim() == "None.")
        {
            return;
        }

        file = file.Trim();
        if (!_effects.TryGetValue(file, out var effect))
        {
            var path = Path.Combine(_soundDirectory, file);
            if (!ClientPlatform.Files.IsReady(path))
            {
                // Still downloading (in the browser): this time it's silent, rather than the game waiting for it.
                ClientPlatform.Files.Fetch(path);
                return;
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
                    _log($"Could not load sound '{file}': {ex.Message}");
                }
            }

            _effects[file] = effect;
        }

        try
        {
            effect?.Play(Math.Clamp(volume * (SoundVolume / 100f), 0, 1), 0, Math.Clamp(pan, -1, 1));
        }
        catch (Exception ex) when (ex is NoAudioHardwareException or InvalidOperationException)
        {
            // No audio device, or too many sounds at once: skip it.
        }
    }

    /// <summary>VB6 <c>PlayMusic</c>; the same song keeps playing.</summary>
    public void PlayMusic(string? file)
    {
        if (!MusicEnabled || string.IsNullOrWhiteSpace(file) || file.Trim() == "None.")
        {
            StopMusic();
            return;
        }

        file = file.Trim();
        if (string.Equals(file, _songName, StringComparison.OrdinalIgnoreCase) && MediaPlayer.State == MediaState.Playing)
        {
            return;
        }

        StopMusic();
        var path = Path.Combine(_musicDirectory, file);
        var extension = Path.GetExtension(file).ToLowerInvariant();
        if (!ClientPlatform.Files.Exists(path) || extension is not (".ogg" or ".mp3"))
        {
            if (ClientPlatform.Files.Exists(path))
            {
                _log($"Music '{file}' is in a format this client can't play ({extension}).");
            }

            return;
        }

        try
        {
            _song = Song.FromUri(file, ClientPlatform.Files.MediaUri(path));
            MediaPlayer.IsRepeating = true;
            MediaPlayer.Play(_song);
            _songName = file;
        }
        catch (Exception ex)
        {
            _log($"Could not play music '{file}': {ex.Message}");
        }
    }

    public void StopMusic()
    {
        try
        {
            MediaPlayer.Stop();
        }
        catch (Exception ex) when (ex is NoAudioHardwareException or InvalidOperationException)
        {
        }

        _song?.Dispose();
        _song = null;
        _songName = null;
    }

    public void Dispose()
    {
        StopMusic();
        foreach (var effect in _effects.Values)
        {
            effect?.Dispose();
        }
    }
}
