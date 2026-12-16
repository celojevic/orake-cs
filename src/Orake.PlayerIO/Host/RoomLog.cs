using Microsoft.Extensions.Logging;
using PlayerIO.GameLibrary;

namespace Orake.PlayerIO.Host;

/// <summary>
/// The room's log: recent lines stay in memory for operators (the <c>log</c> message), and errors also go to the
/// game's error log on the Player.IO dashboard.
/// </summary>
public sealed class RoomLog : ILoggerFactory
{
    private const int MaxLines = 2000;

    private readonly ErrorLog? _errors;
    private readonly Queue<string> _lines = new();

    public RoomLog(ErrorLog? errors)
    {
        _errors = errors;
    }

    public LogLevel MinimumLevel { get; set; } = LogLevel.Information;

    public ILogger CreateLogger(string categoryName) => new Category(this, categoryName);

    /// <summary>The newest lines, oldest first.</summary>
    public string[] Tail(int count) => _lines.Skip(Math.Max(0, _lines.Count - count)).ToArray();

    private void Write(LogLevel level, string category, Exception? exception, string message)
    {
        var shortCategory = category.Substring(category.LastIndexOf('.') + 1);
        var line = $"{DateTime.UtcNow:HH:mm:ss.fff} {Abbreviation(level)} {shortCategory}: {message}";
        if (exception is not null)
        {
            line += Environment.NewLine + Describe(exception);
        }

        _lines.Enqueue(line);
        while (_lines.Count > MaxLines)
        {
            _lines.Dequeue();
        }

        if (level >= LogLevel.Error && _errors is not null)
        {
            if (exception is null)
            {
                _errors.WriteError($"{shortCategory}: {message}");
            }
            else
            {
                _errors.WriteError($"{shortCategory}: {message}", exception.Message, Describe(exception), null);
            }
        }
    }

    /// <summary>The exception with the stack traces it collected on its way through awaits.</summary>
    public static string Describe(Exception exception)
    {
        var text = exception.ToString();
        for (var e = exception; e is not null; e = e.InnerException)
        {
            if (e.Data[Task.AsyncTraceKey] is string trace)
            {
                text += Environment.NewLine + "Async trace of " + e.GetType().FullName + ":" + Environment.NewLine + trace;
            }
        }

        return text;
    }

    private static string Abbreviation(LogLevel level) => level switch
    {
        LogLevel.Trace => "trce",
        LogLevel.Debug => "dbug",
        LogLevel.Information => "info",
        LogLevel.Warning => "warn",
        LogLevel.Error => "fail",
        _ => "crit",
    };

    private sealed class Category(RoomLog log, string name) : ILogger
    {
        public bool IsEnabled(LogLevel logLevel) => logLevel >= log.MinimumLevel && logLevel != LogLevel.None;

        public void Log(LogLevel logLevel, Exception? exception, string message)
        {
            if (IsEnabled(logLevel))
            {
                log.Write(logLevel, name, exception, message);
            }
        }
    }
}
