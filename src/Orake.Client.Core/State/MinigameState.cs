using static Orake.Common.Game.GameConstants;

namespace Orake.Client.Core.State;

/// <summary>Deathmatch and capture the flag (VB6 <c>RED_POINTS</c>, <c>BLUE_POINTS</c>, <c>InDeathMatch</c>, <c>Player().Flag</c>).</summary>
public sealed class MinigameState
{
    /// <summary>Team numbers used by TeamChoice and CtfTeam (VB6 server <c>RED_TEAM</c>/<c>BLUE_TEAM</c> choices).</summary>
    public const int TeamRed = 1;

    public const int TeamBlue = 2;

    /// <summary>The TeamChoice value that leaves the current team (VB6 <c>frmDM.Command4</c>).</summary>
    public const int LeaveTeam = 3;

    public int RedPoints { get; set; }

    public int BluePoints { get; set; }

    /// <summary>The player the last CTFScore was about is in a match (VB6 <c>InDeathMatch</c>, a Boolean sent as a Long).</summary>
    public bool InDeathMatch { get; set; }

    /// <summary>The flag each player carries (VB6 <c>Player().Flag</c>), 1-based by player slot; 0 for none.</summary>
    public int[] Flags { get; } = new int[MaxPlayers + 1];
}
