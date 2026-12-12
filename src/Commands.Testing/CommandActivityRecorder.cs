using System.Collections.Concurrent;
using System.Diagnostics;

namespace ArchPillar.Extensions.Commands.Testing;

/// <summary>
/// Records the command activities that stop while it is alive, so a test can
/// assert on a dispatch's telemetry.
/// </summary>
/// <remarks>
/// Activity listeners are process-wide, so a recorder also sees dispatches
/// from tests running in parallel. <see cref="For{TCommand}"/> filters by the
/// command's full type name, which tells apart two commands with the same
/// name in different classes.
/// </remarks>
public sealed class CommandActivityRecorder : IDisposable
{
    private readonly ConcurrentQueue<Activity> _stopped = new();
    private readonly ActivityListener _listener;

    /// <summary>
    /// Starts recording every activity on <see cref="CommandActivitySource.Name"/>.
    /// </summary>
    public CommandActivityRecorder()
    {
        _listener = new ActivityListener
        {
            ShouldListenTo = static source => source.Name == CommandActivitySource.Name,
            Sample = static (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = _stopped.Enqueue,
        };
        ActivitySource.AddActivityListener(_listener);
    }

    /// <summary>
    /// The recorded activities of dispatches of <typeparamref name="TCommand"/>,
    /// single or batch, in the order they stopped.
    /// </summary>
    /// <typeparam name="TCommand">The command type.</typeparam>
    /// <returns>A snapshot of the matching activities.</returns>
    public IReadOnlyList<Activity> For<TCommand>()
        where TCommand : IDispatchable
    {
        var commandType = typeof(TCommand).FullName;
        return [.. _stopped.Where(activity => Equals(activity.GetTagItem(CommandActivitySource.CommandTypeTag), commandType))];
    }

    /// <summary>Stops recording. The activities already recorded stay available.</summary>
    public void Dispose()
    {
        _listener.Dispose();
    }
}
