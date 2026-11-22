using Orake.Client.Graphics;

namespace Orake.Client.Ui.Windows;

/// <summary>
/// The tips and tricks pages opened by clicking the top-left corner (VB6 <c>DrawTipsAndTricks</c>,
/// <c>TipsAndTricks_MouseDown</c>, <c>TipsAndTricksPage()</c>): five full-screen pictures with page arrows; the last
/// page links to Discord and the wiki. Any other click closes it.
/// </summary>
/// <remarks>
/// VB6 "closed" it by clearing <c>CanDrawTipsAndTricks</c> but left the window visible, so it kept swallowing map clicks
/// until the player walked; closing now hides it.
/// </remarks>
public sealed class TipsAndTricksWindow(Hud hud) : HudWindow(hud, GuiWindowId.TipsAndTricks), ICyclePages
{
    /// <summary>VB6 <c>MAX_TIPSANDTRICKS</c> and the GUI picture of each page (VB6 <c>loadData</c>).</summary>
    public static readonly int[] PagePictures = [0, 47, 37, 53, 45, 54];

    private bool _friendsWereOpen;

    /// <summary>VB6 <c>CurTipsAndTricksPage</c>, 1-5.</summary>
    public int Page { get; private set; } = 1;

    private static int PageCount => PagePictures.Length - 1;

    /// <summary>VB6 <c>HandleMouseDown</c>'s corner click: opens the pages and hides the friends list meanwhile.</summary>
    public void Show()
    {
        Hud.SetVisible(Id, true);
        if (Hud.IsVisible(GuiWindowId.Friends))
        {
            Hud.SetVisible(GuiWindowId.Friends, false);
            _friendsWereOpen = true;
        }
    }

    public void CyclePage() => Page = Page >= PageCount ? 1 : Page + 1;

    public override void Draw()
    {
        var a = Area;
        R.RenderTexture(TextureSet.Gui, PagePictures[Page], a.X, a.Y, 0, 0, a.Width, a.Height, a.Width, a.Height);
        R.RenderTexture(TextureSet.Gui, 43, a.X + 20, a.Y + 300, 0, 0, 32, 32, 32, 32);
        R.RenderTexture(TextureSet.Gui, 44, a.X + 750, a.Y + 300, 0, 0, 32, 32, 32, 32);
    }

    public override void MouseDown(MouseButton button)
    {
        var (x, y) = (Area.X, Area.Y);
        var clicked = false;
        if (MouseOver(x + 20, y + 300, 32, 32))
        {
            Page = Page <= 1 ? PageCount : Page - 1;
            clicked = true;
        }
        else if (MouseOver(x + 750, y + 300, 32, 32))
        {
            CyclePage();
            clicked = true;
        }

        if (Page == PageCount)
        {
            if (MouseOver(x + 490, y + 200, 210, 25))
            {
                Hud.OpenUrl("https://discord.gg/yzbRwJK");
                clicked = true;
            }

            if (MouseOver(x + 505, y + 285, 175, 25))
            {
                Hud.OpenUrl("https://orake.fandom.com/wiki/Orake_Wikia");
                clicked = true;
            }
        }

        if (!clicked)
        {
            Hud.SetVisible(Id, false);
        }
    }

    public override void Closed()
    {
        if (_friendsWereOpen)
        {
            Hud.SetVisible(GuiWindowId.Friends, true);
            _friendsWereOpen = false;
        }
    }
}
