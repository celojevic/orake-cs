// Stand-ins for the Microsoft.Extensions abstractions the shared server code uses (logging, options, hosting).

namespace Microsoft.Extensions.Logging
{
    using System.Text;

    public enum LogLevel
    {
        Trace,
        Debug,
        Information,
        Warning,
        Error,
        Critical,
        None,
    }

    public interface ILogger
    {
        bool IsEnabled(LogLevel logLevel);

        void Log(LogLevel logLevel, Exception? exception, string message);
    }

    public interface ILogger<out TCategoryName> : ILogger
    {
    }

    public interface ILoggerFactory
    {
        ILogger CreateLogger(string categoryName);
    }

    /// <summary>A logger named after its type, as dependency injection hands out.</summary>
    public sealed class Logger<T> : ILogger<T>
    {
        private readonly ILogger _inner;

        public Logger(ILoggerFactory factory)
        {
            _inner = factory.CreateLogger(typeof(T).FullName ?? typeof(T).ToString());
        }

        public bool IsEnabled(LogLevel logLevel) => _inner.IsEnabled(logLevel);

        public void Log(LogLevel logLevel, Exception? exception, string message) => _inner.Log(logLevel, exception, message);
    }

    /// <summary>The usual logging calls, with message templates filled in from their arguments in order.</summary>
    public static class LoggerExtensions
    {
        public static void LogTrace(this ILogger logger, string message, params object?[] args) => Write(logger, LogLevel.Trace, null, message, args);

        public static void LogDebug(this ILogger logger, string message, params object?[] args) => Write(logger, LogLevel.Debug, null, message, args);

        public static void LogDebug(this ILogger logger, Exception? exception, string message, params object?[] args) => Write(logger, LogLevel.Debug, exception, message, args);

        public static void LogInformation(this ILogger logger, string message, params object?[] args) => Write(logger, LogLevel.Information, null, message, args);

        public static void LogInformation(this ILogger logger, Exception? exception, string message, params object?[] args) => Write(logger, LogLevel.Information, exception, message, args);

        public static void LogWarning(this ILogger logger, string message, params object?[] args) => Write(logger, LogLevel.Warning, null, message, args);

        public static void LogWarning(this ILogger logger, Exception? exception, string message, params object?[] args) => Write(logger, LogLevel.Warning, exception, message, args);

        public static void LogError(this ILogger logger, string message, params object?[] args) => Write(logger, LogLevel.Error, null, message, args);

        public static void LogError(this ILogger logger, Exception? exception, string message, params object?[] args) => Write(logger, LogLevel.Error, exception, message, args);

        public static void LogCritical(this ILogger logger, Exception? exception, string message, params object?[] args) => Write(logger, LogLevel.Critical, exception, message, args);

        public static void Log(this ILogger logger, LogLevel level, string message, params object?[] args) => Write(logger, level, null, message, args);

        public static ILogger<T> CreateLogger<T>(this ILoggerFactory factory) => new Logger<T>(factory);

        private static void Write(ILogger logger, LogLevel level, Exception? exception, string message, object?[] args)
        {
            if (logger.IsEnabled(level))
            {
                logger.Log(level, exception, Format(message, args));
            }
        }

        /// <summary>Replaces each <c>{Name}</c> (or <c>{Name:format}</c>) with the next argument.</summary>
        public static string Format(string template, object?[] args)
        {
            if (args.Length == 0)
            {
                return template;
            }

            var text = new StringBuilder(template.Length + 32);
            var next = 0;
            for (var i = 0; i < template.Length; i++)
            {
                var c = template[i];
                if (c == '{' && i + 1 < template.Length && template[i + 1] == '{')
                {
                    text.Append('{');
                    i++;
                    continue;
                }

                if (c == '}' && i + 1 < template.Length && template[i + 1] == '}')
                {
                    text.Append('}');
                    i++;
                    continue;
                }

                var end = c == '{' ? template.IndexOf('}', i + 1) : -1;
                if (end < 0)
                {
                    text.Append(c);
                    continue;
                }

                var hole = template.Substring(i + 1, end - i - 1);
                var colon = hole.IndexOf(':');
                var arg = next < args.Length ? args[next++] : null;
                if (colon >= 0 && arg is IFormattable formattable)
                {
                    text.Append(formattable.ToString(hole.Substring(colon + 1), System.Globalization.CultureInfo.InvariantCulture));
                }
                else
                {
                    text.Append(arg);
                }

                i = end;
            }

            return text.ToString();
        }
    }
}

namespace Microsoft.Extensions.Options
{
    public interface IOptions<out TOptions> where TOptions : class
    {
        TOptions Value { get; }
    }

    public static class Options
    {
        public static IOptions<TOptions> Create<TOptions>(TOptions options) where TOptions : class => new Wrapper<TOptions>(options);

        private sealed class Wrapper<TOptions>(TOptions value) : IOptions<TOptions> where TOptions : class
        {
            public TOptions Value { get; } = value;
        }
    }
}

namespace Microsoft.Extensions.Hosting
{
    public interface IHostedService
    {
        Task StartAsync(CancellationToken cancellationToken);

        Task StopAsync(CancellationToken cancellationToken);
    }

    public abstract class BackgroundService : IHostedService
    {
        public virtual Task StartAsync(CancellationToken cancellationToken) => ExecuteAsync(cancellationToken);

        public virtual Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        protected abstract Task ExecuteAsync(CancellationToken stoppingToken);
    }

    public interface IHostApplicationLifetime
    {
        void StopApplication();
    }
}
