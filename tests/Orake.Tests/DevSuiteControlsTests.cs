using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Orake.Client.DevSuite;
using Orake.Client.DevSuite.Forms;
using Orake.Client.Input;
using Orake.Common.Game;

namespace Orake.Tests;

/// <summary>DevSuite form controls and editor helpers that need no renderer.</summary>
public sealed class DevSuiteControlsTests
{
    private readonly InputState _input = new();

    [Fact]
    public void ExtendedListBoxSelectsWithCtrlAndShiftClicks()
    {
        var list = NewList(multi: true);

        Click(list, 0);
        Click(list, 2, Keys.LeftControl);
        Assert.Equal([true, false, true, false, false], Selection(list));

        Click(list, 4, Keys.LeftShift); // a range from the last ctrl+click
        Assert.Equal([false, false, true, true, true], Selection(list));

        Click(list, 1);
        Assert.Equal([false, true, false, false, false], Selection(list));
        Assert.Equal(1, list.ListIndex);
    }

    [Fact]
    public void SettingTheListIndexInCodeSelectsOnlyThatRow()
    {
        var list = NewList(multi: true);
        Click(list, 0);
        Click(list, 3, Keys.LeftControl);

        list.ListIndex = 2;

        Assert.Equal([false, false, true, false, false], Selection(list));
    }

    [Fact]
    public void SingleSelectListBoxIgnoresCtrl()
    {
        var list = NewList(multi: false);
        Click(list, 0);
        Click(list, 2, Keys.LeftControl);

        Assert.Equal([false, false, true, false, false], Selection(list));
    }

    [Fact]
    public void MenuCommandKeepsItsChoicesWhenItsTypeIsSetAgain()
    {
        var menu = new SubEvent { Type = (int)EventCommand.Menu, Text = ["", "Question", "Yes", "No", "Maybe"], Data = [0, 4, 5, 6] };

        EventEditorForm.SetSubEventType(menu, (int)EventCommand.Menu);

        Assert.Equal(["", "Question", "Yes", "No", "Maybe"], menu.Text);
        Assert.Equal([0, 4, 5, 6], menu.Data);
    }

    [Fact]
    public void CommandTypesGetVb6TextAndDataCounts()
    {
        var sub = new SubEvent();
        EventEditorForm.SetSubEventType(sub, (int)EventCommand.Branch);
        Assert.Empty(sub.Text);
        Assert.Equal(7, sub.Data.Length); // data(1 To 6)

        sub.Data[1] = 42;
        EventEditorForm.SetSubEventType(sub, (int)EventCommand.Warp);
        Assert.Equal([0, 42, 0, 0], sub.Data); // ReDim Preserve keeps the values that still fit

        EventEditorForm.SetSubEventType(sub, (int)EventCommand.PlaySound);
        Assert.Equal(2, sub.Text.Length);
        Assert.Empty(sub.Data);

        EventCommand[] bare = [EventCommand.Quit, EventCommand.OpenBank, EventCommand.Checkpoint];
        foreach (var type in bare)
        {
            EventEditorForm.SetSubEventType(sub, (int)type);
            Assert.Empty(sub.Text);
            Assert.Empty(sub.Data);
        }
    }

    [Fact]
    public void EventSaveSendsEachChangedEventOnceAndForgetsThem()
    {
        var events = new[] { new EventDefinition(), new EventDefinition(), new EventDefinition(), new EventDefinition() };
        var changed = new ChangedRecords<EventDefinition>(default, i => events[i], 3);
        changed.Mark(3);
        changed.Mark(1);
        changed.Mark(3);

        var sent = new List<int>();
        changed.Save(sent.Add);
        changed.Save(sent.Add);

        Assert.Equal([1, 3], sent);
    }

    private VbListBox NewList(bool multi)
    {
        var list = new VbListBox(null, 0, 0, 100, 100) { MultiSelect = multi };
        for (var i = 0; i < 5; i++)
        {
            list.AddItem("row " + i);
        }

        list.Place(Point.Zero);
        return list;
    }

    private static bool[] Selection(VbListBox list) => Enumerable.Range(0, list.ListCount).Select(list.Selected).ToArray();

    /// <summary>A left click on a row (13 pixels each, 2 below the top border), with keys held.</summary>
    private void Click(VbListBox list, int row, params Keys[] held)
    {
        var y = 2 + (row * 13) + 4;
        var keys = new KeyboardState(held);
        _input.Update(keys, new MouseState(10, y, 0, ButtonState.Pressed, ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released));
        list.Update(null!, _input, 16);
        _input.Update(keys, new MouseState(10, y, 0, ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released));
        list.Update(null!, _input, 16);

        // Clicks on the same row within half a second would be a double click; the rows here differ or don't matter.
    }
}
