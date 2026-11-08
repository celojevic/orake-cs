namespace Orake.GameServer.World;

/// <summary>The two VB6 random helpers, which behave differently.</summary>
public static class VbRandom
{
    /// <summary>VB6 <c>rand(Low, High)</c>: uniform over Low..High inclusive.</summary>
    public static int Rand(int low, int high) => high < low ? low : Random.Shared.Next(low, high + 1);

    /// <summary>
    /// VB6 <c>Random(Low, High)</c>: <c>CLng((High - Low + 1) * Rnd + Low)</c>, which rounds and so can return
    /// High + 1. Kept for code that depended on it.
    /// </summary>
    public static int RandomRounded(int low, int high) => PlayerStats.CLng(((high - low + 1) * Random.Shared.NextDouble()) + low);

    /// <summary>VB6 <c>Int(Rnd * n) + 1</c>: 1..n.</summary>
    public static int OneIn(int n) => n <= 1 ? 1 : Random.Shared.Next(1, n + 1);
}
