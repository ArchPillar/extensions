using System.Diagnostics;
using System.Diagnostics.Metrics;
using ArchPillar.Extensions.Commands;

namespace Commands.AotSample.Telemetry;

// Observes Commands' telemetry in-process, as an exporter would: the spans on
// its activity source and the measurements on its duration histogram. Create it
// before the host, so it sees the histogram being created.
internal sealed class TelemetryRecorder : IDisposable
{
    private readonly List<Activity> _spans = [];
    private readonly List<RecordedDuration> _durations = [];
    private readonly ActivityListener _activityListener;
    private readonly MeterListener _meterListener = new();

    public TelemetryRecorder()
    {
        _activityListener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == CommandTelemetry.Name,
            Sample = static (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = _spans.Add,
        };
        ActivitySource.AddActivityListener(_activityListener);

        _meterListener.InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Meter.Name == CommandTelemetry.Name && instrument.Name == CommandTelemetry.DispatchDuration)
            {
                listener.EnableMeasurementEvents(instrument);
            }
        };
        _meterListener.SetMeasurementEventCallback<double>(
            (_, seconds, tags, _) => _durations.Add(new RecordedDuration(seconds, Copy(tags))));
        _meterListener.Start();
    }

    public IReadOnlyList<Activity> Spans => _spans;

    public IReadOnlyList<RecordedDuration> Durations => _durations;

    public void Dispose()
    {
        _meterListener.Dispose();
        _activityListener.Dispose();
    }

    // The tags only live for the callback, so the measurement keeps a copy.
    private static Dictionary<string, object?> Copy(ReadOnlySpan<KeyValuePair<string, object?>> tags)
    {
        var copy = new Dictionary<string, object?>();
        foreach (KeyValuePair<string, object?> tag in tags)
        {
            copy[tag.Key] = tag.Value;
        }

        return copy;
    }
}
