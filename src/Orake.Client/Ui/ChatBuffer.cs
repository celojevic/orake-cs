using Orake.Common.Game;

namespace Orake.Client.Ui;

/// <summary>
/// The chat box's text (VB6 modText: <c>ChatTextBuffer</c>, <c>AddText</c>, <c>AddToChatTextBuffer_Overflow</c>,
/// <c>ScrollChatBox</c>, <c>UpdateChatArray</c>'s line selection, <c>UpdateShowChatText</c>). Lines are word-wrapped
/// to <see cref="ChatWidth"/> pixels as they arrive; <see cref="Lines"/>[1] is the newest, like VB6.
/// </summary>
public sealed class ChatBuffer(Func<string, int> textWidth)
{
    /// <summary>VB6 <c>ChatTextBufferSize</c>.</summary>
    public const int BufferSize = 200;

    /// <summary>Lines shown at once; also the lowest <see cref="Scroll"/> (VB6's literal 8).</summary>
    public const int VisibleLines = 8;

    /// <summary>VB6 <c>ChatWidth</c>: wrap width in pixels.</summary>
    public const int ChatWidth = 416;

    /// <summary>VB6 <c>ChatOffsetX</c>/<c>ChatOffsetY</c>.</summary>
    public const int OffsetX = 12, OffsetY = 44;

    /// <summary>VB6 <c>UpdateChatArray</c>'s <c>YOffset</c>: pixels between lines.</summary>
    public const int LineHeight = 14;

    /// <summary>VB6 <c>UpdateShowChatText</c>'s <c>CHATOFFSET</c>.</summary>
    public const int InputMargin = 52;

    private readonly WrappedLine[] _lines = NewLines();

    /// <summary>VB6 <c>ChatTextBuffer</c>, 1-based, 1 = newest.</summary>
    public IReadOnlyList<WrappedLine> Lines => _lines;

    /// <summary>VB6 <c>totalChatLines</c> (at most <see cref="BufferSize"/> - 1).</summary>
    public int TotalLines { get; private set; }

    /// <summary>VB6 <c>ChatScroll</c>: the buffer index of the top visible line; 8 shows the newest lines.</summary>
    public int Scroll { get; private set; } = VisibleLines;

    /// <summary>
    /// VB6 <c>AddText</c>: splits on line breaks and wraps each part at <see cref="ChatWidth"/>, preferring to break
    /// after a space, '_' or '-' that is at most 10 characters back. While scrolled up, the view stays on the same lines.
    /// </summary>
    /// <remarks>
    /// Deliberate fixes: VB6 dropped a final one-character remainder (so a one-character message never showed), and
    /// could fail on a negative <c>Mid$</c> length when the last break point was before the current line; both are handled.
    /// </remarks>
    public void Add(string text, ChatColor color)
    {
        foreach (var part in text.Split("\r\n"))
        {
            foreach (var line in Wrap(part, ChatWidth, 10, textWidth))
            {
                Push(line, color);
            }
        }

        if (Scroll > VisibleLines)
        {
            Scroll++;
        }
    }

    /// <summary>
    /// The VB6 wrapping loop shared by <c>AddText</c> (break-back limit 10) and <c>WordWrap_Array</c> (limit 12), with
    /// 1-based indices as in VB6. Returns the lines in order.
    /// </summary>
    public static List<string> Wrap(string text, int maxWidth, int breakBackLimit, Func<string, int> textWidth)
    {
        var lines = new List<string>();
        var size = 0;
        var b = 1;
        var lastSpace = 1;
        for (var i = 1; i <= text.Length; i++)
        {
            var c = text[i - 1];
            if (c is ' ' or '_' or '-')
            {
                lastSpace = i;
            }

            size += textWidth(c.ToString());
            if (size > maxWidth)
            {
                if (i - lastSpace > breakBackLimit || lastSpace < b)
                {
                    // Too far back to the last space: break at the previous character.
                    lines.Add(Mid(text, b, i - 1 - b).Trim());
                    b = i - 1;
                    size = 0;
                }
                else
                {
                    // Break at the last space to keep the word whole.
                    lines.Add(Mid(text, b, lastSpace - b).Trim());
                    b = lastSpace + 1;
                    size = textWidth(Mid(text, lastSpace, i - lastSpace));
                }
            }

            if (i == text.Length && b <= i)
            {
                lines.Add(Mid(text, b, i));
            }
        }

        return lines;
    }

    /// <summary>
    /// VB6 <c>WordWrap</c> (used for item and spell descriptions): wraps each line that has a space, '-' or '_' at
    /// <paramref name="maxWidth"/> pixels (break-back limit 12) and joins the result with "\r\n".
    /// </summary>
    public static string WordWrap(string text, int maxWidth, Func<string, int> textWidth)
    {
        if (text.Length < 2)
        {
            return text;
        }

        var result = new List<string>();
        foreach (var line in text.Split("\r\n"))
        {
            if (line.IndexOfAny([' ', '-', '_']) >= 0)
            {
                result.AddRange(Wrap(line, maxWidth, 12, textWidth));
            }
            else
            {
                result.Add(line);
            }
        }

        return string.Join("\r\n", result);
    }

    /// <summary>VB6 <c>ScrollChatBox</c>: <paramref name="up"/> shows older lines.</summary>
    public void ScrollBy(bool up)
    {
        if (TotalLines < VisibleLines)
        {
            Scroll = VisibleLines;
            return;
        }

        Scroll += up ? 1 : -1;
        if (Scroll < VisibleLines)
        {
            Scroll = VisibleLines;
        }

        if (Scroll > TotalLines)
        {
            Scroll = TotalLines;
        }
    }

    /// <summary>
    /// The lines on screen with their offset from the chat box's top (VB6 <c>UpdateChatArray</c>:
    /// <c>Y2 = ChatY + ChatOffsetY - (LoopC * 14) + (Chunk * 14) - 32</c>), oldest (top) first.
    /// </summary>
    public IEnumerable<(WrappedLine Line, int Y)> VisibleWithOffsets()
    {
        for (var index = Scroll; index >= Scroll - (VisibleLines - 1); index--)
        {
            if (index is < 1 or > BufferSize)
            {
                continue;
            }

            var line = _lines[index];
            if (line.Text.Length > 0)
            {
                yield return (line, OffsetY + ((Scroll - index) * LineHeight) - 32);
            }
        }
    }

    /// <summary>
    /// VB6 <c>UpdateShowChatText</c>: the end of what is being typed that fits in the chat box
    /// (<paramref name="boxWidth"/> - 52 pixels).
    /// </summary>
    public static string VisibleInput(string typed, int boxWidth, Func<string, int> textWidth)
    {
        var limit = boxWidth - InputMargin;
        if (textWidth(typed) <= limit)
        {
            return typed;
        }

        var x = 0;
        for (var i = typed.Length; i >= 1; i--)
        {
            x += textWidth(typed[i - 1].ToString());
            if (x > limit)
            {
                return typed[(i - 1)..];
            }
        }

        return typed;
    }

    /// <summary>VB6 <c>AddToChatTextBuffer_Overflow</c>: shifts every line up one and puts the new one at 1.</summary>
    private void Push(string text, ChatColor color)
    {
        for (var i = BufferSize - 1; i >= 1; i--)
        {
            _lines[i + 1] = _lines[i];
        }

        _lines[1] = new WrappedLine(text, color);
        TotalLines = Math.Min(TotalLines + 1, BufferSize - 1);
    }

    /// <summary>VB6 <c>Mid$(s, start, length)</c>, 1-based and clamped.</summary>
    private static string Mid(string s, int start, int length)
    {
        if (start < 1)
        {
            start = 1;
        }

        if (start > s.Length || length <= 0)
        {
            return string.Empty;
        }

        return s.Substring(start - 1, Math.Min(length, s.Length - start + 1));
    }

    private static WrappedLine[] NewLines()
    {
        var lines = new WrappedLine[BufferSize + 1];
        Array.Fill(lines, new WrappedLine(string.Empty, ChatColor.White));
        return lines;
    }
}

/// <summary>One wrapped line of the chat box (VB6 <c>ChatTextBuffer</c> entry).</summary>
public readonly record struct WrappedLine(string Text, ChatColor Color);
