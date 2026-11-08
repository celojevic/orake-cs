using Microsoft.Extensions.Logging;
using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Protocol;
using Orake.Common.Text;
using Orake.GameServer.Content;
using Orake.GameServer.Networking;

namespace Orake.GameServer.World;

/// <summary>
/// The event engine (VB6 modEvents: InitEvent, DoEventLogic, EventQuit, CheckEvent and the event packets) and talking
/// to friendly NPCs (the quest/event part of VB6 CanPlayerAttackNpc/CanPlayerShootNpc). Comments mark the VB6 bugs
/// that were fixed. Malformed event data (missing values, out-of-range indexes) is ignored where VB6 hit a runtime
/// error.
/// </summary>
public sealed class EventService
{
    /// <summary>
    /// Commands one run may execute without waiting for the player. VB6 jumped with <c>GoTo</c>, so a branch or
    /// "go to" that led back to itself froze the whole server.
    /// </summary>
    public const int MaxStepsPerRun = 1000;

    /// <summary>VB6 <c>EffectType</c>.</summary>
    private const int EffectFadeIn = 1, EffectFadeOut = 2, EffectFlash = 3, EffectFog = 4, EffectWeather = 5, EffectTint = 6;

    private readonly ClientSessions _sessions;
    private readonly GameContent _content;
    private readonly GameWorld _world;
    private readonly GamePackets _packets;
    private readonly Inventory _inventory;
    private readonly Progression _progression;
    private readonly NpcService _npcs;
    private readonly MapItemService _mapItems;
    private readonly Combat _combat;
    private readonly SpellService _spells;
    private readonly QuestService _quests;
    private readonly ILogger<EventService> _logger;
    private readonly ILogger _playerLog;
    private readonly ILogger _eventLog;

    public EventService(
        ClientSessions sessions,
        GameContent content,
        GameWorld world,
        GamePackets packets,
        Inventory inventory,
        Progression progression,
        NpcService npcs,
        MapItemService mapItems,
        Combat combat,
        SpellService spells,
        QuestService quests,
        ILoggerFactory loggers)
    {
        _sessions = sessions;
        _content = content;
        _world = world;
        _packets = packets;
        _inventory = inventory;
        _progression = progression;
        _npcs = npcs;
        _mapItems = mapItems;
        _combat = combat;
        _spells = spells;
        _quests = quests;
        _logger = loggers.CreateLogger<EventService>();
        _playerLog = loggers.CreateLogger("Orake.PlayerLog");
        _eventLog = loggers.CreateLogger("Orake.EventLog");

        combat.TalkToNpc = TalkToNpc;
        combat.NpcTriggerEvent = (killer, eventNum) => InitTriggeredEvent(killer, eventNum);
        combat.ResourceDepleted = RollResourceEvents;
    }

    /// <summary>Custom scripts run by events (VB6 <c>CustomScript</c>; set by the service that owns them).</summary>
    public Action<ClientSession, int>? CustomScript { get; set; }

    /// <summary>
    /// Opens the auction house for the "open market" command (VB6 <c>SendOpenAuction Index, 1</c>; set by the market
    /// service). Without it an empty auction list is sent.
    /// </summary>
    public Action<ClientSession>? OpenAuction { get; set; }

    private bool IsValidEvent(int eventNum) => eventNum >= 1 && eventNum <= GameConstants.MaxEvents && eventNum < _content.Events.Length;

    // ---------------------------------------------------------------------------------------------
    // Starting events
    // ---------------------------------------------------------------------------------------------

    /// <summary>VB6 <c>InitEvent</c>: starts an event if its switch, variable and item conditions hold.</summary>
    public void InitEvent(ClientSession session, int eventNum)
    {
        if (session.Character is not { } c || session.CurrentEvent > 0 || !IsValidEvent(eventNum))
        {
            return;
        }

        var e = _content.Events[eventNum];
        if (e.CheckVariable > 0 && !Compare(Variable(c, e.VariableIndex), e.VariableCondition, e.VariableCompare))
        {
            return;
        }

        if (e.CheckSwitch > 0 && Switch(c, e.SwitchIndex) != e.SwitchCompare)
        {
            return;
        }

        if (e.CheckHasItem > 0 && _inventory.HasItem(session, e.HasItemIndex) == 0)
        {
            return;
        }

        session.CurrentEvent = eventNum;
        Run(session, 1);
    }

    /// <summary>Events started by something the player did (NPC kills, resources, tiles in front): trigger type above 0.</summary>
    private void InitTriggeredEvent(ClientSession session, int eventNum)
    {
        if (IsValidEvent(eventNum) && _content.Events[eventNum].Trigger > 0)
        {
            InitEvent(session, eventNum);
        }
    }

    /// <summary>VB6 <c>CheckEvent</c>: an event on the tile in front of an attacking player.</summary>
    public void CheckEvent(ClientSession session, int x, int y)
    {
        var c = session.Character;
        if (c is null || c.Map is <= 0 or > GameConstants.MaxMaps)
        {
            return;
        }

        var map = _content.Maps[c.Map];
        if (x < 0 || y < 0 || x > map.MaxX || y > map.MaxY)
        {
            return;
        }

        var tile = map.Tiles[x, y];
        if (tile.Type == (byte)TileType.Event && tile.Data1 > 0)
        {
            InitTriggeredEvent(session, tile.Data1);
        }
    }

    /// <summary>Walking onto an event tile starts it if its trigger type is 0 (VB6 PlayerMove).</summary>
    public bool StepOnEventTile(ClientSession session, MapTile tile)
    {
        if (tile.Data1 > 0 && IsValidEvent(tile.Data1) && _content.Events[tile.Data1].Trigger == 0)
        {
            InitEvent(session, tile.Data1);
        }

        return true;
    }

    /// <summary>VB6 CheckResource: when a node is emptied, the first of its five events whose chance hits.</summary>
    private void RollResourceEvents(ClientSession session, int resourceNum)
    {
        if (resourceNum < 1 || resourceNum >= _content.Resources.Length)
        {
            return;
        }

        var resource = _content.Resources[resourceNum];
        for (var i = 1; i <= ResourceDefinition.MaxRewards; i++)
        {
            if (resource.MapWarpNum[i] > 0 && resource.MapWarpChance[i] >= VbRandom.RandomRounded(1, 255))
            {
                InitTriggeredEvent(session, resource.MapWarpNum[i]);
                return;
            }
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Friendly NPCs
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// Talking to a friendly NPC, shopkeeper or (with a ranged weapon) deathmatch trainer: quest tasks, the NPC's
    /// event (the NPC turns to the player and waits), or its quest; otherwise its chat bubble.
    /// </summary>
    public void TalkToNpc(ClientSession session, int map, int slot)
    {
        var c = session.Character;
        var npc = _npcs.On(map)[slot];
        if (c is null || !npc.IsAlive)
        {
            return;
        }

        var npcNum = npc.Num;
        var definition = _content.Npcs[npcNum];
        _quests.CheckTasks(session, QuestTaskType.Talk, npcNum);
        _quests.CheckTasks(session, QuestTaskType.Give, npcNum);
        _quests.CheckTasks(session, QuestTaskType.Get, npcNum);

        if (definition.Event > 0)
        {
            npc.InChatWith = session.Slot;
            npc.LastDir = npc.Dir;
            var facing = c.Y == npc.Y - 1 ? Direction.Up
                : c.Y == npc.Y + 1 ? Direction.Down
                : c.X == npc.X - 1 ? Direction.Left
                : c.X == npc.X + 1 ? Direction.Right
                : (Direction)npc.Dir;
            _npcs.Turn(map, slot, facing);

            session.InChatWith = npcNum;
            session.ChatMap = map;
            session.ChatMapNpc = slot;
            InitEvent(session, definition.Event);

            // VB6 left the NPC frozen when the event's conditions failed (or the player was in another event):
            // it waited for a conversation that never started.
            if (session.CurrentEvent <= 0)
            {
                session.InChatWith = 0;
            }

            return;
        }

        // VB6 checked the status of quest number 1 (the NPC's "gives a quest" flag) instead of the NPC's quest.
        if (definition.Quest == 1 && _quests.IsValidQuest(definition.QuestNum) && _quests.OfferQuest(session, definition.QuestNum, null))
        {
            return;
        }

        if (VbString.TrimToNull(definition.AttackSay).Length > 0)
        {
            _packets.ChatBubble(map, slot, TargetType.Npc, VbString.Trim(definition.AttackSay), ChatColor.White);
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Running events (VB6 DoEventLogic)
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// The player picked an option (VB6 <c>HandleChooseEventOption</c>). VB6 ran whatever sub-event the client
    /// named, so a modified client could jump past a condition straight to a reward; only the next step after a
    /// message, or one of the shown menu's targets, is accepted now.
    /// </summary>
    public void ChooseOption(ClientSession session, int option)
    {
        if (session.Character is null)
        {
            return;
        }

        if (session.CurrentEvent <= 0 || !IsValidEvent(session.CurrentEvent))
        {
            Quit(session);
            return;
        }

        var subEvents = _content.Events[session.CurrentEvent].SubEvents;
        if (session.EventStep < 1 || session.EventStep >= subEvents.Length)
        {
            return;
        }

        var shown = subEvents[session.EventStep];
        var allowed = shown.Command switch
        {
            EventCommand.Message => option == session.EventStep + 1,
            EventCommand.Menu => shown.Data.Skip(1).Contains(option),
            _ => false,
        };

        if (allowed)
        {
            Run(session, option);
        }
    }

    private enum Flow
    {
        Next,
        Jump,
        Stop,
    }

    private void Run(ClientSession session, int option)
    {
        for (var steps = 1; ; steps++)
        {
            if (session.Character is null)
            {
                return;
            }

            if (!IsValidEvent(session.CurrentEvent) || !_content.Events[session.CurrentEvent].HasSubEvents)
            {
                Quit(session);
                return;
            }

            var e = _content.Events[session.CurrentEvent];
            if (option <= 0 || option >= e.SubEvents.Length)
            {
                Quit(session);
                return;
            }

            if (steps > MaxStepsPerRun)
            {
                _logger.LogWarning("Event #{Event} ({Name}) ran {Steps} commands without stopping (a loop?); ended it for {Player}",
                    session.CurrentEvent, VbString.Trim(e.Name), MaxStepsPerRun, session.Name);
                Quit(session);
                return;
            }

            var sub = e.SubEvents[option];
            var flow = Execute(session, sub, out var target);
            if (flow == Flow.Stop)
            {
                return;
            }

            if (flow == Flow.Jump)
            {
                option = target;
                continue;
            }

            if (session.CurrentEvent <= 0)
            {
                return;
            }

            if (sub.Command is EventCommand.Message or EventCommand.Menu or EventCommand.GiveQuest)
            {
                SendUpdate(session, sub, option);
                session.EventStep = option;
                var c = session.Character;
                _eventLog.LogInformation("{Name} (login: {Login}) interacted with event #{Event}: {EventName}, in map #{Map}: {MapName}",
                    session.Name, session.Login, session.CurrentEvent, VbString.Trim(e.Name), c.Map, VbString.Trim(_content.Maps[c.Map].Name));
                return;
            }

            option++;
        }
    }

    private static int D(SubEvent sub, int index) => index < sub.Data.Length ? sub.Data[index] : 0;

    private static string Text(SubEvent sub) => sub.Text.Length > 1 ? VbString.Trim(sub.Text[1]) : string.Empty;

    private Flow Execute(ClientSession session, SubEvent sub, out int target)
    {
        target = 0;
        var c = session.Character!;
        var mapNum = c.Map;
        switch (sub.Command)
        {
            case EventCommand.Quit:
                Quit(session);
                return Flow.Stop;

            case EventCommand.OpenShop:
                var shop = ClientSessions.Packet(ServerPacket.OpenShop, 8);
                shop.WriteInt32(D(sub, 1));
                ClientSessions.SendTo(session, shop);
                session.InShop = D(sub, 1);
                Quit(session);
                return Flow.Stop;

            case EventCommand.MapRespawn:
                MapRespawn(D(sub, 1));
                break;

            case EventCommand.OpenBank:
            case EventCommand.OpenBankMember:
                OpenBank(session);
                Quit(session);
                return Flow.Stop;

            case EventCommand.GiveItem:
                GiveItem(session, sub);
                break;

            case EventCommand.ChangeLevel:
                ChangeLevel(session, sub);
                break;

            case EventCommand.PlayAnimation:
                var map = _content.Maps[mapNum];
                var x = D(sub, 2) < 0 ? c.X : D(sub, 2);
                var y = D(sub, 3) < 0 ? c.Y : D(sub, 3);
                if (x <= map.MaxX && y <= map.MaxY)
                {
                    _packets.Animation(mapNum, D(sub, 1), x, y);
                }

                break;

            case EventCommand.Warp:
                Warp(session, D(sub, 1), D(sub, 2), D(sub, 3));
                break;

            case EventCommand.GoTo:
                target = D(sub, 1);
                return Flow.Jump;

            case EventCommand.Switch:
                if (D(sub, 1) is >= 0 and <= GameConstants.MaxEventSwitches && D(sub, 2) is >= 0 and <= byte.MaxValue)
                {
                    c.Switches[D(sub, 1)] = (byte)D(sub, 2);
                }

                break;

            case EventCommand.Variable:
                ChangeVariable(c, sub);
                break;

            case EventCommand.AddText:
                var color = (ChatColor)D(sub, 1);
                switch (D(sub, 2))
                {
                    case 0:
                        _packets.PlayerMsg(session, Text(sub), color);
                        break;
                    case 1:
                        _packets.MapMsg(mapNum, Text(sub), color);
                        break;
                    case 2:
                        _packets.GlobalMsg(Text(sub), color);
                        break;
                }

                break;

            case EventCommand.ChatBubble:
                if (D(sub, 1) == 0)
                {
                    _packets.ChatBubble(mapNum, session.Slot, TargetType.Player, Text(sub), ChatColor.White);
                }
                else if (D(sub, 1) == 1)
                {
                    _packets.ChatBubble(mapNum, D(sub, 2), TargetType.Npc, Text(sub), ChatColor.White);
                }

                break;

            case EventCommand.OpenMarket:
                if (OpenAuction is { } openAuction)
                {
                    openAuction(session);
                }
                else
                {
                    SendEmptyAuction(session);
                }

                OpenBank(session);
                Quit(session);
                return Flow.Stop;

            case EventCommand.Branch:
                target = BranchHolds(session, sub) ? D(sub, 3) : D(sub, 4);
                return Flow.Jump;

            case EventCommand.ChangeSkill:
                ChangeSkill(session, D(sub, 1), D(sub, 2) == 0);
                break;

            case EventCommand.ChangeSprite:
                c.Sprite = D(sub, 1);
                SendPlayerData(session);
                break;

            case EventCommand.ChangePK:
                c.PK = (byte)D(sub, 1);
                SendPlayerData(session);
                break;

            case EventCommand.SpawnNpc:
                if (D(sub, 1) > 0)
                {
                    _npcs.Spawn(D(sub, 1), mapNum, autoSpawn: true);
                }

                break;

            case EventCommand.ChangeClass:
                c.Class = D(sub, 1);
                SendPlayerData(session);
                break;

            case EventCommand.ChangeSex:
                c.Sex = (byte)D(sub, 1);
                SendPlayerData(session);
                break;

            case EventCommand.ChangeExp:
                ChangeExp(session, sub);
                break;

            case EventCommand.SpecialEffect:
                SpecialEffect(session, sub);
                break;

            case EventCommand.PlaySound:
                SendText(session, ServerPacket.PlaySound, Text(sub));
                break;

            case EventCommand.PlayBgm:
                SendText(session, ServerPacket.PlayBGM, Text(sub));
                break;

            case EventCommand.StopSound:
                ClientSessions.SendTo(session, ClientSessions.Packet(ServerPacket.StopSound, 4));
                break;

            case EventCommand.FadeoutBgm:
                ClientSessions.SendTo(session, ClientSessions.Packet(ServerPacket.FadeoutBGM, 4));
                break;

            case EventCommand.SetAccess:
                // Disabled in VB6.
                break;

            case EventCommand.CustomScript:
                CustomScript?.Invoke(session, D(sub, 1));
                break;

            case EventCommand.OpenEvent:
                OpenEvent(session, D(sub, 1), D(sub, 2), open: D(sub, 3) == 0, scope: D(sub, 4));
                break;

            case EventCommand.GiveQuest:
                Quit(session);
                var questNum = D(sub, 1);
                if (_quests.IsValidQuest(questNum))
                {
                    _quests.OfferQuest(session, questNum, "You have already completed this quest!");
                }

                return Flow.Stop;

            case EventCommand.Checkpoint:
                c.BootMap = c.Map;
                c.BootX = c.X;
                c.BootY = c.Y;
                break;

            case EventCommand.ChangeGraphic:
                ChangeGraphic(session, D(sub, 1), D(sub, 2), D(sub, 3), D(sub, 4));
                break;

            case EventCommand.PlayVideo:
                SendText(session, ServerPacket.PlayVideo, Text(sub));
                break;

            case EventCommand.ChangeVitals:
                ChangeVital(session, sub);
                break;
        }

        return Flow.Next;
    }

    /// <summary>VB6 <c>EventQuit</c>: ends the event and frees the NPC the player was talking to.</summary>
    public void Quit(ClientSession session)
    {
        session.CurrentEvent = 0;
        session.EventStep = 0;
        if (session.InChatWith > 0)
        {
            // The NPC logic turns the NPC back once it sees the conversation is over.
            session.InChatWith = 0;
            session.ChatMap = 0;
            session.ChatMapNpc = 0;
        }

        var p = ClientSessions.Packet(ServerPacket.EventUpdate, 20);
        p.WriteInt32(1);
        p.WriteInt32((int)EventCommand.Quit);
        p.WriteInt32(0);
        p.WriteInt32(0);
        ClientSessions.SendTo(session, p);
    }

    /// <summary>VB6 <c>Events_SendEventUpdate</c>: the sub-event to show.</summary>
    private static void SendUpdate(ClientSession session, SubEvent sub, int index)
    {
        var p = ClientSessions.Packet(ServerPacket.EventUpdate, 64 + (sub.Text.Length * EventDefinition.TextLength) + (sub.Data.Length * 4));
        p.WriteInt32(index);
        p.WriteInt32(sub.Type);
        var textCount = Math.Max(sub.Text.Length - 1, 0);
        p.WriteInt32(textCount);
        for (var t = 1; t <= textCount; t++)
        {
            p.WriteString(sub.Text[t]);
        }

        var dataCount = Math.Max(sub.Data.Length - 1, 0);
        p.WriteInt32(dataCount);
        for (var d = 1; d <= dataCount; d++)
        {
            p.WriteInt32(sub.Data[d]);
        }

        ClientSessions.SendTo(session, p);
    }

    // ---------------------------------------------------------------------------------------------
    // Commands
    // ---------------------------------------------------------------------------------------------

    /// <summary>VB6 <c>CheckComparisonOperator</c>: 0 >=, 1 &lt;=, 2 >, 3 &lt;, 4 =, 5 &lt;&gt;.</summary>
    public static bool Compare(int left, int right, int op) => op switch
    {
        0 => left >= right,
        1 => left <= right,
        2 => left > right,
        3 => left < right,
        4 => left == right,
        5 => left != right,
        _ => false,
    };

    private static int Variable(Character c, int index) => index is >= 0 and <= GameConstants.MaxEventVariables ? c.Variables[index] : 0;

    private static int Switch(Character c, int index) => index is >= 0 and <= GameConstants.MaxEventSwitches ? c.Switches[index] : 0;

    /// <summary>Branch conditions: 0 variable, 1 switch, 2 has item, 3 class, 4 knows spell, 5 total level.</summary>
    private bool BranchHolds(ClientSession session, SubEvent sub)
    {
        var c = session.Character!;
        return D(sub, 1) switch
        {
            0 => Compare(Variable(c, D(sub, 6)), D(sub, 2), D(sub, 5)),
            1 => Switch(c, D(sub, 5)) == D(sub, 2),
            2 => _inventory.HasItem(session, D(sub, 2)) > 0,
            3 => c.Class == D(sub, 2),
            4 => c.Spells.Skip(1).Contains(D(sub, 2)),
            5 => Compare(PlayerStats.TotalLevel(session), D(sub, 2), D(sub, 5)),
            // VB6 fell through to the next command for unknown branch types.
            _ => false,
        };
    }

    private static void ChangeVariable(Character c, SubEvent sub)
    {
        var index = D(sub, 1);
        if (index is < 0 or > GameConstants.MaxEventVariables)
        {
            return;
        }

        long value = D(sub, 2) switch
        {
            0 => D(sub, 3),
            1 => (long)c.Variables[index] + D(sub, 3),
            2 => (long)c.Variables[index] - D(sub, 3),
            3 => VbRandom.RandomRounded(D(sub, 3), D(sub, 4)),
            _ => c.Variables[index],
        };
        c.Variables[index] = (int)Math.Clamp(value, int.MinValue, int.MaxValue);
    }

    /// <summary>Data: item, amount, mode (0 take, 1 set the amount, 2 give).</summary>
    private void GiveItem(ClientSession session, SubEvent sub)
    {
        var itemNum = D(sub, 1);
        var amount = D(sub, 2);
        var eventNum = session.CurrentEvent;
        var eventName = VbString.Trim(_content.Events[eventNum].Name);
        if (_inventory.IsValidItem(itemNum))
        {
            switch (D(sub, 3))
            {
                case 0:
                    _inventory.TakeMany(session, itemNum, amount);
                    _playerLog.LogInformation("{Name} lost {Amount} {Item} to event #{Event}: {EventName}, in {Map}", session.Name, amount, _inventory.ItemName(itemNum), eventNum, eventName, session.Map);
                    break;
                case 1:
                    var before = _inventory.HasItem(session, itemNum);
                    SetItems(session, itemNum, amount);
                    _playerLog.LogInformation("{Name} changed amount of {Item} from {Before} to {Amount} by event #{Event}: {EventName}, in {Map}", session.Name, _inventory.ItemName(itemNum), before, amount, eventNum, eventName, session.Map);
                    break;
                case 2:
                    _inventory.GiveMany(session, itemNum, amount);
                    _playerLog.LogInformation("{Name} got {Amount} {Item} from event #{Event}: {EventName}, in {Map}", session.Name, amount, _inventory.ItemName(itemNum), eventNum, eventName, session.Map);
                    break;
            }
        }

        _packets.Inventory(session);
        _quests.CheckTasks(session, QuestTaskType.Gather, itemNum);
    }

    /// <summary>VB6 <c>SetPlayerItems</c>: sets a stack's amount, or adds that many items to empty slots.</summary>
    private void SetItems(ClientSession session, int itemNum, int count)
    {
        var inv = session.Character!.Inventory;
        var stackable = _inventory.IsStackable(itemNum);
        if (stackable)
        {
            for (var i = 1; i <= GameConstants.MaxPlayerInventory; i++)
            {
                if (inv[i].ItemNum == itemNum)
                {
                    inv[i].Value = count;
                    _packets.InventoryUpdate(session, i);
                    return;
                }
            }
        }

        var given = 0;
        for (var i = 1; i <= GameConstants.MaxPlayerInventory && given < count; i++)
        {
            if (inv[i].ItemNum != 0)
            {
                continue;
            }

            inv[i].ItemNum = itemNum;
            given++;
            if (stackable)
            {
                inv[i].Value = count;
                given = count;
            }

            _packets.InventoryUpdate(session, i);
        }
    }

    /// <summary>Data: amount, stat, mode (0 set, 1 add, 2 subtract). VB6 SetPlayerLevel refuses levels over the cap.</summary>
    private void ChangeLevel(ClientSession session, SubEvent sub)
    {
        var c = session.Character!;
        var stat = D(sub, 2);
        if (stat is < 1 or > GameConstants.StatCount)
        {
            return;
        }

        var level = D(sub, 3) switch
        {
            0 => D(sub, 1),
            1 => c.Stats[stat] + D(sub, 1),
            2 => c.Stats[stat] - D(sub, 1),
            _ => c.Stats[stat],
        };

        if (level <= Progression.MaxLevel((Stat)stat))
        {
            c.Stats[stat] = level;
        }

        PlayerStats.SetNextLevel(c, (Stat)stat);
        _progression.CheckLevelUp(session, (Stat)stat);
        SendPlayerData(session);
    }

    private void ChangeExp(ClientSession session, SubEvent sub)
    {
        var c = session.Character!;
        var stat = D(sub, 2);
        if (stat is < 1 or > GameConstants.StatCount)
        {
            return;
        }

        c.StatExp[stat] = D(sub, 3) switch
        {
            0 => D(sub, 1),
            1 => c.StatExp[stat] + D(sub, 1),
            2 => c.StatExp[stat] - D(sub, 1),
            _ => c.StatExp[stat],
        };
        _progression.CheckLevelUp(session, (Stat)stat);
        _packets.Experience(session);
    }

    private void ChangeVital(ClientSession session, SubEvent sub)
    {
        var c = session.Character!;
        var vital = D(sub, 2);
        if (vital is < 1 or > GameConstants.VitalCount)
        {
            return;
        }

        var value = D(sub, 3) switch
        {
            0 => D(sub, 1),
            1 => c.Vitals[vital] + D(sub, 1),
            2 => c.Vitals[vital] - D(sub, 1),
            _ => c.Vitals[vital],
        };
        _progression.SetVital(session, (Vital)vital, value);
        if (c.Vitals[(int)Vital.Hp] <= 0)
        {
            _combat.KillPlayer(session, null, TargetType.None);
        }

        _packets.Vital(session, (Vital)vital);
    }

    /// <summary>Learn (if there is a free slot and it isn't known yet) or forget a spell.</summary>
    private void ChangeSkill(ClientSession session, int spellNum, bool learn)
    {
        var spells = session.Character!.Spells;
        var known = spells.Skip(1).Contains(spellNum);
        if (learn)
        {
            var free = Array.IndexOf(spells, 0, 1);
            if (free > 0 && !known)
            {
                spells[free] = spellNum;
            }
        }
        else if (known)
        {
            for (var i = 1; i <= GameConstants.MaxPlayerSpells; i++)
            {
                if (spells[i] == spellNum)
                {
                    spells[i] = 0;
                }
            }
        }

        _packets.PlayerSpells(session);
    }

    private void Warp(ClientSession session, int map, int x, int y)
    {
        if (map is < 1 or > GameConstants.MaxMaps || map >= _content.Maps.Length)
        {
            return;
        }

        var target = _content.Maps[map];
        if (x < 0 || y < 0 || x > target.MaxX || y > target.MaxY)
        {
            return;
        }

        if (_spells.DeathmatchBlocksWarp?.Invoke(session) == true)
        {
            _packets.PlayerMsg(session, "You cannot use portals while in a match.", ChatColor.Red);
            return;
        }

        _combat.Warp(session, map, x, y);
    }

    /// <summary>VB6 <c>MapRespawn</c>: the map's items, NPCs and resources start over.</summary>
    private void MapRespawn(int map)
    {
        if (map is < 1 or > GameConstants.MaxMaps || map >= _content.Maps.Length)
        {
            return;
        }

        _mapItems.RespawnMap(map);
        for (var slot = 1; slot <= GameConstants.MaxMapNpcs; slot++)
        {
            _npcs.Spawn(slot, map);
        }

        _world.RebuildMap(map);
        _logger.LogInformation("System has respawned map #{Map}", map);
    }

    /// <summary>
    /// Opens or closes the event on a tile for the player, telling the player, the map or everyone (scope 0-2).
    /// Kept from VB6: only the triggering player's door state changes, even when others are told it opened.
    /// </summary>
    private void OpenEvent(ClientSession session, int x, int y, bool open, int scope)
    {
        var c = session.Character!;
        var map = _content.Maps[c.Map];
        if (x < 0 || y < 0 || x > map.MaxX || y > map.MaxY)
        {
            return;
        }

        var tile = map.Tiles[x, y];
        if (tile.Type != (byte)TileType.Event || tile.Data1 is < 1 or > GameConstants.MaxEvents)
        {
            return;
        }

        var eventNum = tile.Data1;
        byte value = open ? (byte)1 : (byte)0;
        if (c.EventOpen[eventNum] == value)
        {
            return;
        }

        c.EventOpen[eventNum] = value;
        var targets = scope switch
        {
            0 => [session],
            1 => _sessions.PlayingOnMap(c.Map).ToList(),
            2 => _sessions.Playing.ToList(),
            _ => [],
        };

        foreach (var to in targets)
        {
            _packets.MapKey(to, value, eventNum);
        }
    }

    /// <summary>
    /// Changes the graphic of the event on a tile for the player, the map or everyone (scope 0-2). VB6 wrote the
    /// other players' graphic into the character slot the triggering player was using, and for "everyone" looked
    /// the event up on each player's own map (a random tile there). Kept: tiles in row or column 0 can't be used.
    /// </summary>
    private void ChangeGraphic(ClientSession session, int x, int y, int graphic, int scope)
    {
        var c = session.Character!;
        var map = _content.Maps[c.Map];
        if (x <= 0 || y <= 0 || x > map.MaxX || y > map.MaxY)
        {
            return;
        }

        var tile = map.Tiles[x, y];
        if (tile.Type != (byte)TileType.Event || tile.Data1 is < 1 or > GameConstants.MaxEvents)
        {
            return;
        }

        var targets = scope switch
        {
            0 => [session],
            1 => _sessions.PlayingOnMap(c.Map).ToList(),
            2 => _sessions.Playing.ToList(),
            _ => [],
        };

        foreach (var to in targets)
        {
            to.Character!.EventGraphic[tile.Data1] = (byte)graphic;
            _packets.EventGraphic(to, (byte)graphic, tile.Data1);
        }
    }

    private static void SpecialEffect(ClientSession session, SubEvent sub)
    {
        var p = ClientSessions.Packet(ServerPacket.SpecialEffect, 24);
        switch (D(sub, 1))
        {
            case 0:
                p.WriteInt32(EffectFadeOut);
                break;
            case 1:
                p.WriteInt32(EffectFadeIn);
                break;
            case 2:
                p.WriteInt32(EffectFlash);
                break;
            case 3:
                p.WriteInt32(EffectFog);
                p.WriteInt32(D(sub, 2));
                p.WriteInt32(D(sub, 3));
                p.WriteInt32(D(sub, 4));
                break;
            case 4:
                p.WriteInt32(EffectWeather);
                p.WriteInt32(D(sub, 2));
                p.WriteInt32(D(sub, 3));
                break;
            case 5:
                p.WriteInt32(EffectTint);
                p.WriteInt32(D(sub, 2));
                p.WriteInt32(D(sub, 3));
                p.WriteInt32(D(sub, 4));
                p.WriteInt32(D(sub, 5));
                break;
            default:
                return;
        }

        ClientSessions.SendTo(session, p);
    }

    private static void SendText(ClientSession session, ServerPacket id, string text)
    {
        var p = ClientSessions.Packet(id, text.Length + 8);
        p.WriteString(text);
        ClientSessions.SendTo(session, p);
    }

    private void SendPlayerData(ClientSession session) => _sessions.SendToMap(session.Map, _packets.PlayerData(session));

    /// <summary>
    /// The bank opened by an event (VB6 <c>BankUsed = 1</c>, <c>SendBank</c>, <c>InBank = True</c>): always the first
    /// tab, also for the "member bank" command.
    /// </summary>
    private static void OpenBank(ClientSession session)
    {
        session.BankUsed = 1;
        var bank = session.Banks.Tabs[1];
        var p = ClientSessions.Packet(ServerPacket.Bank, 8 * 1024);
        p.WriteByte((byte)session.BankUsed);
        for (var i = 1; i <= GameConstants.MaxBank; i++)
        {
            var rand = bank.RandomItems[i];
            p.WriteInt32(bank.Items[i].ItemNum);
            p.WriteInt32(bank.Items[i].Value);
            p.WriteString(rand.Prefix);
            p.WriteString(rand.Suffix);
            p.WriteInt32(rand.Rarity);
            for (var s = 1; s <= GameConstants.StatCount; s++)
            {
                p.WriteInt32(rand.Stats[s]);
            }

            p.WriteInt32(rand.Damage);
            p.WriteInt32(rand.Speed);
        }

        ClientSessions.SendTo(session, p);
        session.InBank = true;
    }

    /// <summary>VB6 <c>SendOpenAuction Index, 1</c> with no auctions loaded.</summary>
    private static void SendEmptyAuction(ClientSession session)
    {
        var empty = new Auction();
        var p = ClientSessions.Packet(ServerPacket.OpenAuction, 8 * 1024);
        for (var i = 1; i <= GameConstants.MaxAuctions; i++)
        {
            p.WriteString(empty.Owner);
            p.WriteInt32(empty.Item);
            p.WriteInt32(empty.Price);
            p.WriteInt32(empty.EndDate);
            p.WriteInt32(empty.Amount);
            p.WriteString(empty.ItemRand.Prefix);
            p.WriteString(empty.ItemRand.Suffix);
            p.WriteInt32(empty.ItemRand.Rarity);
            for (var s = 1; s <= GameConstants.StatCount; s++)
            {
                p.WriteInt32(empty.ItemRand.Stats[s]);
            }

            p.WriteInt32(empty.ItemRand.Damage);
            p.WriteInt32(empty.ItemRand.Speed);
        }

        p.WriteByte(1);
        ClientSessions.SendTo(session, p);
    }

    // ---------------------------------------------------------------------------------------------
    // Switch and variable names (edited in the event editor)
    // ---------------------------------------------------------------------------------------------

    /// <summary>VB6 <c>SendSwitchesAndVariables</c>.</summary>
    public PacketWriter SwitchesAndVariablesPacket()
    {
        var p = ClientSessions.Packet(ServerPacket.SwitchesAndVariables, 16 * 1024);
        for (var i = 1; i <= GameConstants.MaxEventSwitches; i++)
        {
            p.WriteString(i < _content.SwitchNames.Length ? _content.SwitchNames[i] : string.Empty);
        }

        for (var i = 1; i <= GameConstants.MaxEventVariables; i++)
        {
            p.WriteString(i < _content.VariableNames.Length ? _content.VariableNames[i] : string.Empty);
        }

        return p;
    }
}
