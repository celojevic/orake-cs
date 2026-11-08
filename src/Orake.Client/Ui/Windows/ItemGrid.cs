using Microsoft.Xna.Framework;
using Orake.Client.Graphics;
using Orake.Common.Game;

namespace Orake.Client.Ui.Windows;

/// <summary>
/// The item grids of the shop, bank and trade windows (VB6 <c>DrawShop</c>/<c>DrawBank</c>/<c>DrawTrade</c> and the
/// <c>IsShopItem</c>/<c>IsBankItem</c>/<c>IsTradeItem</c> hit tests): slot positions, the stack amount text and its colour.
/// </summary>
public static class ItemGrid
{
    /// <summary>VB6 <c>PIC_X</c>/<c>PIC_Y</c>: an icon is 32 pixels square (hit tests include the far edge).</summary>
    public const int IconSize = 32;

    /// <summary>
    /// The top-left of slot <paramref name="slot"/> (1-based) of a grid starting at (<paramref name="left"/>,
    /// <paramref name="top"/>) with <paramref name="columns"/> columns and the given gaps (VB6
    /// <c>Left + ((OffsetX + 32) * ((I - 1) Mod Columns))</c>, <c>Top + ((OffsetY + 32) * ((I - 1) \ Columns))</c>).
    /// </summary>
    public static Point SlotPosition(int left, int top, int offsetX, int offsetY, int columns, int slot) =>
        new(left + ((offsetX + IconSize) * ((slot - 1) % columns)), top + ((offsetY + IconSize) * ((slot - 1) / columns)));

    /// <summary>VB6's inclusive icon hit test: <c>X &gt;= Left And X &lt;= Left + 32</c> (and the same for Y).</summary>
    public static bool IconContains(Point slot, int x, int y) =>
        x >= slot.X && x <= slot.X + IconSize && y >= slot.Y && y <= slot.Y + IconSize;

    /// <summary>
    /// The colour of a stack amount: white under a million, yellow up to ten million, bright green above. VB6 left
    /// exactly 1,000,000 and 10,000,000 at the previous slot's colour; they are white here.
    /// </summary>
    public static int StackColour(int amount) => amount switch
    {
        < 1_000_000 => VbColors.White,
        > 1_000_000 and < 10_000_000 => VbColors.Yellow,
        > 10_000_000 => VbColors.BrightGreen,
        _ => VbColors.White,
    };

    /// <summary>
    /// An item icon with its stack amount (when more than one) at (x - 4, y + <paramref name="amountOffsetY"/>), as the
    /// VB6 grid loops drew them.
    /// </summary>
    public static void DrawItem(Renderer r, ItemDefinition item, int amount, int x, int y, int amountOffsetY = 22)
    {
        Tooltips.DrawItemIcon(r, item, x, y);
        if (amount > 1)
        {
            r.RenderText(Tooltips.ConvertCurrency(amount), x - 4, y + amountOffsetY, StackColour(amount));
        }
    }
}

/// <summary>Window backgrounds for the W2 windows.</summary>
public static class WindowArt
{
    /// <summary>
    /// A window's GUI picture stretched over its area, as the VB6 <c>DrawX</c> routines did
    /// (<c>RenderTexture Tex_GUI(n), x, y, 0, 0, w, h, w, h</c>). Without the game's art (64x64 placeholders, which a
    /// full-window source rectangle falls outside of) the 9-slice box is drawn instead, so the window still shows.
    /// </summary>
    public static void Background(Renderer r, int gui, int x, int y, int width, int height)
    {
        if (r.Textures.HasArt)
        {
            r.RenderTexture(TextureSet.Gui, gui, x, y, 0, 0, width, height, width, height);
        }
        else
        {
            r.RenderTextureRectangle(x, y, width, height);
        }
    }

    public static void Background(Renderer r, int gui, GuiWindow area) => Background(r, gui, area.X, area.Y, area.Width, area.Height);
}
