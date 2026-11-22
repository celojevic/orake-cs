using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Orake.Client.Input;
using Orake.Client.Ui;

namespace Orake.Tests;

/// <summary>Only one text box has the focus, whichever order the boxes are updated in.</summary>
public sealed class ClientTextBoxTests
{
    private readonly InputState _input = new();
    private readonly TextBox _user = new() { Bounds = new Rectangle(100, 100, 150, 16) };
    private readonly TextBox _password = new() { Bounds = new Rectangle(100, 130, 150, 16), PasswordChar = '*' };

    [Fact]
    public void ClickingTheFirstBoxAfterTheSecondMovesTheFocus()
    {
        Click(110, 135); // password
        Type("pw");
        Click(110, 105); // then the user name, which is updated first and marks the click handled
        Type("gooby");

        Assert.Equal("gooby", _user.Text);
        Assert.Equal("pw", _password.Text);
        Assert.True(_user.Focused);
        Assert.False(_password.Focused);
    }

    [Fact]
    public void ClickingOutsideEveryBoxClearsTheFocus()
    {
        Click(110, 105);
        Click(400, 400);
        Type("x");

        Assert.Equal(string.Empty, _user.Text);
        Assert.False(_user.Focused || _password.Focused);
    }

    private void Click(int x, int y)
    {
        Frame(new MouseState(x, y, 0, ButtonState.Pressed, ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released));
        Frame(new MouseState(x, y, 0, ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released));
    }

    private void Type(string text)
    {
        foreach (var c in text)
        {
            _input.OnTextInput(c, Keys.None);
        }

        Frame(new MouseState(0, 0, 0, ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released));
    }

    /// <summary>One frame, with the boxes updated in screen order like the menu does.</summary>
    private void Frame(MouseState mouse)
    {
        _input.Update(default, mouse);
        _user.Update(_input, 16);
        _password.Update(_input, 16);
    }
}
