using Microsoft.Extensions.Logging;

namespace Commands.AotSample.Telemetry;

// The logging configuration filters levels before a line reaches this logger,
// so it records whatever it is given.
internal sealed class RecordingLogger(string category, LogRecorder recorder) : ILogger
{
    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull
    {
        return null;
    }

    public bool IsEnabled(LogLevel logLevel)
    {
        return true;
    }

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        recorder.Add(new RecordedLog(category, logLevel, eventId, formatter(state, exception)));
    }
}
