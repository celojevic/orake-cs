using System.Globalization;
using Orake.Client.Graphics;
using Orake.Common.Game;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.Ui.Windows;

/// <summary>What became of a typed amount.</summary>
public enum CurrencyOutcome
{
    /// <summary>Nothing to do (blank text, or text the menu doesn't take); the box just closes.</summary>
    Nothing,

    /// <summary>Not a number: "Please enter a valid amount." and the box stays open.</summary>
    Invalid,

    /// <summary>A refusal message (e.g. no notes for this item); the box closes.</summary>
    Refused,

    /// <summary>Send <see cref="CurrencyResult.Amount"/> (noted when <see cref="CurrencyResult.Noted"/>).</summary>
    Send,
}

/// <summary>The outcome of the currency box's text for one menu.</summary>
public readonly record struct CurrencyResult(CurrencyOutcome Outcome, int Amount = 0, bool Noted = false, string? Message = null);

/// <summary>The item the currency box is about, as VB6 looked it up when the amount was accepted.</summary>
/// <param name="InventoryValue">VB6 <c>GetPlayerInvItemValue(MyIndex, tmpCurrencyItem)</c>.</param>
/// <param name="BankValue">VB6 <c>GetBankItemValue(tmpCurrencyItem)</c>.</param>
/// <param name="Stackable">The item is currency or stackable.</param>
/// <param name="Noted">VB6 <c>Item().Noted = 1</c> (of the inventory item, or the bank item when withdrawing).</param>
public readonly record struct CurrencyItem(int InventoryValue, int BankValue, bool Stackable, bool Noted);

/// <summary>
/// The amount rules of VB6 <c>Currency_MouseUp</c> and the currency part of <c>HandleKeyPresses</c>: the text must be
/// numeric or start with N (a noted deposit or withdrawal), and the amount is clamped to 1..what there is.
/// </summary>
public static class CurrencyInput
{
    /// <summary>
    /// VB6 <c>GetPlayerInvItemTotalValue</c>, the limit for unstackable items: it counted the inventory's slots, so it is
    /// always <see cref="MaxPlayerInventory"/>; kept.
    /// </summary>
    public const int InventoryTotalValue = MaxPlayerInventory;

    /// <summary>VB6's message for an amount that isn't one.</summary>
    public const string InvalidMessage = "Please enter a valid amount.";

    /// <summary>The longest amount that can be typed (VB6 had no limit; long text only overflowed the box).</summary>
    public const int MaxLength = 20;

    public static CurrencyResult Resolve(CurrencyMenu menu, string text, CurrencyItem item)
    {
        var notedPrefix = text.StartsWith('N') || text.StartsWith('n');
        if (!IsNumeric(text) && !notedPrefix)
        {
            return text.Trim().Length == 0 ? new CurrencyResult(CurrencyOutcome.Nothing) : new CurrencyResult(CurrencyOutcome.Invalid, Message: InvalidMessage);
        }

        var stackLimit = item.Stackable ? item.InventoryValue : InventoryTotalValue;
        switch (menu)
        {
            case CurrencyMenu.Drop:
                return Send(Clamp(Val(text), item.InventoryValue));
            case CurrencyMenu.Deposit:
                if (notedPrefix)
                {
                    return item.Noted
                        ? Send(Clamp(Val(text[1..]), stackLimit), noted: true)
                        : new CurrencyResult(CurrencyOutcome.Refused, Message: "The bank does not carry this item!");
                }

                return Send(Clamp(Val(text), stackLimit));
            case CurrencyMenu.Withdraw:
                if (notedPrefix)
                {
                    return item.Noted
                        ? Send(Clamp(Val(text[1..]), item.BankValue), noted: true)
                        : new CurrencyResult(CurrencyOutcome.Refused, Message: "The bank does not carry notes for this item");
                }

                return Send(Clamp(Val(text), item.BankValue));
            case CurrencyMenu.Trade:
                return IsNumeric(text) ? Send(Clamp(Val(text), item.InventoryValue)) : new CurrencyResult(CurrencyOutcome.Nothing);
            case CurrencyMenu.Sell:
                return Send(Clamp(Val(text), stackLimit));
            case CurrencyMenu.AddAuction:
                return Send(Clamp(Val(text), item.BankValue));
            default:
                return new CurrencyResult(CurrencyOutcome.Nothing);
        }

        static CurrencyResult Send(int amount, bool noted = false) => new(CurrencyOutcome.Send, amount, noted);
    }

    /// <summary>
    /// VB6 <c>If Int(Val(s)) &gt; max Then s = max</c>, <c>If Int(Val(s)) &lt; 1 Then s = "1"</c>, then <c>Val(s)</c>
    /// passed to a Long (so a fraction rounds half to even).
    /// </summary>
    public static int Clamp(double value, int max)
    {
        if (Math.Floor(value) > max)
        {
            value = max;
        }

        if (Math.Floor(value) < 1)
        {
            value = 1;
        }

        return (int)Math.Round(value, MidpointRounding.ToEven);
    }

    /// <summary>VB6 <c>IsNumeric</c> for what can be typed: a number, with optional spaces, sign, decimals and exponent.</summary>
    public static bool IsNumeric(string text) =>
        text.Trim().Length > 0 && double.TryParse(text.Trim(), NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out _);

    /// <summary>VB6 <c>Val</c>: the number at the start of the text (spaces are skipped), 0 when there is none.</summary>
    public static double Val(string text)
    {
        var s = new string(text.Where(c => c is not (' ' or '\t' or '\n' or '\r')).ToArray());
        var end = 0;
        if (end < s.Length && s[end] is '+' or '-')
        {
            end++;
        }

        while (end < s.Length && char.IsAsciiDigit(s[end]))
        {
            end++;
        }

        if (end < s.Length && s[end] == '.')
        {
            end++;
            while (end < s.Length && char.IsAsciiDigit(s[end]))
            {
                end++;
            }
        }

        if (end < s.Length && s[end] is 'e' or 'E')
        {
            var exponent = end + 1;
            if (exponent < s.Length && s[exponent] is '+' or '-')
            {
                exponent++;
            }

            if (exponent < s.Length && char.IsAsciiDigit(s[exponent]))
            {
                end = exponent;
                while (end < s.Length && char.IsAsciiDigit(s[end]))
                {
                    end++;
                }
            }
        }

        return double.TryParse(s[..end], NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value) ? value : 0;
    }
}

/// <summary>
/// The "how many?" box in the chat box's place (VB6 <c>DrawCurrency</c>, <c>Currency_MouseDown</c>/<c>MouseUp</c> and
/// the currency part of <c>HandleKeyPresses</c>): for dropping, depositing, withdrawing, offering, selling a stack or
/// listing a bank item at the market. Other windows open it with <see cref="Hud.AskCurrency"/> (or <see cref="Open"/>,
/// which supplies VB6's question); it works on <see cref="Hud.CurrencyMenu"/>, <see cref="Hud.CurrencyText"/> and
/// <see cref="Hud.CurrencyItem"/>. The market's amount is handed to <see cref="AuctionAmountChosen"/>.
/// </summary>
public sealed class CurrencyWindow : HudWindow
{
    private double _blink;
    private bool _showCaret = true;
    private bool _acceptPressed;
    private bool _closePressed;
    private int _hoverSound;

    public CurrencyWindow(Hud hud)
        : base(hud, GuiWindowId.Currency)
    {
        // VB6 HandlePlayerInv/HandlePlayerInvUpdate/HandlePlayerWornEq/HandleUpdateItem closed the box ("changes to
        // inventory, need to clear any drop menu").
        hud.Context.Client.Items.InventoryChanged += () => hud.SetVisible(GuiWindowId.Currency, false);
        hud.Context.Client.Items.ItemUpdated += _ => hud.SetVisible(GuiWindowId.Currency, false);
    }

    /// <summary>A bank item and amount were chosen for the market (VB6 <c>CurrentAuctionselection</c>/<c>CurrentAuctionValue</c>).</summary>
    public event Action<int, int>? AuctionAmountChosen;

    /// <summary>VB6 <c>CurrencyMenu</c>.</summary>
    public CurrencyMenu Menu => Hud.CurrencyMenu;

    /// <summary>VB6 <c>tmpCurrencyItem</c>: the inventory slot, or the bank slot for withdrawing and the market.</summary>
    public int Slot => Hud.CurrencyItem;

    /// <summary>VB6 <c>CurrencyText</c>.</summary>
    public string Question => Hud.CurrencyText;

    /// <summary>VB6 <c>sDialogue</c>: what has been typed.</summary>
    public string Text { get; private set; } = string.Empty;

    public override bool WantsTextInput => true;

    /// <summary>VB6's question for each menu.</summary>
    public static string QuestionFor(CurrencyMenu menu) => menu switch
    {
        CurrencyMenu.Drop => "How many do you want to drop?",
        CurrencyMenu.Deposit => "How many do you want to deposit?",
        CurrencyMenu.Withdraw => "How many do you want to withdraw?",
        CurrencyMenu.Trade => "How many do you want to trade?",
        CurrencyMenu.Sell => "How many do you want to sell?",
        CurrencyMenu.AddAuction => "How many do you want to add to auction?",
        _ => string.Empty,
    };

    /// <summary>
    /// Opens the box (VB6: <c>CurrencyMenu = n</c>, <c>CurrencyText = ...</c>, <c>tmpCurrencyItem = slot</c>,
    /// <c>sDialogue = ""</c>, <c>GUIWindow(GUI_CURRENCY).visible = True</c>, <c>inChat = True</c>).
    /// </summary>
    public void Open(CurrencyMenu menu, int slot, string? question = null)
    {
        Text = string.Empty;
        _acceptPressed = _closePressed = false;
        Hud.AskCurrency(menu, question ?? QuestionFor(menu), slot);
    }

    /// <summary>VB6 <c>sDialogue = ""</c> when the box is opened.</summary>
    public override void Opened()
    {
        Text = string.Empty;
        _acceptPressed = _closePressed = false;
    }

    /// <summary>The caret blink (VB6 <c>chatShowLine</c>, every 500 ms).</summary>
    public override void Update(double elapsedMs)
    {
        _blink += elapsedMs;
        if (_blink >= 500)
        {
            _blink -= 500;
            _showCaret = !_showCaret;
        }
    }

    /// <summary>VB6 <c>DrawCurrency</c>.</summary>
    public override void Draw()
    {
        var (x, y, width, height) = (Area.X, Area.Y, Area.Width, Area.Height);
        var georgia = R.Fonts.Georgia;
        R.RenderTexture(TextureSet.Gui, 18, x, y, 0, 0, width, height, width, height);
        R.RenderText(georgia, Question, x + ((width / 2f) - (georgia.Width(Question) / 2f)), y + 47, VbColors.White);
        R.RenderText(georgia, Text + (_showCaret ? "|" : string.Empty), x + 44, y + 63, VbColors.White);
        DrawLink("Accept", y + 98, 1, _acceptPressed, VbColors.Grey, VbColors.BrightGreen, VbColors.Green);
        DrawLink("Close", y + 115, 2, _closePressed, VbColors.Black, VbColors.White, VbColors.Grey);
    }

    /// <summary>VB6 <c>Currency_MouseDown</c>: presses [Accept] or [Close].</summary>
    public override void MouseDown(MouseButton button)
    {
        _acceptPressed = OverButton("[Accept]", 96);
        _closePressed = OverButton("[Close]", 114);
    }

    /// <summary>
    /// VB6 <c>Currency_MouseUp</c>: a released [Accept] sends the amount; any mouse up in the box then closes it,
    /// except after an amount that isn't a number.
    /// </summary>
    public override void MouseUp(MouseButton button)
    {
        if (OverButton("[Accept]", 96) && _acceptPressed)
        {
            if (!Submit())
            {
                _acceptPressed = false;
                return;
            }

            Hud.PlaySound(Hud.SoundButtonClick);
        }

        if (OverButton("[Close]", 114) && _closePressed)
        {
            Hud.PlaySound(Hud.SoundButtonClick);
        }

        Hud.SetVisible(GuiWindowId.Currency, false);
        Hud.Chat.Close();
    }

    /// <summary>
    /// The currency part of VB6 <c>HandleKeyPresses</c>: typing, backspace, and Enter to send. (VB6 left the box open
    /// after Enter, until the inventory changed or the player walked; it closes once the amount is sent here.)
    /// </summary>
    public override void TextInput(char c)
    {
        switch (c)
        {
            case '\b':
                if (Text.Length > 0)
                {
                    Text = Text[..^1];
                }

                break;
            case '\r' or '\n':
                if (Submit())
                {
                    Hud.SetVisible(GuiWindowId.Currency, false);
                }

                break;
            case '\t':
                break;
            default:
                if (!char.IsControl(c) && Text.Length < CurrencyInput.MaxLength)
                {
                    Text += c;
                }

                break;
        }
    }

    /// <summary>VB6: closing resets the box (<c>tmpCurrencyItem = 0</c>, <c>CurrencyMenu = 0</c>, <c>sDialogue = ""</c>) and gives the chat box back.</summary>
    public override void Closed()
    {
        Hud.CurrencyMenu = CurrencyMenu.None;
        Hud.CurrencyItem = 0;
        Text = string.Empty;
        _acceptPressed = _closePressed = false;
        Hud.InChat = false;
    }

    /// <summary>Sends the typed amount; false when it wasn't a number (the box stays open).</summary>
    private bool Submit()
    {
        var result = CurrencyInput.Resolve(Menu, Text, CurrentItem());
        switch (result.Outcome)
        {
            case CurrencyOutcome.Invalid:
                Hud.CreateBattleMsg(result.Message!, ChatColor.BrightRed);
                return false;
            case CurrencyOutcome.Refused:
                Hud.CreateBattleMsg(result.Message!, ChatColor.BrightCyan);
                return true;
            case CurrencyOutcome.Send:
                Send(result.Amount, result.Noted);
                return true;
            default:
                return true;
        }
    }

    private void Send(int amount, bool noted)
    {
        switch (Menu)
        {
            case CurrencyMenu.Drop:
                Client.Items.SendDropItem(Slot, amount);
                break;
            case CurrencyMenu.Deposit:
                Client.ShopBank.SendDepositItem(Slot, amount, noted);
                break;
            case CurrencyMenu.Withdraw:
                Client.ShopBank.SendWithdrawItem(Slot, amount, noted);
                break;
            case CurrencyMenu.Trade:
                Client.Trade.SendTradeItem(Slot, amount);
                break;
            case CurrencyMenu.Sell:
                Client.ShopBank.SendSellItem(Slot, amount);
                break;
            case CurrencyMenu.AddAuction:
                // VB6 also closed the bank window and stopped picking (IsPickingAuction = False).
                Hud.SetVisible(GuiWindowId.Bank, false);
                Hud.PickingAuction = false;
                AuctionAmountChosen?.Invoke(Slot, amount);
                break;
        }
    }

    private CurrencyItem CurrentItem()
    {
        var items = State.Items;
        var inventory = Slot is >= 1 and <= MaxPlayerInventory ? items.Inventory[Slot] : null;
        var bank = State.Economy.Bank;
        var bankItemNum = 0;
        var bankValue = 0;
        if (Slot is >= 1 and <= MaxBank)
        {
            bankItemNum = bank.Items[Slot].ItemNum;
            bankValue = bank.Items[Slot].Value;
        }

        var itemNum = Menu is CurrencyMenu.Withdraw or CurrencyMenu.AddAuction ? bankItemNum : inventory?.ItemNum ?? 0;
        var item = items.Item(itemNum);
        var stackable = item is not null && (item.Type == (byte)ItemType.Currency || item.Stackable != 0);
        return new CurrencyItem(inventory?.Value ?? 0, bankValue, stackable, item?.Noted == 1);
    }

    /// <summary>VB6's hit test for the links: the bracketed default-font width, centred, 14 pixels high.</summary>
    private bool OverButton(string caption, int offsetY)
    {
        var width = R.TextWidth(caption);
        var x = Area.X + ((Area.Width / 2f) - (width / 2f));
        return Mouse.X >= x && Mouse.X <= x + width && Mouse.Y >= Area.Y + offsetY && Mouse.Y <= Area.Y + offsetY + 14;
    }

    /// <summary>A text link drawn as VB6 did: pressed, hovered (with the hover sound) or normal.</summary>
    private void DrawLink(string caption, int y, int soundId, bool pressed, int pressedColour, int hoverColour, int normalColour)
    {
        var georgia = R.Fonts.Georgia;
        var width = georgia.Width(caption);
        var x = Area.X + ((Area.Width / 2f) - (width / 2f));
        int colour;
        if (pressed)
        {
            colour = pressedColour;
        }
        else if (Mouse.X >= x && Mouse.X <= x + width && Mouse.Y >= y && Mouse.Y <= y + 14)
        {
            colour = hoverColour;
            if (_hoverSound != soundId)
            {
                Hud.PlaySound(Hud.SoundButtonHover);
                _hoverSound = soundId;
            }
        }
        else
        {
            colour = normalColour;
            if (_hoverSound == soundId)
            {
                _hoverSound = 0;
            }
        }

        R.RenderText(georgia, caption, x, y, colour);
    }
}
