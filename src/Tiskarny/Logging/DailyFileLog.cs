using System.Collections.Concurrent;

namespace Tiskarny.Logging;

public sealed class DailyFileLoggerProvider(string directory) : ILoggerProvider
{
    private readonly ConcurrentDictionary<string, DailyFileLogger> loggers = new();

    public ILogger CreateLogger(string categoryName) =>
        loggers.GetOrAdd(categoryName, name => new DailyFileLogger(directory, name));

    public void Dispose()
    {
    }
}

public sealed class DailyFileLogger(string directory, string category) : ILogger
{
    private static readonly Lock Gate = new();

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        try
        {
            var line = $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss} {logLevel,-11} {category} {formatter(state, exception)}";
            if (exception is not null)
                line += $" | {exception.GetType().Name}: {exception.Message}";
            var path = Path.Combine(directory, "tiskarny-" + DateTime.Now.ToString("yyyyMMdd") + ".log");
            lock (Gate)
                File.AppendAllText(path, line + Environment.NewLine);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
