using System.Diagnostics;

namespace Orake.PlayerIO.Host;

/// <summary>
/// How hard the room is working, for the operator's <c>stats</c> command: room events (messages, joins, timer ticks)
/// and how long they took (Player.IO aborts one that runs past ~500 ms), how evenly the 25 ms timer fires, and the
/// traffic each way. Each report covers the time since the last one.
/// </summary>
public sealed class RoomStats
{
    private long _windowStart = Stopwatch.GetTimestamp();
    private long _lastTick;
    private int _events;
    private double _eventMs;
    private double _eventMaxMs;
    private int _slowEvents;
    private int _ticks;
    private double _tickMs;
    private double _tickMaxMs;
    private double _tickGapMaxMs;
    private long _bytesIn;
    private int _messagesIn;
    private long _bytesOut;
    private int _messagesOut;
    private int _backlogMax;

    /// <summary>Events slower than this are counted as slow.</summary>
    public const double SlowEventMs = 100;

    public static long Now => Stopwatch.GetTimestamp();

    public static double Elapsed(long since) => (Stopwatch.GetTimestamp() - since) * 1000.0 / Stopwatch.Frequency;

    public void Event(double ms)
    {
        _events++;
        _eventMs += ms;
        _eventMaxMs = Math.Max(_eventMaxMs, ms);
        if (ms > SlowEventMs)
        {
            _slowEvents++;
        }
    }

    public void Tick(long started, double ms)
    {
        if (_lastTick != 0)
        {
            _tickGapMaxMs = Math.Max(_tickGapMaxMs, (started - _lastTick) * 1000.0 / Stopwatch.Frequency);
        }

        _lastTick = started;
        _ticks++;
        _tickMs += ms;
        _tickMaxMs = Math.Max(_tickMaxMs, ms);
    }

    public void Received(int bytes)
    {
        _messagesIn++;
        _bytesIn += bytes;
    }

    public void Sent(int bytes)
    {
        _messagesOut++;
        _bytesOut += bytes;
    }

    /// <summary>The most a player had waiting to be sent, in bytes.</summary>
    public void Backlog(int bytes) => _backlogMax = Math.Max(_backlogMax, bytes);

    public string Report(int players, int playing, int maps)
    {
        var seconds = Math.Max(0.001, Elapsed(_windowStart) / 1000);
        var report =
            $"window={seconds:0.0}s players={players} playing={playing} maps={maps} " +
            $"events={_events} eventAvgMs={(_events == 0 ? 0 : _eventMs / _events):0.00} eventMaxMs={_eventMaxMs:0.0} slowEvents={_slowEvents} " +
            $"ticks={_ticks} ticksPerSec={_ticks / seconds:0.0} tickAvgMs={(_ticks == 0 ? 0 : _tickMs / _ticks):0.00} tickMaxMs={_tickMaxMs:0.0} tickGapMaxMs={_tickGapMaxMs:0.0} " +
            $"inMsgPerSec={_messagesIn / seconds:0.0} inKBps={_bytesIn / seconds / 1024:0.0} outMsgPerSec={_messagesOut / seconds:0.0} outKBps={_bytesOut / seconds / 1024:0.0} backlogMaxKB={_backlogMax / 1024.0:0.0}";
        _windowStart = Stopwatch.GetTimestamp();
        _events = _slowEvents = _ticks = _messagesIn = _messagesOut = _backlogMax = 0;
        _eventMs = _eventMaxMs = _tickMs = _tickMaxMs = _tickGapMaxMs = 0;
        _bytesIn = _bytesOut = 0;
        return report;
    }
}
