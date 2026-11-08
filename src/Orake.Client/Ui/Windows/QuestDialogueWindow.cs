using Orake.Client.Core.State;
using Orake.Client.Graphics;

namespace Orake.Client.Ui.Windows;

/// <summary>
/// The quest dialogue in the chat box's place (VB6 <c>DrawQuestDialogue</c>, <c>QuestDialogue_MouseDown</c>/<c>MouseUp</c>,
/// <c>QuestAccept_MouseDown</c>, <c>QuestExtra_MouseDown</c>, <c>QuestClose_MouseDown</c>, <c>RunQuestDialogueExtraLabel</c>,
/// and the window part of <c>HandleQuestMessage</c>): the quest's name, a subtitle and the text, with [Accept] when a
/// quest is offered, an extra action ("Cancel Quest" from the quest log's status page) and [Close]. Shown by the core's
/// <c>DialogueOpened</c> ("Info:") and by the quest log's buttons (<see cref="Show"/>).
/// </summary>
public sealed class QuestDialogueWindow : HudWindow
{
    /// <summary>VB6 <c>QuestExtra</c>'s only action.</summary>
    public const string CancelQuestText = "Cancel Quest";

    /// <summary>The y offsets of [Accept], the extra action and [Close], as VB6 drew them (its hit tests used 105 for Accept).</summary>
    public const int AcceptY = 106, AcceptHitY = 105, ExtraY = 107, CloseY = 120;

    private bool _acceptPressed;
    private bool _extraPressed;
    private bool _closePressed;

    public QuestDialogueWindow(Hud hud)
        : base(hud, GuiWindowId.QuestDialogue)
    {
        Client.Quests.DialogueOpened += dialogue => Show(dialogue.QuestNum, dialogue.QuestName, "Info:", dialogue.Message, extra: null);
    }

    /// <summary>The quest the dialogue is about (VB6 kept its name, <c>RenderQuestName</c>, and looked it up again).</summary>
    public int QuestNum { get; private set; }

    /// <summary>VB6 <c>RenderQuestName</c>.</summary>
    public string QuestName { get; private set; } = string.Empty;

    /// <summary>VB6 <c>QuestSubtitle</c>.</summary>
    public string Subtitle { get; private set; } = string.Empty;

    /// <summary>VB6 <c>QuestSay</c>.</summary>
    public string Say { get; private set; } = "-";

    /// <summary>VB6 <c>QuestExtra</c> while <c>QuestExtraVisible</c>, else null.</summary>
    public string? Extra { get; private set; }

    /// <summary>VB6 <c>QuestAcceptVisible</c>: a quest is on offer (<see cref="QuestState.OfferedQuest"/>).</summary>
    private bool AcceptVisible => QuestState.IsValid(State.Quests.OfferedQuest);

    /// <summary>Opens the dialogue (VB6: set <c>RenderQuestName</c>, <c>QuestSubtitle</c>, <c>QuestSay</c>, <c>QuestExtra</c>; <c>inChat = True</c>).</summary>
    public void Show(int questNum, string questName, string subtitle, string say, string? extra)
    {
        QuestNum = questNum;
        QuestName = questName;
        Subtitle = subtitle;
        Say = say;
        Extra = extra;
        Hud.InChat = true;
        Hud.SetVisible(GuiWindowId.QuestDialogue, true);
    }

    /// <summary>VB6 <c>DrawQuestDialogue</c>.</summary>
    public override void Draw()
    {
        var a = Area;
        var georgia = R.Fonts.Georgia;
        WindowArt.Background(R, 19, a);
        R.RenderText(ChatBuffer.WordWrap(QuestName, a.Width - 20, R.TextWidth),
            a.X + GuiLayout.VbLong((a.Width / 2.0) - (R.TextWidth(QuestName) / 2.0)), a.Y + 10, VbColors.Blue);
        R.RenderText(georgia, ChatBuffer.WordWrap(Subtitle, a.Width - 20, R.TextWidth), a.X + 10, a.Y + 25, VbColors.Black);
        R.RenderText(georgia, ChatBuffer.WordWrap(Say, a.Width - 20, R.TextWidth), a.X + 10, a.Y + 40, VbColors.White);
        if (AcceptVisible)
        {
            DrawChoice("Accept", a.Y + AcceptY, _acceptPressed);
        }

        if (Extra is { } extra)
        {
            DrawChoice(extra, a.Y + ExtraY, _extraPressed);
        }

        DrawChoice("Close", a.Y + CloseY, _closePressed);
    }

    /// <summary>VB6 <c>QuestDialogue_MouseDown</c>.</summary>
    public override void MouseDown(MouseButton button)
    {
        if (AcceptVisible && OnChoice("[Accept]", AcceptHitY))
        {
            _acceptPressed = true;
        }

        if (Extra is { } extra && OnChoice("[" + extra + "]", ExtraY))
        {
            _extraPressed = true;
        }

        if (OnChoice("[Close]", CloseY))
        {
            _closePressed = true;
        }
    }

    /// <summary>VB6 <c>QuestDialogue_MouseUp</c>: Accept, the extra action, or Close.</summary>
    public override void MouseUp(MouseButton button)
    {
        if (AcceptVisible && OnChoice("[Accept]", AcceptHitY) && _acceptPressed)
        {
            // VB6 QuestAccept_MouseDown.
            Client.Quests.AcceptOfferedQuest();
            Say = "-";
            Hud.InChat = false;
            Hud.SetVisible(GuiWindowId.QuestDialogue, false);
            Hud.PlaySound(Hud.SoundButtonClick);
        }

        if (Extra == CancelQuestText && OnChoice("[" + Extra + "]", ExtraY) && _extraPressed)
        {
            // VB6 RunQuestDialogueExtraLabel.
            Client.Quests.CancelQuest(QuestNum);
            Extra = null;
            Hud.SetVisible(GuiWindowId.QuestLog, false);
            Hud.InChat = false;
            Hud.SetVisible(GuiWindowId.QuestDialogue, false);
            Hud.PlaySound(Hud.SoundButtonClick);
        }

        if (OnChoice("[Close]", CloseY) && _closePressed)
        {
            Hud.InChat = false;
            Hud.SetVisible(GuiWindowId.QuestDialogue, false);
            Hud.PlaySound(Hud.SoundButtonClick);
        }

        _acceptPressed = _extraPressed = _closePressed = false;
    }

    /// <summary>VB6 <c>QuestClose_MouseDown</c>'s reset, however the dialogue closes (Close, walking away, Accept).</summary>
    public override void Closed()
    {
        Extra = null;
        State.Quests.OfferedQuest = 0;
        Say = "-";
        _acceptPressed = _extraPressed = _closePressed = false;
    }

    /// <summary>VB6's hit test: the bracketed text's Georgia width, centred, 14 pixels high from the chat box's y + <paramref name="offsetY"/>.</summary>
    private bool OnChoice(string bracketed, int offsetY)
    {
        var a = Area;
        var width = R.Fonts.Georgia.Width(bracketed);
        var x = GuiLayout.VbLong(a.X + (a.Width / 2.0) - (width / 2.0));
        var y = Layout[GuiWindowId.Chat].Y + offsetY;
        return MouseOver(x, y, width, 14);
    }

    private void DrawChoice(string text, int y, bool pressed)
    {
        var a = Area;
        var georgia = R.Fonts.Georgia;
        var width = georgia.Width(text);
        var x = GuiLayout.VbLong(a.X + (a.Width / 2.0) - (width / 2.0));
        var arrows = georgia.Width(">>>");
        if (pressed)
        {
            R.RenderText(georgia, ">>>" + text + "<<<", x - arrows, y, VbColors.DarkGrey);
        }
        else if (MouseOver(x, y, width, 14))
        {
            R.RenderText(georgia, ">>>" + text + "<<<", x - arrows, y, VbColors.Black);
        }
        else
        {
            R.RenderText(georgia, text, x, y, VbColors.Black);
        }
    }
}
