using Microsoft.Xna.Framework;
using Orake.Client.Core.Features;
using Orake.Client.Core.State;
using Orake.Client.Graphics;

namespace Orake.Client.Ui.Windows;

/// <summary>
/// The recipe choice drawn in the chat box's place (VB6 <c>DrawRecipeSelector</c>, <c>RecipeSelector_MouseUp</c>, its
/// case in <c>HandleMouseScroll</c>; opened by <c>HandlePossibleRecipes</c>). Eight recipes at a time (red when we can't
/// make them), arrows to scroll, Cancel; a left click makes one, a right click opens the amount menu
/// (<see cref="CraftingFeature.PossibleAmounts"/>).
/// </summary>
/// <remarks>
/// Changed from VB6: row n showed recipe <c>RecipeStart + (RecipeStart + n - 1)</c>, so scrolling skipped recipes; it
/// shows <c>RecipeStart + n</c>. The wheel scrolled while <c>RecipeStart * 3</c> was below the count; it uses the
/// arrow's limit. A mouse down on the selector no longer also clicks the map behind it.
/// </remarks>
public sealed class RecipeSelectorWindow : HudWindow
{
    /// <summary>Recipes shown at once.</summary>
    public const int VisibleRows = 8;

    /// <summary>The <see cref="HoverAt"/> value for the Cancel line.</summary>
    public const int Cancel = -1;

    private IReadOnlyList<PossibleRecipe> _offered = [];
    private bool _amountMenu;
    private int _amountRecipe;
    private Point _amountAt;

    public RecipeSelectorWindow(Hud hud) : base(hud, GuiWindowId.RecipeSelector)
    {
        Client.Crafting.RecipesOffered += Offer;
    }

    /// <summary>VB6 <c>RecipeStart</c>: the first recipe shown (1-based).</summary>
    public int RecipeStart { get; private set; } = 1;

    /// <summary>The recipes on offer (VB6 <c>PossibleRecipes</c>/<c>CanDoPossibleRecipes</c>); kept here because choosing one clears the core's copy.</summary>
    public IReadOnlyList<PossibleRecipe> Offered => _offered;

    /// <summary>VB6 <c>HandlePossibleRecipes</c>: shows the choice (from the top), or hides it for an empty list.</summary>
    public void Offer(IReadOnlyList<PossibleRecipe> offered)
    {
        _offered = offered.ToArray();
        _amountMenu = false;
        RecipeStart = 1;
        Hud.ShowRecipeSelector = _offered.Count > 0;
        Hud.InChat = _offered.Count > 0;
    }

    /// <summary>The recipe (1-based index into the offer) on row <paramref name="row"/> (0-7), or 0 past the end.</summary>
    public static int RecipeOnRow(int recipeStart, int row, int count) => recipeStart + row is var n && n >= 1 && n <= count ? n : 0;

    /// <summary>The arrows and the wheel: one recipe at a time, while there are more below (VB6 <c>RecipeStart + 7 &lt; count</c>).</summary>
    public static int Scroll(int recipeStart, int count, bool down) => down
        ? recipeStart + VisibleRows - 1 < count ? recipeStart + 1 : recipeStart
        : recipeStart > 1 ? recipeStart - 1 : recipeStart;

    /// <summary>
    /// What a click with <paramref name="button"/> on recipe <paramref name="hover"/> does (VB6 <c>RecipeSelector_MouseUp</c>):
    /// a left click makes one of it; a right click opens the amount menu (null). Returns the (recipe number, count) to send.
    /// </summary>
    public static (int Recipe, int Count)? Choose(IReadOnlyList<PossibleRecipe> offered, int hover, MouseButton button) =>
        hover >= 1 && hover <= offered.Count && button == MouseButton.Left ? (offered[hover - 1].Recipe, 1) : null;

    /// <summary>The amount menu's choice <paramref name="amountIndex"/> (1-based) for offer <paramref name="recipe"/>.</summary>
    public static (int Recipe, int Count)? ChooseAmount(IReadOnlyList<PossibleRecipe> offered, int recipe, int amountIndex) =>
        amountIndex >= 1 && amountIndex <= CraftingFeature.PossibleAmounts.Count && recipe >= 1 && recipe <= offered.Count
            ? (offered[recipe - 1].Recipe, CraftingFeature.PossibleAmounts[amountIndex - 1])
            : null;

    /// <summary>VB6 <c>DrawRecipeSelector</c>.</summary>
    public override void Draw()
    {
        var chat = Area;
        var font = R.Fonts.Georgia;
        R.RenderTexture(TextureSet.Gui, 19, chat.X, chat.Y, 0, 0, chat.Width, chat.Height, chat.Width, chat.Height);
        var hover = _amountMenu ? 0 : HoverAt(Mouse);
        for (var row = 0; row < VisibleRows; row++)
        {
            var n = RecipeOnRow(RecipeStart, row, _offered.Count);
            if (n == 0)
            {
                continue;
            }

            var (x, y, _) = RowPlace(row);
            var text = RecipeName(n);
            var shift = 0;
            if (hover == n)
            {
                text = ">> " + text + " <<";
                shift = font.Width(">> ");
            }

            R.RenderText(font, text, x - shift, y, _offered[n - 1].CanMake ? VbColors.White : VbColors.Red);
        }

        R.RenderTexture(TextureSet.Button, 15, chat.X + 420, chat.Y + 15, 0, 0, 32, 32, 32, 32);
        R.RenderTexture(TextureSet.Button, 16, chat.X + 420, chat.Y + 100, 0, 0, 32, 32, 32, 32);
        var (cx, cy, _) = CancelPlace();
        var cancel = "Cancel";
        var cancelShift = 0;
        if (hover == Cancel)
        {
            cancel = ">> Cancel <<";
            cancelShift = font.Width(">> ");
        }

        R.RenderText(font, cancel, cx - cancelShift, cy, VbColors.White);
        if (_amountMenu)
        {
            DrawAmountMenu();
        }
    }

    /// <summary>VB6 <c>DrawRecipeSelector</c>'s last check: the amount menu closes when the mouse leaves it.</summary>
    public override void Update(double elapsedMs)
    {
        var box = _amountMenu ? AmountMenuBounds() : Rectangle.Empty;
        if (_amountMenu && (Mouse.X < box.X || Mouse.X > box.Right || Mouse.Y < box.Y || Mouse.Y > box.Bottom))
        {
            _amountMenu = false;
        }
    }

    /// <summary>VB6 <c>RecipeSelector_MouseUp</c>.</summary>
    public override void MouseUp(MouseButton button)
    {
        var hover = _amountMenu ? 0 : HoverAt(Mouse);
        if (hover >= 1 && hover <= _offered.Count)
        {
            if (button == MouseButton.Right)
            {
                OpenAmountMenu(hover);
            }
            else if (Choose(_offered, hover, button) is { } choice)
            {
                Close();
                Client.Crafting.SendSelectRecipe(choice.Recipe, choice.Count);
            }
        }

        var chat = Area;
        if (Mouse.X >= chat.X + 420 && Mouse.X <= chat.X + 420 + 19)
        {
            if (Mouse.Y >= chat.Y + 15 && Mouse.Y <= chat.Y + 15 + 19)
            {
                RecipeStart = Scroll(RecipeStart, _offered.Count, down: false);
            }
            else if (Mouse.Y >= chat.Y + 100 && Mouse.Y <= chat.Y + 100 + 19)
            {
                RecipeStart = Scroll(RecipeStart, _offered.Count, down: true);
            }
        }

        if (hover == Cancel)
        {
            Close();
        }

        if (_amountMenu && ChooseAmount(_offered, _amountRecipe, AmountAt(Mouse)) is { } amount)
        {
            Client.Crafting.SendSelectRecipe(amount.Recipe, amount.Count);
            Close();
        }
    }

    /// <summary>VB6 <c>HandleMouseScroll</c> over the chat box (the chat text scrolls too).</summary>
    public override bool MouseScroll(bool down)
    {
        RecipeStart = Scroll(RecipeStart, _offered.Count, down);
        return false;
    }

    public override void Closed() => _amountMenu = false;

    /// <summary>
    /// VB6 <c>HoverRecipe</c>: the recipe (1-based) whose name is under the point, <see cref="Cancel"/> for the
    /// Cancel line, or 0.
    /// </summary>
    public int HoverAt(Point p)
    {
        for (var row = 0; row < VisibleRows; row++)
        {
            var n = RecipeOnRow(RecipeStart, row, _offered.Count);
            if (n == 0)
            {
                continue;
            }

            var (x, y, width) = RowPlace(row);
            if (p.X >= x && p.X <= x + width && p.Y >= y && p.Y <= y + 14)
            {
                return n;
            }
        }

        var (cx, cy, cw) = CancelPlace();
        return p.X >= cx && p.X <= cx + cw && p.Y >= cy && p.Y <= cy + 14 ? Cancel : 0;
    }

    private void Close()
    {
        Hud.ShowRecipeSelector = false;
        Hud.InChat = false;
    }

    private string RecipeName(int n)
    {
        var recipe = _offered[n - 1].Recipe;
        var recipes = State.Items.Recipes;
        return recipe >= 1 && recipe < recipes.Length ? recipes[recipe].Name.Trim() : string.Empty;
    }

    /// <summary>A recipe line's position and width: centred in the chat box, 14 pixels apart from 10 down.</summary>
    private (int X, int Y, int Width) RowPlace(int row)
    {
        var chat = Area;
        var width = R.Fonts.Georgia.Width(RecipeName(RecipeOnRow(RecipeStart, row, _offered.Count)));
        return (GuiLayout.VbLong(chat.X + (chat.Width / 2.0) - (width / 2.0)), chat.Y + 10 + (row * 14), width);
    }

    private (int X, int Y, int Width) CancelPlace()
    {
        var chat = Area;
        var width = R.Fonts.Georgia.Width("Cancel");
        return (GuiLayout.VbLong(chat.X + (chat.Width / 2.0) - (width / 2.0)), chat.Y + chat.Height - 24, width);
    }

    /// <summary>VB6 sets <c>RecipeAmountBaseX/Y</c> at the mouse, moved up when the menu would leave the screen.</summary>
    private void OpenAmountMenu(int recipe)
    {
        _amountMenu = true;
        _amountRecipe = recipe;
        _amountAt = Mouse;
        if (_amountAt.Y + AmountMenuHeight > Layout.ScreenHeight)
        {
            _amountAt.Y = _amountAt.Y - AmountMenuHeight + 16;
        }
    }

    private static int AmountMenuHeight => (CraftingFeature.PossibleAmounts.Count * 18) + 10;

    private static string AmountText(int amount) => amount == -1 ? "Make - All" : "Make - " + amount;

    private Rectangle AmountMenuBounds()
    {
        var width = CraftingFeature.PossibleAmounts.Max(a => R.Fonts.Georgia.Width(AmountText(a) + " <<") + 10);
        return new Rectangle(_amountAt.X, _amountAt.Y, width, AmountMenuHeight);
    }

    /// <summary>VB6 <c>HoverRecipeAmount</c>: the amount line (1-based) under the point, or 0.</summary>
    private int AmountAt(Point p)
    {
        var box = AmountMenuBounds();
        var y = box.Y + 5;
        for (var i = 1; i <= CraftingFeature.PossibleAmounts.Count; i++, y += 18)
        {
            if (p.X >= box.X && p.X <= box.Right && p.Y >= y && p.Y < y + 16)
            {
                return i;
            }
        }

        return 0;
    }

    private void DrawAmountMenu()
    {
        var box = AmountMenuBounds();
        R.RenderTextureRectangle(box.X, box.Y, box.Width, box.Height);
        var hover = AmountAt(Mouse);
        var y = box.Y + 5;
        for (var i = 1; i <= CraftingFeature.PossibleAmounts.Count; i++, y += 18)
        {
            var text = AmountText(CraftingFeature.PossibleAmounts[i - 1]) + (hover == i ? " <<" : string.Empty);
            R.RenderText(R.Fonts.Georgia, text, box.X + 5, y, VbColors.White);
        }
    }
}
