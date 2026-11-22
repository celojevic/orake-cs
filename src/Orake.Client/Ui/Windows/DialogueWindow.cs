using Orake.Client.Graphics;

namespace Orake.Client.Ui.Windows;

/// <summary>What a dialogue answers (VB6 <c>DIALOGUE_TYPE_*</c>, plus the questions VB6 asked with <c>MsgBox</c>).</summary>
public enum DialogueType
{
    None = 0,
    Trade = 1,
    Forget = 2,
    Party = 3,
    Guild = 4,
    Quit = 5,
    Alchy = 6,

    /// <summary>An item picked for an alchemy spell (VB6 <c>Inventory_DoubleClick</c>'s MsgBox); data = inventory slot.</summary>
    Alchemize = 100,

    /// <summary>The new name typed in the change-name box (VB6 <c>ChangeName_MouseUp</c>'s MsgBox); data = the name.</summary>
    ChangeName = 101,

    /// <summary>A message with only [Okay] (VB6 <c>MsgBox ..., vbOKOnly</c>).</summary>
    Notice = 102,
}

/// <summary>
/// The yes/no box in the chat box's place (VB6 <c>Dialogue</c>, <c>dialogueHandler</c>, <c>DrawDialogue</c>,
/// <c>Dialogue_MouseDown</c>/<c>MouseUp</c>, <c>Dialogue_Button_MouseDown</c>): trade requests, party and guild
/// invitations, forgetting a spell and the alchemy question, opened from the core's events. The questions VB6 asked in
/// a Windows <c>MsgBox</c> (alchemizing an item, confirming a new name) use it too.
/// </summary>
public sealed class DialogueWindow : HudWindow
{
    private readonly bool[] _visibleButtons = new bool[4];
    private readonly bool[] _pressed = new bool[4];
    private int _hoverSound;

    public DialogueWindow(Hud hud)
        : base(hud, GuiWindowId.Dialogue)
    {
        var client = hud.Context.Client;
        client.Trade.TradeRequested += name =>
            Show("Trade Request", $"{name} has requested a trade. Would you like to accept?", DialogueType.Trade, true);
        client.Party.Invited += name =>
            Show("Party Invitation", $"{name} has invited you to a party. Would you like to join?", DialogueType.Party, true);
        client.Social.GuildInvited += (name, guild) =>
            Show("Guild Invitation", $"{name} has invited you to {guild}. Would you like to join?", DialogueType.Guild, true);
        client.Combat.AlchemyQuestion += () => Show("Are you sure?", "Do you really want to do it?", DialogueType.Alchy, true);
    }

    /// <summary>VB6 <c>dialogueIndex</c>: the open dialogue's type (<see cref="DialogueType.None"/> when closed).</summary>
    public DialogueType Type { get; private set; }

    /// <summary>VB6 <c>dialogueData1</c>.</summary>
    public int Data { get; private set; }

    /// <summary>Text data (the name for <see cref="DialogueType.ChangeName"/>).</summary>
    public string TextData { get; private set; } = string.Empty;

    /// <summary>VB6 <c>Dialogue_TitleCaption</c>.</summary>
    public string Title { get; private set; } = string.Empty;

    /// <summary>VB6 <c>Dialogue_TextCaption</c>.</summary>
    public string Message { get; private set; } = string.Empty;

    /// <summary>
    /// VB6 <c>Dialogue</c>: opens the box unless one is already open (that one wins, as in VB6). A yes/no box shows
    /// [Accept] and [Close]; otherwise only [Okay]. Returns whether it opened.
    /// </summary>
    public bool Show(string title, string text, DialogueType type, bool yesNo = false, int data = 0, string textData = "")
    {
        if (Type != DialogueType.None)
        {
            return false;
        }

        Type = type;
        Data = data;
        TextData = textData;
        Title = title;
        Message = text;
        _visibleButtons[1] = yesNo;
        _visibleButtons[2] = !yesNo;
        _visibleButtons[3] = yesNo;
        Array.Clear(_pressed);
        Hud.SetVisible(GuiWindowId.Dialogue, true);
        Hud.InChat = true;
        return true;
    }

    /// <summary>VB6 <c>DrawDialogue</c>.</summary>
    public override void Draw()
    {
        var (x, y, width, height) = (Area.X, Area.Y, Area.Width, Area.Height);
        var georgia = R.Fonts.Georgia;
        R.RenderTexture(TextureSet.Gui, 19, x, y, 0, 0, width, height, width, height);
        R.RenderText(georgia, ChatBuffer.WordWrap(Title, width - 10, R.TextWidth), x + 10, y + 10, VbColors.White);
        R.RenderText(georgia, ChatBuffer.WordWrap(Message, width - 10, R.TextWidth), x + 10, y + 25, VbColors.Black);
        for (var i = 1; i <= 3; i++)
        {
            if (!_visibleButtons[i])
            {
                continue;
            }

            var (caption, offsetY) = Button(i);
            var w = georgia.Width(caption);
            var bx = x + ((width / 2f) - (w / 2f));
            var by = y + offsetY;
            int colour;
            if (_pressed[i])
            {
                colour = VbColors.Grey;
            }
            else if (Mouse.X >= bx && Mouse.X <= bx + w && Mouse.Y >= by && Mouse.Y <= by + 14)
            {
                colour = VbColors.White;
                if (_hoverSound != i)
                {
                    Hud.PlaySound(Hud.SoundButtonHover);
                    _hoverSound = i;
                }
            }
            else
            {
                colour = VbColors.Black;
                if (_hoverSound == i)
                {
                    _hoverSound = 0;
                }
            }

            R.RenderText(georgia, caption, bx, by, colour);
        }
    }

    /// <summary>VB6 <c>Dialogue_MouseDown</c>.</summary>
    public override void MouseDown(MouseButton button)
    {
        for (var i = 1; i <= 3; i++)
        {
            _pressed[i] = _visibleButtons[i] && OverButton(i);
        }
    }

    /// <summary>VB6 <c>Dialogue_MouseUp</c>: [Accept] answers yes, [Okay] okay, [Close] no; each closes the box.</summary>
    public override void MouseUp(MouseButton button)
    {
        // VB6 button 1 ([Accept]) called the handler with 2 (yes), button 2 ([Okay]) with 1 (okay), button 3 with 3 (no).
        int[] answers = [0, 2, 1, 3];
        for (var i = 1; i <= 3; i++)
        {
            if (!_visibleButtons[i])
            {
                continue;
            }

            var pressed = _pressed[i];
            _pressed[i] = false;
            if (pressed && OverButton(i) && Type != DialogueType.None)
            {
                Answer(answers[i]);
                Hud.PlaySound(Hud.SoundButtonClick);
            }
        }
    }

    public override void Closed()
    {
        Type = DialogueType.None;
        Hud.InChat = false;
    }

    /// <summary>VB6 <c>Dialogue_Button_MouseDown</c> + <c>dialogueHandler</c>: 1 okay, 2 yes, 3 no.</summary>
    public void Answer(int index)
    {
        var (type, data, textData) = (Type, Data, TextData);
        Hud.SetVisible(GuiWindowId.Dialogue, false);
        var client = Client;
        if (index == 2)
        {
            switch (type)
            {
                case DialogueType.Trade:
                    client.Trade.SendAcceptTradeRequest();
                    break;
                case DialogueType.Forget:
                    client.Spells.ForgetSpell(data);
                    break;
                case DialogueType.Party:
                    client.Party.SendAcceptParty();
                    break;
                case DialogueType.Guild:
                    client.Social.AcceptGuildInvite();
                    break;
                case DialogueType.Quit:
                    client.Session.Logout();
                    break;
                case DialogueType.Alchy:
                    client.Combat.SendAcceptAlchy();
                    break;
                case DialogueType.Alchemize:
                    client.Spells.CastAlchemy(data);
                    break;
                case DialogueType.ChangeName:
                    Hud.Window<ChangeNameWindow>()?.SendName(textData);
                    break;
            }
        }
        else if (index == 3)
        {
            switch (type)
            {
                case DialogueType.Trade:
                    client.Trade.SendDeclineTradeRequest();
                    break;
                case DialogueType.Party:
                    client.Party.SendDeclineParty();
                    break;
                case DialogueType.Guild:
                    client.Social.DeclineGuildInvite();
                    break;
                case DialogueType.Alchemize:
                    // VB6: "fixed being stuck picking alch after saying no".
                    client.Spells.CastAlchemy(0);
                    break;
            }
        }

        // A box opened over another chat-area window gives the chat area back to it.
        if (Hud.IsVisible(GuiWindowId.ChangeName) || Hud.IsVisible(GuiWindowId.Currency))
        {
            Hud.InChat = true;
        }
    }

    private static (string Caption, int OffsetY) Button(int i) => i switch
    {
        1 => ("[Accept]", 90),
        2 => ("[Okay]", 105),
        _ => ("[Close]", 120),
    };

    /// <summary>VB6's hit test: the default-font width of the caption, centred, 14 pixels high.</summary>
    private bool OverButton(int i)
    {
        var (caption, offsetY) = Button(i);
        var width = R.TextWidth(caption);
        var x = Area.X + ((Area.Width / 2f) - (width / 2f));
        return Mouse.X >= x && Mouse.X <= x + width && Mouse.Y >= Area.Y + offsetY && Mouse.Y <= Area.Y + offsetY + 14;
    }
}
