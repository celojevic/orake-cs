using Orake.Client.Graphics;
using Orake.Client.Platform;

namespace Orake.Client.Ui.Windows;

/// <summary>
/// An event's video (VB6 <c>HandlePlayVideo</c>, <c>PlayVideo</c>, <c>frmVideo</c>; through
/// <see cref="Core.Features.SessionFeature.PlayVideo"/>). Like VB6, nothing happens when the file isn't in
/// <c>data files\videos</c>.
/// </summary>
/// <remarks>
/// Changed from VB6: the video isn't played (VB6 played it full screen through the MCI control and hid the game
/// window until it ended); a notice with the file name is shown instead, closed by its button or after
/// <see cref="ShowMs"/>.
/// </remarks>
public sealed class VideoWindow : FormWindow
{
    /// <summary>How long the notice stays.</summary>
    public const int ShowMs = 6000;

    private readonly FormLabel _file;
    private double _shown;

    public VideoWindow(Hud hud) : base(hud, GuiWindowId.Video, "Video")
    {
        _file = Label(string.Empty, 12, 12);
        Label("Video playback is not supported in this client.", 12, 34).Colour = VbColors.Grey;
        Button("Continue", 120, 66, 80, 22, Close);
        Client.Session.PlayVideo += Play;
    }

    /// <summary>The video's file name.</summary>
    public string FileName { get; private set; } = string.Empty;

    /// <summary>VB6 <c>HandlePlayVideo</c>: shows the notice if the file exists (or always, with <paramref name="evenIfMissing"/>).</summary>
    public void Play(string fileName, bool evenIfMissing)
    {
        var path = Path.Combine(Context.Options.DataDirectory, "videos", fileName.Trim());
        if (!evenIfMissing && (fileName.Trim().Length == 0 || !ClientPlatform.Files.Exists(path)))
        {
            Context.Log($"PlayVideo: {path} not found; skipped.");
            return;
        }

        FileName = fileName.Trim();
        _file.Text = "Playing video: " + FileName;
        _shown = 0;
        Hud.SetVisible(GuiWindowId.Video, true);
    }

    public override void Update(double elapsedMs)
    {
        base.Update(elapsedMs);
        if (!Visible)
        {
            return;
        }

        _shown += elapsedMs;
        if (_shown >= ShowMs)
        {
            Close();
        }
    }

    private void Play(string fileName) => Play(fileName, evenIfMissing: false);
}
