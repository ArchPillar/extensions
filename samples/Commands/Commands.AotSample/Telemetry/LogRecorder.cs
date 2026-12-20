using Microsoft.Extensions.Logging;

namespace Commands.AotSample.Telemetry;

// Keeps every log line in memory, so the checks can read what Commands logged.
internal sealed class LogRecorder : ILoggerProvider
{
    private readonly List<RecordedLog> _logs = [];

    public IReadOnlyList<RecordedLog> Logs => _logs;

    public ILogger CreateLogger(string categoryName)
    {
        return new RecordingLogger(categoryName, this);
    }

    public void Add(RecordedLog log)
    {
        _logs.Add(log);
    }

    public void Dispose()
    {
    }
}
