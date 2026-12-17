using Microsoft.Xna.Framework.Input;
using Orake.Client.Input;
using Orake.Client.Ui;

namespace Orake.Tests;

public sealed class TextBoxTests
{
    /// <summary>The boxes are updated one after another each frame, as on the menu screen.</summary>
    private static void Frame(InputState input, TextBox[] boxes, Keys[] down, params char[] typed)
    {
        foreach (var c in typed)
        {
            input.OnTextInput(c, c == '\t' ? Keys.Tab : Keys.None);
        }

        input.Update(new KeyboardState(down), default);
        foreach (var box in boxes)
        {
            box.Update(input, 16);
        }
    }

    private static TextBox[] Chained(int count)
    {
        var boxes = Enumerable.Range(0, count).Select(_ => new TextBox()).ToArray();
        for (var i = 0; i < count; i++)
        {
            var current = boxes[i];
            var next = boxes[(i + 1) % count];
            current.TabPressed += () => { current.Focused = false; next.Focused = true; };
        }

        boxes[0].Focused = true;
        return boxes;
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void TabMovesToTheNextBoxOnly(int count)
    {
        var input = new InputState();
        var boxes = Chained(count);
        Frame(input, boxes, [Keys.Tab], '\t');
        Assert.True(boxes[1].Focused);
        Assert.Equal(1, boxes.Count(b => b.Focused));

        Frame(input, boxes, []);
        Frame(input, boxes, [Keys.Tab]); // a window that sends no '\t' text: the key alone
        Assert.Equal(2 % count, Array.FindIndex(boxes, b => b.Focused));
        Assert.Equal(1, boxes.Count(b => b.Focused));
    }

    [Fact]
    public void TypingAfterTabInTheSameFrameGoesToTheNextBoxOnly()
    {
        var input = new InputState();
        var boxes = Chained(2);
        Frame(input, boxes, [Keys.Tab], 'a', '\t', 'b');
        Assert.Equal("a", boxes[0].Text);
        Assert.Equal("b", boxes[1].Text);
        Assert.True(boxes[1].Focused);

        Frame(input, boxes, [], 'c');
        Assert.Equal("bc", boxes[1].Text);
    }
}
