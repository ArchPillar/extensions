using Microsoft.Extensions.Logging;

namespace Commands.AotSample.Telemetry;

internal sealed record RecordedLog(string Category, LogLevel Level, EventId Id, string Message);
