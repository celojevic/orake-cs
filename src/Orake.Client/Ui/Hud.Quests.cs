using Orake.Client.Core.State;
using Orake.Client.Graphics;
using Orake.Common.Text;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.Ui;

/// <summary>A line of the tracked-quest text (VB6 <c>DrawTrackQuest</c>).</summary>
public readonly record struct TrackLine(string Text, int Colour);

/// <summary>
/// The quest text that isn't a window: the tracked quest down the left side (VB6 <c>DrawTrackQuest</c>) and the
/// "quest complete" banner (VB6 <c>RenderQuestComplete</c>, <c>InitQuestImage</c> and its 20 ms fade in the game loop).
/// </summary>
public sealed partial class Hud
{
    /// <summary>The banner's start (VB6 <c>HandleQuestComplete</c>: top 200, alpha 255) and its step every 20 ms (alpha -6, top -3).</summary>
    public const int QuestImageStartTop = 200, QuestImageStepMs = 20;

    private long _questCompleteAt = -1;
    private int _trackMapRequested;

    /// <summary>
    /// The banner after <paramref name="elapsedMs"/>: VB6 took 6 from the alpha and 3 from the top every 20 ms, and
    /// stopped once the alpha reached 0. Null when it is over.
    /// </summary>
    public static (int Alpha, int Top)? QuestImage(long elapsedMs)
    {
        if (elapsedMs < 0)
        {
            return null;
        }

        var steps = elapsedMs / QuestImageStepMs;
        var alpha = 255 - (6 * steps);
        if (alpha <= 0)
        {
            return null;
        }

        return ((int)alpha, (int)Math.Max(0, QuestImageStartTop - (3 * steps)));
    }

    /// <summary>
    /// VB6 <c>DrawTrackQuest</c>'s text for the tracked quest's current task: the quest name in white, then what to do
    /// and the count in cyan, and the tracker target it implies (1 NPC, 2 resource, 3 item, 0 none; null when the task
    /// has no valid target). <paramref name="mapName"/> is VB6 <c>TrackString</c>, the "reach map" task's map name.
    /// </summary>
    public static (List<TrackLine> Lines, int TrackType, int TrackIndex)? TrackQuestText(ClientState state, string mapName)
    {
        var quests = state.Quests;
        if (!QuestState.IsValid(quests.TrackQuest) || !quests.InProgress(quests.TrackQuest))
        {
            return null;
        }

        var progress = quests.Progress[quests.TrackQuest];
        if (progress.ActualTask is < 1 or > MaxQuestTasks)
        {
            return null;
        }

        var quest = quests.Definitions[quests.TrackQuest];
        var task = quest.Tasks[progress.ActualTask];
        var lines = new List<TrackLine> { new(VbString.TrimToNull(quest.Name), VbColors.White) };
        var count = progress.CurrentCount + "/" + task.Amount;
        string Npc(int n) => VbString.TrimToNull(state.Npcs[n].Name);
        string Item(int n) => state.Items.Item(n) is { } item ? VbString.TrimToNull(item.Name) : string.Empty;
        bool ValidNpc() => task.Npc is > 0 and <= MaxNpcs;
        bool ValidItem() => task.Item is > 0 and <= MaxItems;
        void Add(params string[] texts) => lines.AddRange(texts.Select(t => new TrackLine(t, VbColors.Cyan)));

        switch (task.Order)
        {
            case 1 when ValidNpc():
                Add("Slay " + Npc(task.Npc), count);
                return (lines, 1, task.Npc);
            case 2 when ValidItem():
                Add("Collect " + Item(task.Item), count);
                return (lines, 3, task.Item);
            case 3 when ValidNpc():
                Add("Talk to " + Npc(task.Npc));
                return (lines, 1, task.Npc);
            case 4 when task.Map is > 0 and <= MaxMaps:
                Add("Reach " + mapName);
                return (lines, 0, 0);
            case 5 when ValidItem() && ValidNpc():
                Add("Give " + Item(task.Item) + " to " + Npc(task.Npc), count);
                return (lines, 1, task.Npc);
            case 6:
                Add("Kill Players", count);
                return (lines, 0, 0);
            case 7 when task.Resource is > 0 and <= MaxResources:
                Add("Collect resources from a " + VbString.TrimToNull(state.Resources[task.Resource].Name), count);
                return (lines, 2, task.Resource);
            case 8 when ValidNpc():
                Add("Get " + Item(task.Item) + " from " + Npc(task.Npc));
                return (lines, 1, task.Npc);
            default:
                return (lines, -1, 0);
        }
    }

    /// <summary>VB6 <c>HandleQuestComplete</c>: starts the banner.</summary>
    private void QuestCompleted() => _questCompleteAt = Context.Tick;

    /// <summary>
    /// VB6 <c>DrawTrackQuest</c>. Like VB6, a tracked quest that is no longer in progress stops being tracked, and the
    /// tracker follows the task. VB6 asked the server for the "reach" map's name every frame; it is asked once per map here.
    /// </summary>
    private void DrawTrackQuest()
    {
        var state = Context.State;
        var quests = state.Quests;
        if (!QuestState.IsValid(quests.TrackQuest))
        {
            return;
        }

        if (!quests.InProgress(quests.TrackQuest))
        {
            quests.TrackQuest = 0;
            quests.TrackType = 0;
            quests.TrackIndex = 0;
            return;
        }

        var task = quests.Progress[quests.TrackQuest].ActualTask;
        if (task is >= 1 and <= MaxQuestTasks && quests.Definitions[quests.TrackQuest].Tasks[task] is { Order: 4, Map: > 0 and <= MaxMaps } reach
            && _trackMapRequested != reach.Map)
        {
            _trackMapRequested = reach.Map;
            Context.Client.Session.SendGetMapName(reach.Map);
        }

        if (TrackQuestText(state, state.Session.TrackString) is not { } text)
        {
            return;
        }

        var r = Context.Renderer;
        var y = GuiLayout.VbLong(Layout.ScreenHeight / 3.0);
        foreach (var line in text.Lines)
        {
            r.RenderText(line.Text, 10, y, line.Colour);
            y += 20;
        }

        if (text.TrackType >= 0)
        {
            quests.TrackType = text.TrackType;
            quests.TrackIndex = text.TrackIndex;
        }
    }

    /// <summary>VB6 <c>RenderQuestComplete</c>: the 400x100 banner, centred, fading out as it rises.</summary>
    private void RenderQuestComplete()
    {
        if (_questCompleteAt < 0)
        {
            return;
        }

        if (QuestImage(Context.Tick - _questCompleteAt) is not { } image)
        {
            _questCompleteAt = -1;
            return;
        }

        var left = GuiLayout.VbLong((Layout.ScreenWidth / 2.0) - 200);
        Context.Renderer.RenderTexture(MiscTexture.QuestComplete, left, image.Top, 0, 0, 400, 100, 400, 100, Tooltips.Argb(image.Alpha, 255, 255, 255));
    }
}
