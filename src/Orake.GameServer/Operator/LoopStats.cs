namespace Orake.GameServer.Operator;

/// <summary>
/// The VB6 form's CPS label (<c>GameCPS</c>, server loop passes per second). The C# loop runs its tickers every
/// 25 ms instead of spinning, so this reports ticks per second (40 when healthy) and the longest gap between two
/// ticks in the last second, which grows when work items hold up the loop.
/// </summary>
public sealed class LoopStats : IGameTicker
{
    private long _windowStart;
    private long _lastTick;
    private int _ticks;
    private long _slowestGap;

    public int TicksPerSecond { get; private set; }

    public long SlowestGapMs { get; private set; }

    public void Tick(long now)
    {
        if (_lastTick > 0)
        {
            _slowestGap = Math.Max(_slowestGap, now - _lastTick);
        }

        _lastTick = now;
        _ticks++;
        if (_windowStart == 0)
        {
            _windowStart = now;
        }
        else if (now - _windowStart >= 1000)
        {
            TicksPerSecond = _ticks;
            SlowestGapMs = _slowestGap;
            _ticks = 0;
            _slowestGap = 0;
            _windowStart = now;
        }
    }
}
