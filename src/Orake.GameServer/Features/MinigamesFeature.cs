using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Protocol;
using Orake.GameServer.Networking;
using Orake.GameServer.World;

namespace Orake.GameServer.Features;

/// <summary>
/// Deathmatch and capture the flag packets and tiles (VB6 HandleTeamChoice, HandleCancelDM, HandleLaunchCTF and the
/// CTF tiles of PlayerMove). Also brings up the Poison Wars and instanced map services, which hook into the world.
/// </summary>
public sealed class MinigamesFeature : IGameFeature
{
    private readonly DeathmatchService _deathmatch;

    public MinigamesFeature(DeathmatchService deathmatch, PoisonWarsService poisonWars, InstancedMapService instancedMaps, WorldFeature world)
    {
        _ = poisonWars;
        _ = instancedMaps;
        _deathmatch = deathmatch;
        world.TileHandlers[TileType.CtfRed] = (session, _, _) => deathmatch.OnCtfTile(session, DeathmatchService.TeamRed);
        world.TileHandlers[TileType.CtfBlue] = (session, _, _) => deathmatch.OnCtfTile(session, DeathmatchService.TeamBlue);
    }

    public void Register(ClientPacketRouter router)
    {
        router.Register(ClientPacket.TeamChoice, HandleTeamChoice);
        router.Register(ClientPacket.CancelDM, (session, _) => session.DidTalkToDmTrainer = false);
        // VB6's handler is commented out (it started a match for the server owner); matches are started by admins.
        router.Register(ClientPacket.LaunchCtf, (_, _) => { });
    }

    /// <summary>
    /// VB6 HandleTeamChoice. The VB6 client's "leave team" button sends only the team (3) without a game mode; the VB6
    /// server's buffer read the missing Long as 0, so a missing game mode is accepted here too.
    /// </summary>
    private void HandleTeamChoice(ClientSession session, PacketReader reader)
    {
        var team = reader.ReadInt32();
        if (reader.HasFailed || !session.IsPlaying)
        {
            return;
        }

        var gameMode = reader.Remaining >= 4 ? reader.ReadInt32() : 0;

        _deathmatch.TeamChoice(session, team, gameMode);
    }
}
