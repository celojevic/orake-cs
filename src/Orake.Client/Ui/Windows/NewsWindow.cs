using Orake.Client.Graphics;

namespace Orake.Client.Ui.Windows;

/// <summary>
/// The news splash shown after entering the game (VB6 <c>HandleSendNews</c>, <c>DrawNews</c>): GUI 34 in the middle of
/// the screen with the server's news text. Any mouse click (<see cref="Hud"/>) or walking closes it.
/// </summary>
public sealed class NewsWindow : HudWindow
{
    public NewsWindow(Hud hud)
        : base(hud, GuiWindowId.News)
    {
        hud.Context.Client.Session.NewsShown += text =>
        {
            Text = text;
            hud.SetVisible(GuiWindowId.News, true);
        };
    }

    /// <summary>VB6 <c>NewsText</c>.</summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>VB6 <c>DrawNews</c>: centred on the screen whatever the window's rectangle (0, 0).</summary>
    public override void Draw()
    {
        var (width, height) = (Area.Width, Area.Height);
        var x = GuiLayout.VbLong((Layout.ScreenWidth / 2.0) - (width / 2.0));
        var y = GuiLayout.VbLong((Layout.ScreenHeight / 2.0) - (height / 2.0));
        R.RenderTexture(TextureSet.Gui, 34, x, y - 55, 0, 0, width, height, width, height);
        R.RenderText(ChatBuffer.WordWrap(Text, width - 70, R.TextWidth), x + 35, y, VbColors.White);
    }
}
