using static Orake.Common.Game.GameConstants;

namespace Orake.Client.Core.State;

/// <summary>Party members' vitals from PartyVitals (VB6 <c>Player().MaxVital()</c>/<c>Player().Vital()</c>), [player slot, vital].</summary>
public sealed class PartyVitals
{
    public int[,] Max { get; } = new int[MaxPlayers + 1, VitalCount + 1];

    public int[,] Current { get; } = new int[MaxPlayers + 1, VitalCount + 1];
}
