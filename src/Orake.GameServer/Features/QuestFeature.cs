using Orake.Common.Networking;
using Orake.Common.Protocol;
using Orake.GameServer.Networking;
using Orake.GameServer.World;

namespace Orake.GameServer.Features;

/// <summary>Quest packets (VB6 HandlePlayerHandleQuest, HandleQuestLogUpdate, HandleRequestQuests) and "reach" tasks.</summary>
public sealed class QuestFeature : IGameFeature
{
    private const int AcceptQuest = 1, CancelQuest = 2;

    private readonly QuestService _quests;

    public QuestFeature(QuestService quests, WorldFeature world, CraftingFeature crafting)
    {
        _quests = quests;
        crafting.ItemCrafted += (session, item) => _quests.CheckTasks(session, QuestTaskType.Gather, item);

        // VB6 PlayerWarp checked "reach" tasks twice per warp; once is enough.
        world.Warped += (session, map) => _quests.CheckTasks(session, QuestTaskType.Reach, map);
    }

    public void Register(ClientPacketRouter router)
    {
        router.Register(ClientPacket.PlayerHandleQuest, HandlePlayerHandleQuest);
        router.Register(ClientPacket.QuestLogUpdate, (session, _) => _quests.SendProgress(session));
        router.Register(ClientPacket.RequestQuests, (session, _) => _quests.SendDefinitions(session));
    }

    private void HandlePlayerHandleQuest(ClientSession session, PacketReader reader)
    {
        var questNum = reader.ReadInt32();
        var order = reader.ReadInt32();
        if (reader.HasFailed || !session.IsPlaying)
        {
            return;
        }

        switch (order)
        {
            case AcceptQuest:
                _quests.Accept(session, questNum);
                break;
            case CancelQuest:
                _quests.Cancel(session, questNum);
                break;
        }
    }
}
