using Microsoft.Extensions.Logging;
using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Protocol;
using Orake.Common.Storage;
using Orake.GameServer.Content;
using Orake.GameServer.Networking;
using Orake.GameServer.World;

namespace Orake.GameServer.Features;

/// <summary>
/// Event packets (VB6 Events_HandleChooseEventOption, Events_HandleRequestEventData, Events_HandleRequestEventsData,
/// HandleSwitchesAndVariables, HandleRequestSwitchesAndVariables) and the event hooks of the world: event tiles,
/// events in front of an attacking player, and closing a conversation when the player walks away.
/// </summary>
public sealed class EventFeature : IGameFeature
{
    private readonly ClientSessions _sessions;
    private readonly GameContent _content;
    private readonly GamePackets _packets;
    private readonly EventService _events;
    private readonly IEventNameStore _names;
    private readonly ILogger<EventFeature> _logger;

    public EventFeature(
        ClientSessions sessions,
        GameContent content,
        GamePackets packets,
        EventService events,
        IEventNameStore names,
        WorldFeature world,
        CombatFeature combat,
        ILogger<EventFeature> logger)
    {
        _sessions = sessions;
        _content = content;
        _packets = packets;
        _events = events;
        _names = names;
        _logger = logger;

        world.TileHandlers[TileType.Event] = (session, tile, _) => _events.StepOnEventTile(session, tile);
        world.PlayerMoving += session =>
        {
            if (session.CurrentEvent > 0)
            {
                _events.Quit(session);
            }
        };
        combat.TileEvent = _events.CheckEvent;
    }

    public void Register(ClientPacketRouter router)
    {
        router.Register(ClientPacket.ChooseEventOption, HandleChooseEventOption);
        router.Register(ClientPacket.RequestEventData, HandleRequestEventData);
        router.Register(ClientPacket.RequestEventsData, HandleRequestEventsData);
        router.Register(ClientPacket.SwitchesAndVariables, HandleSwitchesAndVariables);
        router.Register(ClientPacket.RequestSwitchesAndVariables, (session, _) => ClientSessions.SendTo(session, _events.SwitchesAndVariablesPacket()));
    }

    private void HandleChooseEventOption(ClientSession session, PacketReader reader)
    {
        var option = reader.ReadInt32();
        if (!reader.HasFailed && session.IsPlaying)
        {
            _events.ChooseOption(session, option);
        }
    }

    private void HandleRequestEventData(ClientSession session, PacketReader reader)
    {
        var eventNum = reader.ReadInt32();
        if (!reader.HasFailed && eventNum >= 1 && eventNum <= GameConstants.MaxEvents && eventNum < _content.Events.Length)
        {
            _packets.EventData(session, eventNum);
        }
    }

    private void HandleRequestEventsData(ClientSession session, PacketReader reader)
    {
        for (var e = 1; e <= GameConstants.MaxEvents && e < _content.Events.Length; e++)
        {
            _packets.EventData(session, e);
        }
    }

    /// <summary>
    /// The event editor saves the switch and variable names. (VB6 accepted this from any client, so any player
    /// could rename them; it now needs developer access like the rest of the event editor.)
    /// </summary>
    private void HandleSwitchesAndVariables(ClientSession session, PacketReader reader)
    {
        if (session.Access < (byte)AccessLevel.Developer)
        {
            return;
        }

        var switches = new string[GameConstants.MaxEventSwitches + 1];
        var variables = new string[GameConstants.MaxEventVariables + 1];
        switches[0] = variables[0] = string.Empty;
        for (var i = 1; i <= GameConstants.MaxEventSwitches; i++)
        {
            switches[i] = reader.ReadString();
        }

        for (var i = 1; i <= GameConstants.MaxEventVariables; i++)
        {
            variables[i] = reader.ReadString();
        }

        if (reader.HasFailed)
        {
            return;
        }

        CopyNames(switches, _content.SwitchNames);
        CopyNames(variables, _content.VariableNames);
        _ = SaveNamesAsync(_content.SwitchNames.ToArray(), _content.VariableNames.ToArray());
        _sessions.SendToAll(_events.SwitchesAndVariablesPacket());
    }

    private static void CopyNames(string[] from, string[] to)
    {
        for (var i = 1; i < from.Length && i < to.Length; i++)
        {
            to[i] = from[i];
        }
    }

    private async Task SaveNamesAsync(string[] switches, string[] variables)
    {
        try
        {
            await _names.SaveSwitchNamesAsync(switches);
            await _names.SaveVariableNamesAsync(variables);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to save the event switch and variable names");
        }
    }
}
