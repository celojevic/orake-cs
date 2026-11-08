using Microsoft.Extensions.Logging;
using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Protocol;
using Orake.Common.Storage;
using Orake.GameServer.Networking;
using Orake.GameServer.World;

namespace Orake.GameServer.Features;

/// <summary>
/// VB6 <c>modCustomScripts.CustomScript</c> (run by the event "custom script" command) and <c>HandleCode</c>
/// (redeem codes, checked by the main server).
/// </summary>
public sealed class CustomScriptFeature : IGameFeature
{
    private const int BlessingSeconds = 3600;

    private readonly ClientSessions _sessions;
    private readonly GameWorld _world;
    private readonly GamePackets _packets;
    private readonly WorldFeature _worldFeature;
    private readonly MainServerLink _mainServer;
    private readonly ISavedPositionStore _positions;
    private readonly ILogger<CustomScriptFeature> _logger;

    public CustomScriptFeature(
        ClientSessions sessions,
        GameWorld world,
        GamePackets packets,
        WorldFeature worldFeature,
        MainServerLink mainServer,
        ISavedPositionStore positions,
        EventService events,
        ILogger<CustomScriptFeature> logger)
    {
        _sessions = sessions;
        _world = world;
        _packets = packets;
        _worldFeature = worldFeature;
        _mainServer = mainServer;
        _positions = positions;
        _logger = logger;
        events.CustomScript = Run;
    }

    public void Register(ClientPacketRouter router)
    {
        router.Register(ClientPacket.SendCode, (session, reader) =>
        {
            var code = reader.ReadString();
            if (!reader.HasFailed && session.IsLoggedIn)
            {
                _mainServer.SendRedeemCode(session.Slot, code);
            }
        });
    }

    public void Run(ClientSession session, int script)
    {
        if (session.Character is not { } c)
        {
            return;
        }

        switch (script)
        {
            case 1: // 30% world blessing for killing a global boss
                _world.WorldBless = true;
                _world.Bless1Seconds += BlessingSeconds;
                _packets.WorldBless();
                break;

            case 2: // 50% world blessing for killing a global boss
                _world.WorldBless2 = true;
                _world.Bless2Seconds += BlessingSeconds;
                _packets.WorldBless();
                break;

            case 3: // remember where the player was before a random event
                _ = SavePositionAsync(session, c.Map, c.X, c.Y);
                break;

            case 4: // send them back afterwards
                _ = ReturnAsync(session);
                break;

            default:
                _packets.BattleMsg(session, $"You just activated custom script {script}. This script is not yet programmed.", ChatColor.BrightRed);
                break;
        }
    }

    private async Task SavePositionAsync(ClientSession session, int map, int x, int y)
    {
        try
        {
            await _positions.SaveAsync(session.Name, map, x, y);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to save {Name}'s position", session.Name);
        }
    }

    private async Task ReturnAsync(ClientSession session)
    {
        var name = session.Name;
        (int Map, int X, int Y)? saved = null;
        try
        {
            saved = await _positions.TakeAsync(name);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to read {Name}'s saved position", name);
        }

        if (_sessions.IsCurrent(session) && session.IsPlaying)
        {
            // VB6 fell back to Aracia when there was no saved position.
            var (map, x, y) = saved ?? (3, 24, 20);
            _worldFeature.Warp(session, map, x, y);
        }
    }
}
