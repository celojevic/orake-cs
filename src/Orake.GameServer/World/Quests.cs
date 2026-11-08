using Microsoft.Extensions.Logging;
using Orake.Common.Game;
using Orake.Common.Protocol;
using Orake.Common.Text;
using Orake.GameServer.Content;
using Orake.GameServer.Networking;

namespace Orake.GameServer.World;

/// <summary>Quest task kinds (VB6 <c>QUEST_TYPE_GO*</c>), stored in <see cref="QuestTask.Order"/>.</summary>
public enum QuestTaskType
{
    Slay = 1,
    Gather,
    Talk,
    Reach,
    Give,
    Kill,
    Train,
    Get,
}

/// <summary>A character's progress on a quest (VB6 <c>QUEST_NOT_STARTED</c> ...).</summary>
public static class QuestStatus
{
    public const int NotStarted = 0;
    public const int Started = 1;
    public const int Completed = 2;
    /// <summary>Completed, and the quest may be taken again.</summary>
    public const int CompletedRepeatable = 3;
}

/// <summary>
/// The quest system (VB6 modSvQuests: CanStartQuest, QuestInProgress, CheckTasks, CheckTask, EndQuest, QuestMessage,
/// SendPlayerQuests, and HandlePlayerHandleQuest). Comments mark the VB6 bugs that were fixed.
/// </summary>
public sealed class QuestService
{
    /// <summary>VB6 refuses a new quest when more than this many are in progress (so 16 can be).</summary>
    private const int MaxQuestsInProgress = 15;

    private readonly ClientSessions _sessions;
    private readonly GameContent _content;
    private readonly GamePackets _packets;
    private readonly Inventory _inventory;
    private readonly Progression _progression;
    private readonly PlayerPersistence _persistence;
    private readonly Combat _combat;
    private readonly ILogger _playerLog;

    public QuestService(
        ClientSessions sessions,
        GameContent content,
        GamePackets packets,
        Inventory inventory,
        Progression progression,
        PlayerPersistence persistence,
        Combat combat,
        ILoggerFactory loggers)
    {
        _sessions = sessions;
        _content = content;
        _packets = packets;
        _inventory = inventory;
        _progression = progression;
        _persistence = persistence;
        _combat = combat;
        _playerLog = loggers.CreateLogger("Orake.PlayerLog");

        combat.NpcKilled += (killer, npcNum) => CheckTasks(killer, QuestTaskType.Slay, npcNum);
        combat.PlayerKilledPlayer += (killer, victim) => CheckTasks(killer, QuestTaskType.Kill, victim.Slot);
        combat.ResourceHit += (session, resourceNum) => CheckTasks(session, QuestTaskType.Train, resourceNum);
        inventory.ItemGathered += (session, itemNum) => CheckTasks(session, QuestTaskType.Gather, itemNum);
    }

    public bool IsValidQuest(int questNum) => questNum >= 1 && questNum <= GameConstants.MaxQuests && questNum < _content.Quests.Length;

    public QuestDefinition Quest(int questNum) => _content.Quests[questNum];

    private string QuestName(int questNum) => VbString.Trim(Quest(questNum).Name);

    private static PlayerQuest Progress(ClientSession session, int questNum) => session.Character!.Quests[questNum];

    /// <summary>VB6 <c>QuestInProgress</c>.</summary>
    public bool InProgress(ClientSession session, int questNum) =>
        session.Character is not null && IsValidQuest(questNum) && Progress(session, questNum).Status == QuestStatus.Started;

    /// <summary>
    /// VB6 <c>CanStartQuest</c>: level, required items and the previous quest. Like VB6, a completed repeatable
    /// quest is reopened here, and the required classes are not checked.
    /// </summary>
    public bool CanStart(ClientSession session, int questNum)
    {
        if (session.Character is not { } c || !IsValidQuest(questNum) || InProgress(session, questNum))
        {
            return false;
        }

        var quest = Quest(questNum);
        var progress = Progress(session, questNum);
        if (progress.Status == QuestStatus.Completed)
        {
            if (quest.Repeat != 1)
            {
                return false;
            }

            progress.Status = QuestStatus.CompletedRepeatable;
        }

        if (progress.Status is not (QuestStatus.NotStarted or QuestStatus.CompletedRepeatable))
        {
            _packets.BattleMsg(session, $"You have already completed {QuestName(questNum)}!", ChatColor.BrightRed);
            return false;
        }

        if (quest.RequiredLevel > c.Level)
        {
            _packets.BattleMsg(session, $"You need to be level {quest.RequiredLevel} to accept this quest!", ChatColor.BrightRed);
            return false;
        }

        for (var i = 1; i <= GameConstants.MaxQuestItems; i++)
        {
            var itemNum = quest.RequiredItem[i].ItemNum;
            if (itemNum > 0 && _inventory.HasItem(session, itemNum) == 0)
            {
                _packets.BattleMsg(session, $"You need a {_inventory.ItemName(itemNum)} to accept this quest!", ChatColor.BrightRed);
                return false;
            }
        }

        if (IsValidQuest(quest.RequiredQuest)
            && Progress(session, quest.RequiredQuest).Status is QuestStatus.NotStarted or QuestStatus.Started)
        {
            _packets.BattleMsg(session, $"You need to complete the {QuestName(quest.RequiredQuest)} quest in order to accept this one!", ChatColor.BrightRed);
            return false;
        }

        return true;
    }

    /// <summary>
    /// The quest-giver dialog for an NPC or event (VB6 code in CanPlayerAttackNpc and the GiveQuest event): the
    /// offer (speech 1) if the quest can be started, else the reminder (speech 2) while it is in progress. Returns
    /// whether a dialog was handled (VB6 <c>Exit Function</c>).
    /// </summary>
    public bool OfferQuest(ClientSession session, int questNum, string? alreadyCompletedMessage)
    {
        var progress = Progress(session, questNum);
        if (progress.Status == QuestStatus.Completed)
        {
            if (Quest(questNum).Repeat != 1)
            {
                if (alreadyCompletedMessage is not null)
                {
                    _packets.BattleMsg(session, alreadyCompletedMessage, ChatColor.BrightRed);
                }

                return true;
            }

            progress.Status = QuestStatus.CompletedRepeatable;
        }

        if (CanStart(session, questNum))
        {
            Message(session, questNum, Quest(questNum).Speech[1], questNum);
            return true;
        }

        if (InProgress(session, questNum))
        {
            Message(session, questNum, Quest(questNum).Speech[2], 0);
            return true;
        }

        return false;
    }

    // ---------------------------------------------------------------------------------------------
    // Packets
    // ---------------------------------------------------------------------------------------------

    /// <summary>VB6 <c>QuestMessage</c>: a quest dialog; a non-zero last value offers that quest.</summary>
    public void Message(ClientSession session, int questNum, string message, int questNumForStart)
    {
        var text = VbString.Trim(message);
        var p = ClientSessions.Packet(ServerPacket.QuestMessage, text.Length + 16);
        p.WriteInt32(questNum);
        p.WriteString(text);
        p.WriteInt32(questNumForStart);
        ClientSessions.SendTo(session, p);
    }

    /// <summary>VB6 <c>SendPlayerQuests</c>: progress on every quest.</summary>
    public void SendProgress(ClientSession session)
    {
        if (session.Character is not { } c)
        {
            return;
        }

        var p = ClientSessions.Packet(ServerPacket.PlayerQuest, 4 + (GameConstants.MaxQuests * 12));
        for (var i = 1; i <= GameConstants.MaxQuests; i++)
        {
            p.WriteInt32(c.Quests[i].Status);
            p.WriteInt32(c.Quests[i].ActualTask);
            p.WriteInt32(c.Quests[i].CurrentCount);
        }

        ClientSessions.SendTo(session, p);
    }

    /// <summary>VB6 <c>SendQuests(Index, True)</c>: every named quest definition.</summary>
    public void SendDefinitions(ClientSession session)
    {
        for (var i = 1; i < _content.Quests.Length; i++)
        {
            if (VbString.TrimToNull(_content.Quests[i].Name).Length > 0)
            {
                ClientSessions.SendTo(session, GamePackets.RecordPacket(ServerPacket.UpdateQuest, i, _content.Quests[i]));
            }
        }
    }

    private static void SendStartQuest(ClientSession session, int questNum)
    {
        var p = ClientSessions.Packet(ServerPacket.StartQuest, 8);
        p.WriteInt32(questNum);
        ClientSessions.SendTo(session, p);
    }

    private static void SendQuestComplete(ClientSession session) =>
        ClientSessions.SendTo(session, ClientSessions.Packet(ServerPacket.QuestComplete, 4));

    private void SendPlayerData(ClientSession session) => _sessions.SendToMap(session.Map, _packets.PlayerData(session));

    // ---------------------------------------------------------------------------------------------
    // Accepting and cancelling (VB6 HandlePlayerHandleQuest)
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// Accepts a quest and hands out its start items. (VB6 skipped <c>CanStartQuest</c> here, so a modified client
    /// could accept any quest regardless of level, items or previous quests. It also kept the start items it had
    /// already given when the inventory ran out of space, so the same quest could be "accepted" again for more.)
    /// </summary>
    public void Accept(ClientSession session, int questNum)
    {
        if (session.Character is null || !IsValidQuest(questNum))
        {
            return;
        }

        var progress = Progress(session, questNum);
        if (progress.Status is QuestStatus.Started or QuestStatus.Completed)
        {
            return;
        }

        if (session.Character.Quests.Skip(1).Count(q => q.Status == QuestStatus.Started) > MaxQuestsInProgress)
        {
            _packets.BattleMsg(session, "You cannot have more than 15 quests in progress.", ChatColor.BrightRed);
            return;
        }

        if (!CanStart(session, questNum))
        {
            return;
        }

        var quest = Quest(questNum);
        var given = new List<(int Item, int Amount)>();
        for (var i = 1; i <= GameConstants.MaxQuestItems; i++)
        {
            var itemNum = quest.GiveItem[i].ItemNum;
            if (itemNum < 0 || itemNum > GameConstants.MaxItems)
            {
                TakeBack(session, given);
                return;
            }

            if (itemNum == 0 || !_inventory.IsValidItem(itemNum))
            {
                continue;
            }

            var value = quest.GiveItem[i].Value;
            if (_inventory.FindOpenSlot(session, itemNum) == 0)
            {
                _packets.BattleMsg(session, "You do not have enough inventory space to accept the quest.", ChatColor.BrightRed);
                TakeBack(session, given);
                return;
            }

            if (_inventory.IsStackable(itemNum))
            {
                _inventory.Give(session, itemNum, value);
                given.Add((itemNum, value));
                _playerLog.LogInformation("{Name} got {Amount} {Item} by accepting quest '{Quest}'", session.Name, value, _inventory.ItemName(itemNum), QuestName(questNum));
                continue;
            }

            for (var n = 1; n <= value; n++)
            {
                if (_inventory.FindOpenSlot(session, itemNum) == 0)
                {
                    _packets.BattleMsg(session, "You do not have enough inventory space. Please make space to take the quest.", ChatColor.BrightRed);
                    TakeBack(session, given);
                    return;
                }

                _inventory.Give(session, itemNum, 1);
                given.Add((itemNum, 1));
                _playerLog.LogInformation("{Name} got {Item} by accepting quest '{Quest}'", session.Name, _inventory.ItemName(itemNum), QuestName(questNum));
            }
        }

        progress.Status = QuestStatus.Started;
        progress.ActualTask = 1;
        progress.CurrentCount = 0;
        _packets.PlayerMsg(session, $"New quest accepted: {QuestName(questNum)}!", ChatColor.BrightGreen);

        _persistence.SaveAccount(session);
        SendPlayerData(session);
        SendProgress(session);
        SendStartQuest(session, questNum);
    }

    private void TakeBack(ClientSession session, List<(int Item, int Amount)> given)
    {
        foreach (var (item, amount) in given)
        {
            _inventory.Take(session, item, amount);
        }
    }

    /// <summary>
    /// Cancels a quest and takes back its start items. (VB6 also "cancelled" quests that were never started and
    /// took those items from players who merely owned them; only quests in progress can be cancelled now.)
    /// </summary>
    public void Cancel(ClientSession session, int questNum)
    {
        if (!InProgress(session, questNum))
        {
            return;
        }

        var progress = Progress(session, questNum);
        progress.Status = QuestStatus.NotStarted;
        progress.ActualTask = 1;
        progress.CurrentCount = 0;
        _packets.PlayerMsg(session, $"{QuestName(questNum)} has been canceled!", ChatColor.BrightGreen);

        var quest = Quest(questNum);
        for (var i = 1; i <= GameConstants.MaxQuestItems; i++)
        {
            var itemNum = quest.GiveItem[i].ItemNum;
            if (!_inventory.IsValidItem(itemNum) || _inventory.HasItem(session, itemNum) == 0)
            {
                continue;
            }

            if (_inventory.IsStackable(itemNum))
            {
                _inventory.Take(session, itemNum, quest.GiveItem[i].Value);
                _playerLog.LogInformation("{Name} lost {Amount} {Item} by canceling quest '{Quest}'", session.Name, quest.GiveItem[i].Value, _inventory.ItemName(itemNum), QuestName(questNum));
                continue;
            }

            for (var n = 1; n <= quest.GiveItem[i].Value; n++)
            {
                _inventory.Take(session, itemNum, 1);
                _playerLog.LogInformation("{Name} lost {Item} by canceling quest '{Quest}'", session.Name, _inventory.ItemName(itemNum), QuestName(questNum));
            }
        }

        _persistence.SaveAccount(session);
        SendPlayerData(session);
        SendProgress(session);
    }

    // ---------------------------------------------------------------------------------------------
    // Tasks
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// VB6 <c>CheckTasks</c>: every quest in progress whose current task is of this type. (VB6 crashed with a
    /// subscript error once a quest went past its 10th task; such a quest is skipped.)
    /// </summary>
    public void CheckTasks(ClientSession session, QuestTaskType type, int target)
    {
        if (session.Character is not { } c)
        {
            return;
        }

        for (var q = 1; q <= GameConstants.MaxQuests && q < _content.Quests.Length; q++)
        {
            if (c.Quests[q].Status != QuestStatus.Started)
            {
                continue;
            }

            var actualTask = c.Quests[q].ActualTask;
            if (actualTask is >= 1 and <= GameConstants.MaxQuestTasks && Quest(q).Tasks[actualTask].Order == (int)type)
            {
                CheckTask(session, q, type, target, actualTask);
            }
        }
    }

    private void CheckTask(ClientSession session, int questNum, QuestTaskType type, int target, int actualTask)
    {
        var quest = Quest(questNum);
        var task = quest.Tasks[actualTask];
        var name = QuestName(questNum);
        var progress = Progress(session, questNum);

        switch (type)
        {
            case QuestTaskType.Slay:
                if (target != task.Npc)
                {
                    return;
                }

                var npcName = target > 0 && target < _content.Npcs.Length ? VbString.Trim(_content.Npcs[target].Name) : string.Empty;
                CountForParty(session, questNum, actualTask, $" {npcName} killed.");
                break;

            case QuestTaskType.Gather:
                if (target != task.Item)
                {
                    return;
                }

                // Kept from VB6: a stack sets the count to its own amount (the last stack wins), other items add 1.
                progress.CurrentCount = 0;
                foreach (var slot in session.Character!.Inventory.Skip(1).Where(s => s.ItemNum == target))
                {
                    progress.CurrentCount = _inventory.IsStackable(target) ? slot.Value : progress.CurrentCount + 1;
                }

                _packets.BattleMsg(session, $"Quest: {name} - You have {progress.CurrentCount}/{task.Amount} {_inventory.ItemName(target)}", ChatColor.Yellow);
                if (progress.CurrentCount >= task.Amount)
                {
                    FinishTask(session, questNum, actualTask);
                }

                break;

            case QuestTaskType.Talk:
            case QuestTaskType.Reach:
                if (target != (type == QuestTaskType.Talk ? task.Npc : task.Map))
                {
                    return;
                }

                if (progress.CurrentCount >= task.Amount)
                {
                    FinishTask(session, questNum, actualTask);
                }

                break;

            case QuestTaskType.Give:
                if (target != task.Npc)
                {
                    return;
                }

                GiveItemsToNpc(session, questNum, actualTask);
                break;

            case QuestTaskType.Kill:
                CountForParty(session, questNum, actualTask, " players killed.");
                break;

            case QuestTaskType.Train:
                if (target != task.Resource)
                {
                    return;
                }

                progress.CurrentCount++;
                _packets.BattleMsg(session, $"Quest: {name} - {progress.CurrentCount}/{task.Amount} hits.", ChatColor.Yellow);
                if (progress.CurrentCount >= task.Amount)
                {
                    FinishTask(session, questNum, actualTask);
                }

                break;

            case QuestTaskType.Get:
                if (target != task.Npc)
                {
                    return;
                }

                if (_inventory.FreeSlots(session) <= 0)
                {
                    _packets.BattleMsg(session, "You do not have enough inventory space to continue this quest.", ChatColor.BrightRed);
                    return;
                }

                if (_inventory.IsValidItem(task.Item))
                {
                    _inventory.Give(session, task.Item, task.Amount);
                    _playerLog.LogInformation("{Name} got {Amount} {Item} from {Npc} in quest '{Quest}', task: {Task}", session.Name, task.Amount,
                        _inventory.ItemName(task.Item), task.Npc > 0 && task.Npc < _content.Npcs.Length ? VbString.Trim(_content.Npcs[task.Npc].Name) : string.Empty, name, actualTask);
                }

                Message(session, questNum, task.Speech, 0);
                EndOrAdvance(session, questNum, actualTask);
                break;
        }

        _persistence.SaveAccount(session);
        SendPlayerData(session);
        SendProgress(session);
    }

    /// <summary>
    /// Slay and kill tasks count for every party member on the killer's map who is on the same task. (VB6 only
    /// compared the task number, so members who never had the quest, or had cancelled it, were counted and could
    /// even "complete" it and get the rewards.)
    /// </summary>
    private void CountForParty(ClientSession killer, int questNum, int actualTask, string what)
    {
        var party = _combat.PartyOf?.Invoke(killer);
        var inParty = party is { Count: > 0 };
        var members = inParty ? party!.Append(killer).Distinct().ToList() : [killer];
        var quest = Quest(questNum);
        foreach (var member in members)
        {
            if (!member.IsPlaying || member.Map != killer.Map || !InProgress(member, questNum)
                || Progress(member, questNum).ActualTask != actualTask)
            {
                continue;
            }

            var progress = Progress(member, questNum);
            progress.CurrentCount++;
            if (inParty)
            {
                SendProgress(member);
            }

            _packets.BattleMsg(member, $"Quest: {VbString.Trim(quest.Name)} - {progress.CurrentCount}/{quest.Tasks[actualTask].Amount}{what}", ChatColor.Yellow);
            if (progress.CurrentCount >= quest.Tasks[actualTask].Amount)
            {
                FinishTask(member, questNum, actualTask);
            }

            if (member != killer)
            {
                _persistence.SaveAccount(member);
            }
        }
    }

    private void GiveItemsToNpc(ClientSession session, int questNum, int actualTask)
    {
        var quest = Quest(questNum);
        var task = quest.Tasks[actualTask];
        var progress = Progress(session, questNum);
        if (!_inventory.IsValidItem(task.Item))
        {
            return;
        }

        var stackable = _inventory.IsStackable(task.Item);
        progress.CurrentCount = 0;
        foreach (var slot in session.Character!.Inventory.Skip(1).Where(s => s.ItemNum == task.Item))
        {
            if (!stackable)
            {
                progress.CurrentCount++;
            }
            else if (slot.Value >= task.Amount)
            {
                progress.CurrentCount = slot.Value;
            }
        }

        if (progress.CurrentCount < task.Amount)
        {
            return;
        }

        if (stackable)
        {
            _inventory.Take(session, task.Item, task.Amount);
        }
        else
        {
            for (var i = 1; i <= task.Amount; i++)
            {
                _inventory.Take(session, task.Item, 1);
            }
        }

        _packets.BattleMsg(session, $"Quest: {VbString.Trim(quest.Name)} - You gave {task.Amount} {_inventory.ItemName(task.Item)}", ChatColor.Yellow);
        Message(session, questNum, task.Speech, 0);
        EndOrAdvance(session, questNum, actualTask);
    }

    /// <summary>A task is done: end the quest, or show the task's speech and move on to the next task.</summary>
    private void FinishTask(ClientSession session, int questNum, int actualTask)
    {
        if (CanEnd(session, questNum))
        {
            EndQuest(session, questNum);
            return;
        }

        Message(session, questNum, Quest(questNum).Tasks[actualTask].Speech, 0);
        Advance(session, questNum, actualTask);
    }

    private void EndOrAdvance(ClientSession session, int questNum, int actualTask)
    {
        if (CanEnd(session, questNum))
        {
            EndQuest(session, questNum);
        }
        else
        {
            Advance(session, questNum, actualTask);
        }
    }

    private static void Advance(ClientSession session, int questNum, int actualTask)
    {
        var progress = Progress(session, questNum);
        progress.CurrentCount = 0;
        progress.ActualTask = actualTask + 1;
    }

    /// <summary>VB6 <c>CanEndQuest</c>: the current task is marked as the quest's end.</summary>
    private bool CanEnd(ClientSession session, int questNum)
    {
        var task = Progress(session, questNum).ActualTask;
        return task is >= 1 and <= GameConstants.MaxQuestTasks && Quest(questNum).Tasks[task].QuestEnd;
    }

    /// <summary>
    /// VB6 <c>EndQuest</c>: experience, removing the quest's items and the rewards. Kept from VB6: a non-stackable
    /// reward is given once whatever its amount, although the space check counts one slot per amount.
    /// </summary>
    public void EndQuest(ClientSession session, int questNum)
    {
        if (session.Character is null || !IsValidQuest(questNum) || Progress(session, questNum).Status == QuestStatus.Completed)
        {
            return;
        }

        var quest = Quest(questNum);
        var name = QuestName(questNum);
        var rewardSlots = 0;
        var takenSlots = 0;
        for (var i = 1; i <= GameConstants.MaxQuestItems; i++)
        {
            var reward = quest.RewardItem[i];
            if (reward.ItemNum > 0)
            {
                rewardSlots += _inventory.IsStackable(reward.ItemNum) ? 1 : reward.Value;
            }

            if (quest.TakeItem[i].ItemNum > 0)
            {
                takenSlots++;
            }
        }

        if (_inventory.FreeSlots(session) + takenSlots < rewardSlots)
        {
            _packets.BattleMsg(session, "The quest hasn't been completed!", ChatColor.BrightRed);
            _packets.BattleMsg(session, "The amount of reward items exceeds your inventory space! Please make space and repeat the last task.", ChatColor.BrightRed);
            return;
        }

        var progress = Progress(session, questNum);
        progress.Status = QuestStatus.Completed;
        progress.ActualTask = 0;
        progress.CurrentCount = 0;
        _progression.GiveExperience(session, (Stat)quest.ExpType, quest.RewardExp);

        for (var i = 1; i <= GameConstants.MaxQuestItems; i++)
        {
            var take = quest.TakeItem[i];
            if (!_inventory.IsValidItem(take.ItemNum) || _inventory.HasItem(session, take.ItemNum) == 0)
            {
                continue;
            }

            if (_inventory.IsStackable(take.ItemNum))
            {
                _inventory.Take(session, take.ItemNum, take.Value);
                _playerLog.LogInformation("{Name} lost {Amount} {Item} by completing quest '{Quest}'", session.Name, take.Value, _inventory.ItemName(take.ItemNum), name);
                continue;
            }

            for (var n = 1; n <= take.Value; n++)
            {
                _inventory.Take(session, take.ItemNum, 1);
                _playerLog.LogInformation("{Name} lost {Item} by completing quest '{Quest}'", session.Name, _inventory.ItemName(take.ItemNum), name);
            }
        }

        _persistence.SaveAccount(session);
        _packets.Stats(session);
        SendPlayerData(session);

        for (var i = 1; i <= GameConstants.MaxQuestItems; i++)
        {
            var reward = quest.RewardItem[i];
            if (!_inventory.IsValidItem(reward.ItemNum))
            {
                continue;
            }

            if (_inventory.IsStackable(reward.ItemNum))
            {
                _inventory.Give(session, reward.ItemNum, reward.Value);
                _playerLog.LogInformation("{Name} was rewarded {Amount} {Item} for completing quest '{Quest}'", session.Name, reward.Value, _inventory.ItemName(reward.ItemNum), name);
            }
            else
            {
                _inventory.Give(session, reward.ItemNum, 1);
                _playerLog.LogInformation("{Name} was rewarded {Item} for completing quest '{Quest}'", session.Name, _inventory.ItemName(reward.ItemNum), name);
            }
        }

        Message(session, questNum, quest.Speech[3], 0);
        _packets.BattleMsg(session, $"{name}: Quest Completed", ChatColor.Green);
        SendQuestComplete(session);
        _persistence.SaveAccount(session);
        _packets.Experience(session);
        _packets.Stats(session);
        SendPlayerData(session);
        SendProgress(session);
    }
}
