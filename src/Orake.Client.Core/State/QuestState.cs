using Orake.Common.Game;
using Orake.Common.Text;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.Core.State;

/// <summary>Quest definitions, our progress and the tracked quest (VB6 <c>modQuests</c>, <c>TrackQuest</c>, <c>TutType</c>/<c>TutIndex</c>).</summary>
public sealed class QuestState
{
    /// <summary>VB6 <c>QUEST_NOT_STARTED</c>.</summary>
    public const int NotStarted = 0;

    /// <summary>VB6 <c>QUEST_STARTED</c>.</summary>
    public const int Started = 1;

    /// <summary>VB6 <c>QUEST_COMPLETED</c>.</summary>
    public const int Completed = 2;

    /// <summary>VB6 <c>QUEST_COMPLETED_BUT</c>: completed, and the quest may be taken again.</summary>
    public const int CompletedButRepeatable = 3;

    public QuestState()
    {
        for (var i = 0; i < Definitions.Length; i++)
        {
            Definitions[i] = new QuestDefinition();
            Progress[i] = new PlayerQuest();
        }
    }

    /// <summary>Quest definitions (VB6 <c>Quest()</c>), 1-based.</summary>
    public QuestDefinition[] Definitions { get; } = new QuestDefinition[MaxQuests + 1];

    /// <summary>Our progress on each quest (VB6 <c>Player(MyIndex).PlayerQuest()</c>), 1-based.</summary>
    public PlayerQuest[] Progress { get; } = new PlayerQuest[MaxQuests + 1];

    /// <summary>The quest being tracked on screen (VB6 <c>TrackQuest</c>); 0 for none.</summary>
    public int TrackQuest { get; set; }

    /// <summary>What the tracker points at: 1 = NPC, 2 = resource, 3 = item, 0 = nothing (VB6 <c>TutType</c>).</summary>
    public int TrackType { get; set; }

    /// <summary>The NPC, resource or item number the tracker points at (VB6 <c>TutIndex</c>).</summary>
    public int TrackIndex { get; set; }

    /// <summary>The quest offered by the open quest dialogue, accepted with its Accept button (VB6 <c>QuestAcceptTag</c>); 0 for none.</summary>
    public int OfferedQuest { get; set; }

    /// <summary>VB6 <c>QuestInProgress</c>.</summary>
    public bool InProgress(int questNum) => IsValid(questNum) && Progress[questNum].Status == Started;

    /// <summary>VB6 <c>QuestCompleted</c>: completed, repeatable or not.</summary>
    public bool IsCompleted(int questNum) =>
        IsValid(questNum) && Progress[questNum].Status is Completed or CompletedButRepeatable;

    /// <summary>VB6 <c>GetQuestNum</c>: the first quest with this (trimmed) name, or 0.</summary>
    public int Find(string name)
    {
        var wanted = name.Trim();
        if (wanted.Length == 0)
        {
            return 0;
        }

        for (var i = 1; i <= MaxQuests; i++)
        {
            if (VbString.Trim(Definitions[i].Name) == wanted)
            {
                return i;
            }
        }

        return 0;
    }

    public static bool IsValid(int questNum) => questNum is >= 1 and <= MaxQuests;
}
