namespace Commands.AotSample.Telemetry;

internal sealed record RecordedDuration(double Seconds, IReadOnlyDictionary<string, object?> Tags);
