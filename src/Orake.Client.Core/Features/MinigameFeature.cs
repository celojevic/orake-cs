using Orake.Client.Core.State;
using Orake.Common.Networking;
using Orake.Common.Protocol;

namespace Orake.Client.Core.Features;

/// <summary>
/// Deathmatch and capture the flag (VB6 <c>HandleDMTrainer</c>, <c>HandleCTFScore</c>, <c>HandleFlags</c>,
/// <c>HandleCtfTeams</c>; the <c>frmDM</c> buttons and <c>SendLaunchCtf</c>).
/// </summary>
public sealed class MinigameFeature(GameClient client) : ClientFeature(client)
{
    /// <summary>
    /// We talked to the deathmatch trainer: show the team and game mode chooser (VB6 <c>frmDM.Show</c>). Answer with
    /// <see cref="SendTeamChoice"/>, <see cref="SendLeaveTeam"/> or <see cref="SendCancelDM"/>.
    /// </summary>
    public event Action? TrainerOpened;

    /// <summary>The capture the flag score changed (VB6 <c>RED_POINTS</c>, <c>BLUE_POINTS</c>).</summary>
    public event Action? ScoreChanged;

    /// <summary>The flag a player carries changed (their player slot).</summary>
    public event Action<int>? FlagChanged;

    /// <summary>A player joined or left a team (their player slot); read <see cref="ClientPlayer.CtfTeam"/>.</summary>
    public event Action<int>? TeamChanged;

    public override void Register()
    {
        Handle(ServerPacket.DMTrainer, _ => TrainerOpened?.Invoke()); // VB6 read a Long it didn't use
        Handle(ServerPacket.CTFScore, HandleCtfScore);
        Handle(ServerPacket.Flags, HandleFlags);
        Handle(ServerPacket.CtfTeam, HandleCtfTeam);
    }

    // ---- Senders (VB6 frmDM, modClientTCP) ----

    /// <summary>
    /// Joins a team (VB6 <c>frmDM</c> Red/Blue buttons): <see cref="MinigameState.TeamRed"/> or
    /// <see cref="MinigameState.TeamBlue"/>, game mode 1 or 2 (the form's two options).
    /// </summary>
    public void SendTeamChoice(int team, int gameMode)
    {
        var p = Packet(ClientPacket.TeamChoice, 12);
        p.WriteInt32(team);
        p.WriteInt32(gameMode);
        Send(p);
    }

    /// <summary>Leaves our team (VB6 <c>frmDM.Command4</c>: TeamChoice 3 with no game mode).</summary>
    public void SendLeaveTeam()
    {
        var p = Packet(ClientPacket.TeamChoice, 8);
        p.WriteInt32(MinigameState.LeaveTeam);
        Send(p);
    }

    /// <summary>Closes the trainer form without choosing (VB6 <c>frmDM.Command1</c>).</summary>
    public void SendCancelDM()
    {
        var p = Packet(ClientPacket.CancelDM, 8);
        p.WriteByte(1);
        Send(p);
    }

    /// <summary>VB6 <c>SendLaunchCtf</c> (the <c>/launchctf</c> command; the server ignores it, as VB6's did).</summary>
    public void SendLaunchCtf()
    {
        var p = Packet(ClientPacket.LaunchCtf, 8);
        p.WriteByte(1);
        Send(p);
    }

    // ---- Handlers ----

    private void HandleCtfScore(PacketReader r)
    {
        var minigames = State.Minigames;
        minigames.RedPoints = r.ReadInt32();
        minigames.BluePoints = r.ReadInt32();
        minigames.InDeathMatch = r.ReadInt32() != 0;
        ScoreChanged?.Invoke();
    }

    private void HandleFlags(PacketReader r)
    {
        var playerNum = r.ReadInt32();
        if (PlayerAt(playerNum) is null)
        {
            return;
        }

        State.Minigames.Flags[playerNum] = r.ReadInt32();
        FlagChanged?.Invoke(playerNum);
    }

    private void HandleCtfTeam(PacketReader r)
    {
        var playerNum = r.ReadInt32();
        if (PlayerAt(playerNum) is not { } player)
        {
            return;
        }

        player.CtfTeam = r.ReadByte();
        TeamChanged?.Invoke(playerNum);
    }
}
