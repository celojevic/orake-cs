using Orake.Client.Core.State;
using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Persistence;
using Orake.Common.Protocol;
using Orake.Common.Text;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.Core.Features;

/// <summary>
/// Quests (VB6 <c>modQuests</c> and the quest handlers of <c>modHandleData</c>: <c>HandleUpdateQuest</c>,
/// <c>HandlePlayerQuest</c>, <c>HandleQuestMessage</c>, <c>HandleQuestComplete</c>, <c>HandleStartQuest</c>).
/// </summary>
public sealed class QuestFeature(GameClient client) : ClientFeature(client)
{
    /// <summary>VB6 <c>PlayerHandleQuest</c> orders.</summary>
    public const int AcceptOrder = 1, CancelOrder = 2;

    /// <summary>VB6 <c>LenB(Quest(N))</c>: the size of a quest record as the server sends it.</summary>
    private static readonly int QuestRecordSize = Vb6MemoryWriter.SizeOf(new QuestDefinition());

    /// <summary>A quest definition arrived (UpdateQuest), with its number.</summary>
    public event Action<int>? QuestUpdated;

    /// <summary>Our quest progress changed; refresh the quest log (VB6 <c>RefreshQuestLog</c>).</summary>
    public event Action? QuestLogChanged;

    /// <summary>
    /// Open the quest dialogue (VB6 <c>HandleQuestMessage</c>, <c>GUI_QUESTDIALOGUE</c>): the quest's name and the message.
    /// When <see cref="QuestState.OfferedQuest"/> is set, show the Accept button (<see cref="AcceptOfferedQuest"/>).
    /// </summary>
    public event Action<QuestDialogue>? DialogueOpened;

    /// <summary>A quest was completed; show the "quest complete" banner (VB6 <c>InitQuestImage</c>).</summary>
    public event Action? QuestCompleted;

    /// <summary>The tracked quest or what it points at changed (VB6 <c>TrackQuest</c>, <c>TutType</c>, <c>TutIndex</c>).</summary>
    public event Action? TrackingChanged;

    public override void Register()
    {
        Handle(ServerPacket.UpdateQuest, HandleUpdateQuest);
        Handle(ServerPacket.PlayerQuest, HandlePlayerQuest);
        Handle(ServerPacket.QuestMessage, HandleQuestMessage);
        Handle(ServerPacket.QuestComplete, _ => QuestCompleted?.Invoke());
        Handle(ServerPacket.StartQuest, HandleStartQuest);
    }

    // ---- Senders (VB6 modQuests) ----

    /// <summary>VB6 <c>PlayerHandleQuest</c>: order 1 accepts the quest, 2 cancels it.</summary>
    public void SendPlayerHandleQuest(int questNum, int order)
    {
        var p = Packet(ClientPacket.PlayerHandleQuest, 12);
        p.WriteInt32(questNum);
        p.WriteInt32(order);
        Send(p);
    }

    public void AcceptQuest(int questNum) => SendPlayerHandleQuest(questNum, AcceptOrder);

    /// <summary>The quest dialogue's "Cancel Quest" (VB6 <c>RunQuestDialogueExtraLabel</c>).</summary>
    public void CancelQuest(int questNum)
    {
        SendPlayerHandleQuest(questNum, CancelOrder);
        RefreshQuestLog();
    }

    /// <summary>The quest dialogue's Accept button (VB6 <c>QuestAccept_MouseDown</c>). Returns false when nothing is offered.</summary>
    public bool AcceptOfferedQuest()
    {
        var quests = State.Quests;
        if (!QuestState.IsValid(quests.OfferedQuest))
        {
            return false;
        }

        AcceptQuest(quests.OfferedQuest);
        quests.OfferedQuest = 0;
        RefreshQuestLog();
        return true;
    }

    /// <summary>VB6 <c>UpdateQuestLog</c>: asks for our quest progress (PlayerQuest).</summary>
    public void SendQuestLogUpdate()
    {
        var p = Packet(ClientPacket.QuestLogUpdate, 8);
        p.WriteByte(1);
        Send(p);
    }

    /// <summary>VB6 <c>SendRequestQuests</c>: every quest definition.</summary>
    public void SendRequestQuests()
    {
        var p = Packet(ClientPacket.RequestQuests, 8);
        p.WriteByte(1);
        Send(p);
    }

    // ---- Handlers ----

    /// <summary>VB6 <c>HandleUpdateQuest</c>: the quest's raw VB6 memory bytes. (VB6 also saved it to its quest cache.)</summary>
    private void HandleUpdateQuest(PacketReader r)
    {
        var questNum = r.ReadInt32();
        var data = new byte[QuestRecordSize];
        for (var i = 0; i < data.Length; i++)
        {
            data[i] = r.ReadByte();
        }

        if (r.HasFailed || !QuestState.IsValid(questNum))
        {
            Client.Log($"Quest {questNum} data was invalid; ignoring it.");
            return;
        }

        State.Quests.Definitions[questNum] = Vb6MemoryReader.Read<QuestDefinition>(data);
        QuestUpdated?.Invoke(questNum);
    }

    /// <summary>VB6 <c>HandlePlayerQuest</c>: status, task and count for every quest.</summary>
    private void HandlePlayerQuest(PacketReader r)
    {
        var progress = State.Quests.Progress;
        for (var i = 1; i <= MaxQuests && !r.HasFailed; i++)
        {
            progress[i].Status = r.ReadInt32();
            progress[i].ActualTask = r.ReadInt32();
            progress[i].CurrentCount = r.ReadInt32();
        }

        RefreshQuestLog();
    }

    /// <summary>
    /// VB6 <c>HandleQuestMessage</c>. VB6 left the previous offer's Accept button up when a message without an offer
    /// followed; here every message sets (or clears) the offer.
    /// </summary>
    private void HandleQuestMessage(PacketReader r)
    {
        var questNum = r.ReadInt32();
        if (!QuestState.IsValid(questNum))
        {
            return;
        }

        var message = r.ReadString().Trim(' ');
        var offered = r.ReadInt32();
        State.Quests.OfferedQuest = QuestState.IsValid(offered) ? offered : 0;
        DialogueOpened?.Invoke(new QuestDialogue(questNum, VbString.Trim(State.Quests.Definitions[questNum].Name), message, State.Quests.OfferedQuest));
    }

    /// <summary>VB6 <c>HandleStartQuest</c>: tracks the quest and points the tracker at its current task's target.</summary>
    private void HandleStartQuest(PacketReader r)
    {
        var quests = State.Quests;
        quests.TrackQuest = r.ReadInt32();
        if (!QuestState.IsValid(quests.TrackQuest))
        {
            TrackingChanged?.Invoke();
            return;
        }

        var task = quests.Progress[quests.TrackQuest].ActualTask;
        if (task is >= 1 and <= MaxQuestTasks)
        {
            var t = quests.Definitions[quests.TrackQuest].Tasks[task];
            switch (t.Order)
            {
                case 1 or 3 or 5 or 8 when t.Npc is > 0 and <= MaxNpcs: // slay, talk, give, get: an NPC
                    quests.TrackType = 1;
                    quests.TrackIndex = t.Npc;
                    break;
                case 2 when t.Item is > 0 and <= MaxItems: // gather an item
                    quests.TrackType = 3;
                    quests.TrackIndex = t.Item;
                    break;
                case 7 when t.Resource is > 0 and <= MaxResources: // train with a resource
                    quests.TrackType = 2;
                    quests.TrackIndex = t.Resource;
                    break;
            }
        }

        TrackingChanged?.Invoke();
    }

    /// <summary>VB6 <c>RefreshQuestLog</c>: stops tracking a completed quest, then the front end redraws the log.</summary>
    private void RefreshQuestLog()
    {
        var quests = State.Quests;
        if (QuestState.IsValid(quests.TrackQuest) && quests.IsCompleted(quests.TrackQuest))
        {
            quests.TrackQuest = 0;
            quests.TrackType = 0;
            quests.TrackIndex = 0;
            TrackingChanged?.Invoke();
        }

        QuestLogChanged?.Invoke();
    }
}

/// <summary>What the quest dialogue shows (VB6 <c>RenderQuestName</c>, <c>QuestSay</c>, <c>QuestAcceptTag</c>).</summary>
/// <param name="QuestNum">The quest the message is about.</param>
/// <param name="QuestName">Its trimmed name.</param>
/// <param name="Message">The text (VB6 <c>QuestSay</c>; subtitle "Info:").</param>
/// <param name="OfferedQuest">The quest the Accept button accepts, or 0 for no button.</param>
public sealed record QuestDialogue(int QuestNum, string QuestName, string Message, int OfferedQuest);
