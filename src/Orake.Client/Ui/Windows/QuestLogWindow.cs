using System.Globalization;
using System.Text;
using Microsoft.Xna.Framework;
using Orake.Client.Core.State;
using Orake.Client.Graphics;
using Orake.Common.Game;
using Orake.Common.Text;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.Ui.Windows;

/// <summary>A line of the quest log list (VB6 <c>lstQuestLog</c> item): the quest and its text, e.g. "Rats [InProgress]".</summary>
public sealed record QuestLogEntry(int QuestNum, string Text);

/// <summary>What a quest log button puts in the quest dialogue (VB6 <c>LoadQuestlogBox</c>'s <c>QuestSubtitle</c>, <c>QuestSay</c>, <c>QuestExtraVisible</c>).</summary>
public sealed record QuestLogPage(string Subtitle, string Say, bool CancelQuest);

/// <summary>
/// The quest log panel (VB6 <c>DrawQuestLog</c>, <c>QUESTLOG_MouseDown</c>/<c>MouseUp</c>, <c>RefreshQuestLog</c>,
/// <c>LoadQuestlogBox</c>, <c>QuestGoToWiki</c>, and frmMain's <c>lstQuestLog</c> list box, drawn here as a list in the
/// window): our quests, in progress first, then completed, then not started; pick one and press a button (27-32,
/// 62) to read its task, last speech, status, main task, requirements, rewards or tips in the quest dialogue.
/// </summary>
public sealed class QuestLogWindow : HudWindow
{
    /// <summary>The quest log buttons in page order: 27-32 are pages 1-6, 62 is page 7 (tips).</summary>
    public static readonly int[] PageButtons = [27, 28, 29, 30, 31, 32, 62];

    private List<QuestLogEntry> _entries = [];
    private int _selected = -1;
    private int _scroll;

    public QuestLogWindow(Hud hud)
        : base(hud, GuiWindowId.QuestLog)
    {
        Client.Quests.QuestLogChanged += Refresh;
    }

    /// <summary>The list's rows (VB6 <c>lstQuestLog</c>).</summary>
    public IReadOnlyList<QuestLogEntry> Entries => _entries;

    /// <summary>The list box's place: 10 pixels in, 25 down, 20 narrower and 50 shorter than the window (VB6 <c>InitialiseGUI</c>).</summary>
    public static Rectangle ListBounds(GuiWindow area) => new(area.X + 10, area.Y + 25, area.Width - 20, area.Height - 50);

    /// <summary>
    /// VB6 <c>RefreshQuestLog</c>'s list: "[InProgress]" quests, then "[Completed!]", then "[NotStarted]". VB6 listed
    /// every unused quest number as a blank "[NotStarted]" line too; quests without a name are left out here.
    /// </summary>
    public static List<QuestLogEntry> BuildList(QuestState quests)
    {
        var list = new List<QuestLogEntry>();
        void Add(Func<int, bool> include, string suffix)
        {
            for (var i = 1; i <= MaxQuests; i++)
            {
                var name = VbString.TrimToNull(quests.Definitions[i].Name);
                if (name.Length > 0 && include(i))
                {
                    list.Add(new QuestLogEntry(i, name + " " + suffix));
                }
            }
        }

        Add(quests.InProgress, "[InProgress]");
        Add(quests.IsCompleted, "[Completed!]");
        Add(i => quests.Progress[i].Status == QuestState.NotStarted, "[NotStarted]");
        return list;
    }

    /// <summary>
    /// VB6 <c>LoadQuestlogBox</c>: the page a quest log button shows for a quest (1 actual task, 2 last speech,
    /// 3 status, 4 main task, 5 requirements, 6 rewards, 7 tips), or null when there is nothing to show (pages 1-6 of a
    /// quest not started).
    /// </summary>
    public static QuestLogPage? BuildPage(ClientState state, int questNum, int page)
    {
        var quests = state.Quests;
        if (!QuestState.IsValid(questNum))
        {
            return null;
        }

        var quest = quests.Definitions[questNum];
        var progress = quests.Progress[questNum];
        if (progress.Status == QuestState.NotStarted && page != 7)
        {
            return null;
        }

        string TaskText(int task, Func<QuestTask, string> text) =>
            task is >= 1 and <= MaxQuestTasks ? VbString.TrimToNull(text(quest.Tasks[task])) : string.Empty;

        string ItemName(int item) => state.Items.Item(item) is { } definition ? VbString.TrimToNull(definition.Name) : string.Empty;

        switch (page)
        {
            case 1:
                return new QuestLogPage(
                    "Actual Task [" + progress.ActualTask.ToString(CultureInfo.InvariantCulture) + "]",
                    quests.IsCompleted(questNum) ? "." : TaskText(progress.ActualTask, t => t.TaskLog),
                    false);
            case 2:
                var speech = progress.ActualTask > 1 ? TaskText(progress.ActualTask - 1, t => t.Speech) : string.Empty;
                return new QuestLogPage("Last Speech", speech.Length > 0 ? speech : VbString.TrimToNull(quest.Speech[1]), false);
            case 3:
                return progress.Status == QuestState.Started
                    ? new QuestLogPage("Quest Status", "Quest in Progress. Step " + progress.ActualTask.ToString(CultureInfo.InvariantCulture) + ".", true)
                    : new QuestLogPage("Quest Status", "Completed", false);
            case 4:
                return new QuestLogPage("Main Task", VbString.TrimToNull(quest.QuestLog), false);
            case 5:
                var req = new StringBuilder("Level: ");
                req.Append(quest.RequiredLevel > 0 ? quest.RequiredLevel.ToString(CultureInfo.InvariantCulture) : " None.").Append("\r\nQuest: ");
                req.Append(QuestState.IsValid(quest.RequiredQuest) ? VbString.TrimToNull(quests.Definitions[quest.RequiredQuest].Name) : " None.").Append("\r\nRace: ");
                for (var i = 1; i <= QuestDefinition.MaxRequiredClasses; i++)
                {
                    if (quest.RequiredClass[i] is > 0 and <= MaxClasses)
                    {
                        req.Append(VbString.TrimToNull(state.Classes[quest.RequiredClass[i]].Name)).Append(". ");
                    }
                }

                req.Append("\r\nItems:");
                AppendItems(req, quest.RequiredItem, ItemName);
                return new QuestLogPage("Requirements", req.ToString(), false);
            case 6:
                var reward = new StringBuilder(ExpTypeName(quest.ExpType)).Append(" EXP: ")
                    .Append(quest.RewardExp.ToString(CultureInfo.InvariantCulture)).Append("\r\nItems:");
                AppendItems(reward, quest.RewardItem, ItemName);
                return new QuestLogPage("Rewards", reward.ToString(), false);
            case 7:
                return new QuestLogPage("Tips", VbString.TrimToNull(quest.TipSpeech), false);
            default:
                return null;
        }
    }

    /// <summary>VB6 <c>LoadQuestlogBox</c>'s reward experience names (4 is "Magic").</summary>
    public static string ExpTypeName(int expType) => expType switch
    {
        1 => "Attack",
        2 => "Archery",
        3 => "Endurance",
        4 => "Magic",
        5 => "Woodcutting",
        6 => "Mining",
        7 => "Fishing",
        8 => "Crafting",
        9 => "Alchemy",
        _ => string.Empty,
    };

    /// <summary>
    /// VB6 <c>QuestGoToWiki</c>: Slayer task quests (names starting "(T") go to the Slayer page, others to their own
    /// page without the status suffix (spaces become underscores).
    /// </summary>
    public static string WikiUrl(QuestLogEntry entry)
    {
        var text = entry.Text.Trim();
        if (text.StartsWith("(T", StringComparison.Ordinal))
        {
            return "https://orake.fandom.com/wiki/Slayer#Slayer_Quests";
        }

        var suffix = text.Length >= 13 ? text[^13..].Trim() : text;
        return "https://orake.fandom.com/wiki/" + text[..^suffix.Length].Trim().Replace(' ', '_');
    }

    /// <summary>The list row under a point, or -1 (rows are one line high, from the list's top and scroll position).</summary>
    public static int RowAt(Rectangle list, int lineHeight, int scroll, int count, int x, int y)
    {
        if (!list.Contains(x, y) || lineHeight <= 0)
        {
            return -1;
        }

        var row = scroll + ((y - list.Y) / lineHeight);
        return row < count ? row : -1;
    }

    /// <summary>VB6 <c>RefreshQuestLog</c> (the list part; the core stops tracking completed quests). The selection follows its quest.</summary>
    public void Refresh()
    {
        var selected = _selected >= 0 && _selected < _entries.Count ? _entries[_selected].QuestNum : 0;
        _entries = BuildList(State.Quests);
        _selected = _entries.FindIndex(e => e.QuestNum == selected);
        _scroll = Math.Clamp(_scroll, 0, Math.Max(0, _entries.Count - VisibleRows));
    }

    private int LineHeight => Math.Max(1, R.Fonts.Georgia.LineHeight);

    private int VisibleRows => Math.Max(1, ListBounds(Area).Height / LineHeight);

    /// <summary>VB6 <c>DrawQuestLog</c>, and the list box frmMain showed over it.</summary>
    public override void Draw()
    {
        var a = Area;
        WindowArt.Background(R, 6, a);
        R.RenderText("Quest Log", a.X + GuiLayout.VbLong((a.Width / 2.0) - (R.TextWidth("Quest log") / 2.0)), a.Y + 5, VbColors.White);
        foreach (var number in PageButtons)
        {
            var button = Layout.Buttons[number];
            Hud.DrawButton(number, a.X + button.X, a.Y + button.Y);
        }

        DrawList(R, ListBounds(a), _entries.Select(e => e.Text).ToList(), _scroll, _selected);
    }

    /// <summary>
    /// A VB6 list box as frmMain showed it (flat, black, Georgia 9 in white): the rows from <paramref name="scroll"/>,
    /// the selected one highlighted.
    /// </summary>
    internal static void DrawList(Renderer r, Rectangle bounds, IReadOnlyList<string> rows, int scroll, int selected)
    {
        r.Fill(bounds, Color.Black);
        var georgia = r.Fonts.Georgia;
        var lineHeight = Math.Max(1, georgia.LineHeight);
        for (var row = scroll; row < rows.Count; row++)
        {
            var y = bounds.Y + ((row - scroll) * lineHeight);
            if (y + lineHeight > bounds.Bottom)
            {
                break;
            }

            if (row == selected)
            {
                r.Fill(new Rectangle(bounds.X, y, bounds.Width, lineHeight), new Color(0, 120, 215));
            }

            r.RenderText(georgia, rows[row], bounds.X + 2, y, VbColors.White);
        }
    }

    /// <summary>VB6 <c>QUESTLOG_MouseDown</c>: Shift+Alt opens the selected quest's wiki page; else picks a list row or presses a page button.</summary>
    public override void MouseDown(MouseButton button)
    {
        var a = Area;
        if (ShopWindow.WikiKeysDown(Hud))
        {
            if (_selected >= 0 && _selected < _entries.Count)
            {
                Hud.OpenUrl(WikiUrl(_entries[_selected]));
            }

            return;
        }

        var row = RowAt(ListBounds(a), LineHeight, _scroll, _entries.Count, Mouse.X, Mouse.Y);
        if (row >= 0)
        {
            _selected = row;
        }

        foreach (var number in PageButtons)
        {
            var b = Layout.Buttons[number];
            if (b.Contains(a.X + b.X, a.Y + b.Y, Mouse.X, Mouse.Y))
            {
                b.State = GuiButton.Clicked;
            }
        }
    }

    /// <summary>VB6 <c>QUESTLOG_MouseUp</c>: a page button shows that page of the selected quest (VB6 needed no press first).</summary>
    public override void MouseUp(MouseButton button)
    {
        var a = Area;
        for (var page = 1; page <= PageButtons.Length; page++)
        {
            var b = Layout.Buttons[PageButtons[page - 1]];
            if (!b.Contains(a.X + b.X, a.Y + b.Y, Mouse.X, Mouse.Y))
            {
                continue;
            }

            if (_selected < 0 || _selected >= _entries.Count)
            {
                return;
            }

            var questNum = _entries[_selected].QuestNum;
            if (BuildPage(State, questNum, page) is { } shown && Hud.Window<QuestDialogueWindow>() is { } dialogue)
            {
                dialogue.Show(questNum, VbString.TrimToNull(State.Quests.Definitions[questNum].Name), shown.Subtitle, shown.Say,
                    shown.CancelQuest ? QuestDialogueWindow.CancelQuestText : null);
            }

            Hud.PlaySound(Hud.SoundButtonClick);
        }
    }

    /// <summary>The wheel scrolls the list (the VB6 list box scrolled itself).</summary>
    public override bool MouseScroll(bool down)
    {
        _scroll = Math.Clamp(_scroll + (down ? 1 : -1), 0, Math.Max(0, _entries.Count - VisibleRows));
        return false;
    }

    public override void Opened() => Refresh();

    private static void AppendItems(StringBuilder text, InventorySlot[] items, Func<int, string> name)
    {
        for (var i = 1; i <= MaxQuestItems; i++)
        {
            if (items[i].ItemNum > 0)
            {
                text.Append(' ').Append(name(items[i].ItemNum)).Append('(').Append(items[i].Value.ToString(CultureInfo.InvariantCulture)).Append(')');
            }
        }
    }
}
