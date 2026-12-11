using System.Diagnostics;

namespace ArchPillar.Extensions.Commands;

// Listens to the Commands activity source for one test. Listeners are
// process-wide and test classes run in parallel, so each test records only the
// spans of a command type no other test class dispatches.
internal static class CommandSpans
{
    public static ActivityListener Listen(Action<Activity> stopped)
    {
        var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == CommandActivitySource.Name,
            Sample = static (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = stopped,
        };
        ActivitySource.AddActivityListener(listener);
        return listener;
    }
}
