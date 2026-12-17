using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Protocol;
using Orake.Common.Text;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.Core.Features;

/// <summary>
/// NPC conversations and the event system (VB6 <c>modEvents</c>: <c>Events_HandleEventData</c>,
/// <c>Events_HandleEventUpdate</c>, <c>HandleEventGraphic</c>, the conversation clicks of <c>Chat_MouseUp</c>), switch and
/// variable names (<c>HandleSwitchesAndVariables</c>) and the threshold flag (<c>HandleThreshold</c>).
/// </summary>
public sealed class EventFeature(GameClient client) : ClientFeature(client)
{
    /// <summary>
    /// A conversation step arrived and the event chat window shows it (VB6 <c>GUIWindow(GUI_EVENTCHAT).visible = True</c>).
    /// Read <see cref="Core.State.EventState.Current"/> for its text and choices.
    /// </summary>
    public event Action<SubEvent>? ConversationUpdated;

    /// <summary>The conversation ended (an <see cref="EventCommand.Quit"/> step); hide the event chat window.</summary>
    public event Action? ConversationClosed;

    /// <summary>An event definition arrived (EventData), with its number.</summary>
    public event Action<int>? EventDataReceived;

    /// <summary>The switch and variable names arrived.</summary>
    public event Action? SwitchesAndVariablesReceived;

    /// <summary>An event's graphic for our character changed (event number, graphic).</summary>
    public event Action<int, byte>? EventGraphicChanged;

    public override void Register()
    {
        Handle(ServerPacket.EventData, HandleEventData);
        Handle(ServerPacket.EventUpdate, HandleEventUpdate);
        Handle(ServerPacket.EventGraphic, HandleEventGraphic);
        Handle(ServerPacket.EventStates, HandleEventStates);
        Handle(ServerPacket.SwitchesAndVariables, HandleSwitchesAndVariables);
        Handle(ServerPacket.Threshold, r => State.Events.Threshold = r.ReadByte());
    }

    // ---- Senders (VB6 modEvents, DevSuite modClientTCP) ----

    /// <summary>VB6 <c>Events_SendChooseEventOption</c>: the conversation step to go to next.</summary>
    public void SendChooseEventOption(int step)
    {
        var p = Packet(ClientPacket.ChooseEventOption, 8);
        p.WriteInt32(step);
        Send(p);
    }

    /// <summary>The [Continue] button of a message step (VB6 <c>Chat_MouseUp</c>, <c>Evt_Message</c>): the next step.</summary>
    public void Continue()
    {
        if (State.Events.Current is { Command: EventCommand.Message })
        {
            SendChooseEventOption(State.Events.CurrentIndex + 1);
        }
    }

    /// <summary>
    /// Picks a menu choice (VB6 <c>Chat_MouseUp</c>, <c>Evt_Menu</c>): option n is text line n + 1 and goes to data value n.
    /// Returns false when the open step isn't a menu or has no such (non-empty) choice.
    /// </summary>
    public bool ChooseMenuOption(int option)
    {
        if (State.Events.Current is not { Command: EventCommand.Menu } menu
            || option < 1 || option + 1 >= menu.Text.Length || option >= menu.Data.Length
            || VbString.TrimToNull(menu.Text[option + 1]).Length == 0)
        {
            return false;
        }

        SendChooseEventOption(menu.Data[option]);
        return true;
    }

    /// <summary>VB6 <c>Events_SendRequestEventData</c>.</summary>
    public void SendRequestEventData(int eventNum)
    {
        var p = Packet(ClientPacket.RequestEventData, 8);
        p.WriteInt32(eventNum);
        Send(p);
    }

    /// <summary>VB6 <c>Events_SendRequestEventsData</c>: every event definition.</summary>
    public void SendRequestEventsData()
    {
        var p = Packet(ClientPacket.RequestEventsData, 8);
        p.WriteByte(1);
        Send(p);
    }

    /// <summary>DevSuite <c>RequestSwitchesAndVariables</c>.</summary>
    public void SendRequestSwitchesAndVariables() => Send(Packet(ClientPacket.RequestSwitchesAndVariables, 4));

    /// <summary>DevSuite <c>SendSwitchesAndVariables</c>: saves <see cref="Core.State.EventState.SwitchNames"/> and <see cref="Core.State.EventState.VariableNames"/> (developers only).</summary>
    public void SendSwitchesAndVariables()
    {
        var p = Packet(ClientPacket.SwitchesAndVariables, 8 * 1024);
        for (var i = 1; i <= MaxEventSwitches; i++)
        {
            p.WriteString(State.Events.SwitchNames[i]);
        }

        for (var i = 1; i <= MaxEventVariables; i++)
        {
            p.WriteString(State.Events.VariableNames[i]);
        }

        Send(p);
    }

    // ---- Handlers ----

    private void HandleEventUpdate(PacketReader r)
    {
        var index = r.ReadInt32();
        var sub = new SubEvent { Type = r.ReadInt32() };
        ReadTextAndData(r, sub);
        if (r.HasFailed)
        {
            Client.Log("EventUpdate was truncated; ignoring it.");
            return;
        }

        var events = State.Events;
        events.CurrentIndex = index;
        if (sub.Command == EventCommand.Quit)
        {
            events.Current = null;
            ConversationClosed?.Invoke();
            return;
        }

        events.Current = sub;
        ConversationUpdated?.Invoke(sub);
    }

    private void HandleEventData(PacketReader r)
    {
        var eventNum = r.ReadInt32();
        if (eventNum < 1 || eventNum > MaxEvents)
        {
            return;
        }

        var e = new EventDefinition
        {
            Name = r.ReadString(),
            CheckSwitch = r.ReadByte(),
            CheckVariable = r.ReadByte(),
            CheckHasItem = r.ReadByte(),
            SwitchIndex = r.ReadInt32(),
            SwitchCompare = r.ReadByte(),
            VariableIndex = r.ReadInt32(),
            VariableCompare = r.ReadByte(),
            VariableCondition = r.ReadInt32(),
            HasItemIndex = r.ReadInt32(),
        };

        var count = ReadCount(r, 12);
        if (count > 0)
        {
            e.SubEvents = new SubEvent[count + 1];
            e.SubEvents[0] = new SubEvent();
            for (var s = 1; s <= count; s++)
            {
                var sub = e.SubEvents[s] = new SubEvent { Type = r.ReadInt32() };
                ReadTextAndData(r, sub);
            }
        }

        e.Trigger = r.ReadByte();
        e.WalkThrough = r.ReadByte();
        e.Animated = r.ReadByte();
        for (var g = 0; g <= 2; g++)
        {
            e.Graphic[g] = r.ReadInt32();
        }

        if (r.HasFailed)
        {
            Client.Log($"Event {eventNum} data was truncated; ignoring it.");
            return;
        }

        State.Events.Definitions[eventNum] = e;
        EventDataReceived?.Invoke(eventNum);
    }

    /// <summary>
    /// Entering the game (not VB6): every event is forgotten, then the character's map keys and event graphics that
    /// aren't 0 are set. The events that exist follow as EventData.
    /// </summary>
    private void HandleEventStates(PacketReader r)
    {
        for (var e = 1; e <= MaxEvents; e++)
        {
            State.Events.Definitions[e] = new EventDefinition();
            State.Events.Graphics[e] = 0;
            State.Items.EventOpen[e] = 0;
        }

        var count = r.ReadInt32();
        for (var i = 0; i < count && !r.HasFailed; i++)
        {
            var e = r.ReadInt16();
            var open = r.ReadByte();
            var graphic = r.ReadByte();
            if (!r.HasFailed && e is >= 1 and <= MaxEvents)
            {
                State.Items.EventOpen[e] = open;
                State.Events.Graphics[e] = graphic;
            }
        }
    }

    /// <summary>VB6 wrote the graphic without checking the event number; out-of-range numbers are ignored here.</summary>
    private void HandleEventGraphic(PacketReader r)
    {
        var graphic = r.ReadByte();
        var eventNum = r.ReadInt32();
        if (r.HasFailed || eventNum < 1 || eventNum > MaxEvents)
        {
            return;
        }

        State.Events.Graphics[eventNum] = graphic;
        EventGraphicChanged?.Invoke(eventNum, graphic);
    }

    /// <summary>
    /// VB6 <c>HandleSwitchesAndVariables</c>. The VB6 handler then also popped up a "Guild Invitation" dialogue with an
    /// empty name (a copy-and-paste leftover); that is not reproduced.
    /// </summary>
    private void HandleSwitchesAndVariables(PacketReader r)
    {
        var events = State.Events;
        for (var i = 1; i <= MaxEventSwitches; i++)
        {
            events.SwitchNames[i] = r.ReadString();
        }

        for (var i = 1; i <= MaxEventVariables; i++)
        {
            events.VariableNames[i] = r.ReadString();
        }

        SwitchesAndVariablesReceived?.Invoke();
    }

    /// <summary>A sub-event's text lines and data values, each a Long count followed by the items (stored 1-based).</summary>
    private static void ReadTextAndData(PacketReader r, SubEvent sub)
    {
        var textCount = ReadCount(r, 4);
        sub.Text = textCount > 0 ? new string[textCount + 1] : [];
        if (textCount > 0)
        {
            sub.Text[0] = string.Empty;
            for (var t = 1; t <= textCount; t++)
            {
                sub.Text[t] = r.ReadString();
            }
        }

        var dataCount = ReadCount(r, 4);
        sub.Data = dataCount > 0 ? new int[dataCount + 1] : [];
        for (var d = 1; d <= dataCount; d++)
        {
            sub.Data[d] = r.ReadInt32();
        }
    }

    /// <summary>A Long count; a negative one or one that can't fit in the rest of the packet reads as 0 (and fails the reader).</summary>
    private static int ReadCount(PacketReader r, int minItemSize)
    {
        var count = r.ReadInt32();
        if (count <= 0)
        {
            return 0;
        }

        if (count > r.Remaining / minItemSize)
        {
            // Read to the end and past it, which sets the failure flag, so the handler drops the packet.
            while (!r.HasFailed)
            {
                r.ReadByte();
            }

            return 0;
        }

        return count;
    }
}
