using System.Globalization;
using Orake.Common.Game;
using Orake.Common.Persistence;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.Ui;

/// <summary>The market text field that has the keyboard (VB6 <c>Market_SearchSet</c>, <c>Market_Amount1Set</c> ...).</summary>
public enum MarketField
{
    None,
    Search,
    Amount1,
    Price1,
    Amount2,
    Price2,
}

/// <summary>
/// The player market's client-side state and rules shared by the market list and the market trade window (VB6
/// <c>modMarket</c>: <c>MarketSlot()</c>, <c>Market_*</c>, <c>MyMarket1/2</c>, <c>Market1/2*</c>, <c>SortMarketData</c>,
/// <c>CheckMyMarket</c>, <c>SearchItem</c>, <c>OpenMarketList</c>, and the market part of <c>HandleKeyPresses</c>).
/// Renderer-free so it can be tested.
/// </summary>
public sealed class MarketSession
{
    /// <summary>VB6 <c>MARKET_MAX_LIST</c>: listings per page.</summary>
    public const int ListSize = 10;

    /// <summary>VB6 <c>HandleKeyPresses</c>: amount and price fields take up to 9 characters ...</summary>
    public const int MaxFieldLength = 9;

    /// <summary>... and a number above this is replaced by it.</summary>
    public const int MaxFieldValue = 500_000_000;

    /// <summary>VB6 <c>MARKET_STATUS_*</c>.</summary>
    public const byte StatusNone = 0, StatusAvailable = 1, StatusSold = 2, StatusExpired = 3;

    /// <summary>VB6 <c>MarketSlot()</c>: the n-th listed market slot (1-based), 0 past the last.</summary>
    public int[] Slots { get; } = new int[MaxMarketData + 1];

    /// <summary>VB6 <c>Market_HighIndex</c>: rows the list pages through.</summary>
    public int HighIndex { get; set; }

    /// <summary>VB6 <c>Market_MaxPage</c>.</summary>
    public int MaxPage { get; set; }

    /// <summary>VB6 <c>Market_CurPage</c> (0-based).</summary>
    public int CurPage { get; set; }

    /// <summary>VB6 <c>Market_CurSelected</c>: the selected market slot, 0 for none.</summary>
    public int CurSelected { get; set; }

    public MarketField Focus { get; set; }

    public string SearchText { get; set; } = string.Empty;

    public string Amount1Text { get; set; } = string.Empty;

    public string Price1Text { get; set; } = string.Empty;

    public string Amount2Text { get; set; } = string.Empty;

    public string Price2Text { get; set; } = string.Empty;

    /// <summary>VB6 <c>MyMarket1</c>/<c>MyMarket2</c>: the market slots of our two listings (0 = none).</summary>
    public int MyMarket1 { get; set; }

    public int MyMarket2 { get; set; }

    /// <summary>VB6 <c>Market1ItemNum</c>/<c>Market2ItemNum</c>: the item listed, or picked from the inventory to list.</summary>
    public int Market1ItemNum { get; set; }

    public int Market2ItemNum { get; set; }

    public int Market1Amount { get; set; }

    public int Market1Price { get; set; }

    public int Market2Amount { get; set; }

    public int Market2Price { get; set; }

    /// <summary>VB6 <c>SearchLastIndex</c>: where the next search with the same text starts.</summary>
    public int SearchLastIndex { get; set; } = 1;

    /// <summary>VB6 <c>LastSearch</c>.</summary>
    public string LastSearch { get; set; } = string.Empty;

    /// <summary>The text of a field.</summary>
    public string this[MarketField field]
    {
        get => field switch
        {
            MarketField.Search => SearchText,
            MarketField.Amount1 => Amount1Text,
            MarketField.Price1 => Price1Text,
            MarketField.Amount2 => Amount2Text,
            MarketField.Price2 => Price2Text,
            _ => string.Empty,
        };
        set
        {
            switch (field)
            {
                case MarketField.Search: SearchText = value; break;
                case MarketField.Amount1: Amount1Text = value; break;
                case MarketField.Price1: Price1Text = value; break;
                case MarketField.Amount2: Amount2Text = value; break;
                case MarketField.Price2: Price2Text = value; break;
            }
        }
    }

    /// <summary>
    /// VB6 <c>SortMarketData</c>: lists the slots that hold an item and moves the page to the selected listing (or
    /// drops the selection when it is gone). VB6 computed the page as <c>Int(index / 10)</c>, which put the 10th,
    /// 20th ... listing on the following page; the page that shows it is used instead.
    /// </summary>
    public void Sort(MarketListing[] market)
    {
        Array.Clear(Slots);
        SearchLastIndex = 1;
        var n = 1;
        for (var i = 1; i < market.Length && i <= MaxMarketData; i++)
        {
            if (market[i].ItemNum > 0)
            {
                Slots[n++] = i;
            }
        }

        if (CurSelected <= 0)
        {
            return;
        }

        var row = Array.IndexOf(Slots, CurSelected, 1);
        var page = row > 0 ? PageOf(row) : -1;
        if (page < 0 || page > MaxPage)
        {
            CurPage = 0;
            CurSelected = 0;
            return;
        }

        CurPage = page;
    }

    /// <summary>VB6 <c>OpenMarketList</c>: every row is paged through, the fields are cleared and nothing is selected.</summary>
    public void Open()
    {
        HighIndex = MaxMarketData;
        MaxPage = HighIndex < ListSize ? 0 : HighIndex / ListSize;
        CurPage = 0;
        Amount1Text = Amount2Text = Price1Text = Price2Text = SearchText = string.Empty;
        Focus = MarketField.None;
        CurSelected = 0;
    }

    /// <summary>The page (0-based) that shows list row <paramref name="row"/> (1-based).</summary>
    public static int PageOf(int row) => (row - 1) / ListSize;

    /// <summary>The list rows on a page: (row, position on the page 0-9), VB6 <c>DrawMarketList</c>'s loop.</summary>
    public IEnumerable<(int Row, int Position)> PageRows()
    {
        var first = (CurPage * ListSize) + 1;
        for (var row = first; row < first + ListSize; row++)
        {
            if (row > 0 && row <= HighIndex)
            {
                yield return (row, row - first);
            }
        }
    }

    /// <summary>The listed market slot on a row, or 0 (VB6 <c>MarketSlot(I)</c> with its range check).</summary>
    public int SlotAt(int row) => row is >= 1 and <= MaxMarketData && Slots[row] is var slot and >= 1 and <= MaxMarketData ? slot : 0;

    /// <summary>VB6 page buttons 64 and 65.</summary>
    public void PreviousPage()
    {
        if (CurPage > 0)
        {
            CurPage--;
        }
    }

    public void NextPage()
    {
        if (CurPage < MaxPage)
        {
            CurPage++;
        }
    }

    /// <summary>VB6 <c>CheckMyMarket</c>: finds our listings and fills the trade window's fields from them.</summary>
    public void CheckMine(MarketListing[] market, string myName)
    {
        MyMarket1 = MyMarket2 = 0;
        Market1ItemNum = Market1Amount = Market1Price = 0;
        Market2ItemNum = Market2Amount = Market2Price = 0;
        Amount1Text = Price1Text = Amount2Text = Price2Text = "0";
        SearchLastIndex = 1;
        for (var i = 1; i < market.Length && i <= MaxMarketData; i++)
        {
            var listing = market[i];
            if (listing.Status == StatusNone || listing.SellerName.Trim() != myName.Trim())
            {
                continue;
            }

            switch (listing.MarketSlot)
            {
                case 0:
                    MyMarket1 = i;
                    Market1ItemNum = listing.ItemNum;
                    Market1Amount = listing.ItemAmount;
                    Market1Price = listing.Price;
                    Amount1Text = Market1Amount.ToString(CultureInfo.InvariantCulture);
                    Price1Text = Market1Price.ToString(CultureInfo.InvariantCulture);
                    break;
                case 1:
                    MyMarket2 = i;
                    Market2ItemNum = listing.ItemNum;
                    Market2Amount = listing.ItemAmount;
                    Market2Price = listing.Price;
                    Amount2Text = Market2Amount.ToString(CultureInfo.InvariantCulture);
                    Price2Text = Market2Price.ToString(CultureInfo.InvariantCulture);
                    break;
            }
        }
    }

    /// <summary>
    /// VB6 <c>SearchItem</c>: selects the next listing whose item is named <paramref name="itemName"/> (any case),
    /// wrapping round, and shows its page. Returns false for "No match found.". Like the VB6 page fix in
    /// <see cref="Sort"/>, the page is the one that shows the row.
    /// </summary>
    public bool Search(MarketListing[] market, string itemName, Func<int, string> nameOf)
    {
        if (SearchLastIndex is > MaxMarketData or < 1)
        {
            SearchLastIndex = 1;
        }

        var wanted = itemName.Trim().ToLowerInvariant();
        if (LastSearch.Trim().ToLowerInvariant() != wanted)
        {
            SearchLastIndex = 1;
            LastSearch = itemName;
        }

        int Find(int from, int to)
        {
            for (var row = from; row <= to; row++)
            {
                var slot = SlotAt(row);
                if (slot > 0 && slot < market.Length && market[slot].ItemNum > 0
                    && nameOf(market[slot].ItemNum).Trim().ToLowerInvariant() == wanted)
                {
                    return row;
                }
            }

            return 0;
        }

        var found = Find(SearchLastIndex, MaxMarketData);
        if (found == 0 && SearchLastIndex > 1)
        {
            found = Find(1, SearchLastIndex - 1);
        }

        if (found == 0)
        {
            return false;
        }

        SearchLastIndex = found + 1 > MaxMarketData ? 1 : found + 1;
        var page = PageOf(found);
        if (page < 0 || page > MaxPage)
        {
            CurPage = 0;
            return false;
        }

        CurPage = page;
        CurSelected = Slots[found];
        return true;
    }

    /// <summary>
    /// VB6 <c>MarketList_MouseDown</c>/<c>MarketTrade_MouseDown</c> on a field: gives it the keyboard and empties it
    /// when it only says "0".
    /// </summary>
    public void FocusField(MarketField field)
    {
        Focus = field;
        if (this[field].Trim() == "0")
        {
            this[field] = string.Empty;
        }
    }

    /// <summary>
    /// The market part of VB6 <c>HandleKeyPresses</c>: a typed character for the focused field. Enter and Tab are
    /// ignored (Enter in the search field searches, see the market list), backspace deletes; amounts and prices take
    /// up to <see cref="MaxFieldLength"/> characters and are capped at <see cref="MaxFieldValue"/>.
    /// </summary>
    public void Type(char c)
    {
        if (Focus == MarketField.None || c is '\r' or '\n' or '\t')
        {
            return;
        }

        this[Focus] = TypeInto(this[Focus], c, Focus != MarketField.Search);
    }

    /// <summary>One typed character applied to a field's text (see <see cref="Type"/>).</summary>
    public static string TypeInto(string text, char c, bool numberField)
    {
        if (c == '\b')
        {
            return text.Length > 0 ? text[..^1] : text;
        }

        if (char.IsControl(c))
        {
            return text;
        }

        if (!numberField)
        {
            return text + c;
        }

        if (text.Trim().Length >= MaxFieldLength)
        {
            return text;
        }

        text += c;
        return IsNumeric(text) && VbConvert.Val(text) > MaxFieldValue ? MaxFieldValue.ToString(CultureInfo.InvariantCulture) : text;
    }

    /// <summary>
    /// VB6 <c>MarketTrade_MouseUp</c>'s field reading: commas removed, and the number taken only when the text is
    /// numeric (<c>If IsNumeric(t) Then x = Val(t)</c>); otherwise <paramref name="previous"/> stays.
    /// </summary>
    public static int ParseField(string text, int previous)
    {
        var plain = text.Replace(",", string.Empty, StringComparison.Ordinal);
        return IsNumeric(plain) ? VbConvert.ValInt(plain) : previous;
    }

    /// <summary>VB6 <c>IsNumeric</c> for what the market fields can hold.</summary>
    public static bool IsNumeric(string text) =>
        double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out _);

    /// <summary>
    /// Which of the trade window's buttons 68-74 are shown and clickable (VB6 <c>DrawMarketTrade</c>'s
    /// <c>Canrender</c>): 68 back; 69 sell, 70 take back, 71 collect pay for listing 1; 72-74 the same for the
    /// members' listing 2.
    /// </summary>
    public bool CanUseTradeButton(int button, MarketListing[] market, bool isMember)
    {
        byte Status(int slot) => slot is >= 1 and <= MaxMarketData && slot < market.Length ? market[slot].Status : StatusNone;
        return button switch
        {
            69 => MyMarket1 <= 0 && Market1ItemNum > 0,
            70 => MyMarket1 > 0 && Status(MyMarket1) is StatusAvailable or StatusExpired,
            71 => MyMarket1 > 0 && Status(MyMarket1) == StatusSold,
            72 => isMember && MyMarket2 <= 0 && Market2ItemNum > 0,
            73 => MyMarket2 > 0 && Status(MyMarket2) is StatusAvailable or StatusExpired,
            74 => MyMarket2 > 0 && Status(MyMarket2) == StatusSold,
            _ => true,
        };
    }

    /// <summary>
    /// VB6 <c>Inventory_DoubleClick</c> while the trade window is open: the item goes in listing 1 if we have none,
    /// else (members only) in listing 2 if that is free. Returns whether a listing took it.
    /// </summary>
    public bool OfferItem(int itemNum, bool isMember)
    {
        if (MyMarket1 <= 0)
        {
            Market1ItemNum = itemNum;
            return true;
        }

        if (isMember && MyMarket2 <= 0)
        {
            Market2ItemNum = itemNum;
            return true;
        }

        return false;
    }

    /// <summary>
    /// VB6 <c>UpdateTextBox</c>: the end of <paramref name="text"/> that fits in <paramref name="width"/> pixels.
    /// </summary>
    public static string FitEnd(string text, int width, Func<string, int> textWidth)
    {
        if (textWidth(text) <= width)
        {
            return text;
        }

        var x = 0;
        for (var i = text.Length; i >= 1; i--)
        {
            x += textWidth(text[i - 1].ToString());
            if (x > width)
            {
                return text[(i - 1)..];
            }
        }

        return text;
    }
}
