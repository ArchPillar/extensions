using System.Diagnostics;

namespace ArchPillar.Extensions.Commands;

/// <summary>
/// The names Commands' telemetry uses. <see cref="Name"/> names the
/// <see cref="ActivitySource"/> every dispatch's span is started on, the
/// <see cref="System.Diagnostics.Metrics.Meter"/> its duration is recorded on,
/// and the logger category of its log lines; subscribers (OpenTelemetry, a raw
/// <see cref="ActivityListener"/> or <see cref="System.Diagnostics.Metrics.MeterListener"/>)
/// reference it to activate tracing and metrics. The tag names are the ones a
/// span or a measurement carries.
/// </summary>
/// <example>
/// With OpenTelemetry:
/// <code>
/// builder.Services.AddOpenTelemetry()
///     .WithTracing(b => b.AddSource(CommandTelemetry.Name))
///     .WithMetrics(b => b.AddMeter(CommandTelemetry.Name))
///     .UseOtlpExporter();
/// </code>
/// </example>
public static class CommandTelemetry
{
    /// <summary>
    /// The name of Commands' telemetry: the <see cref="ActivitySource"/> the
    /// dispatch spans are started on, the
    /// <see cref="System.Diagnostics.Metrics.Meter"/> the dispatch durations are
    /// recorded on, and the category of the dispatch log lines.
    /// </summary>
    public const string Name = "ArchPillar.Extensions.Commands";

    /// <summary>
    /// The histogram every dispatch's duration is recorded on, in seconds.
    /// Each measurement carries <see cref="CommandTypeTag"/>,
    /// <see cref="DispatchKindTag"/> and either <see cref="StatusTag"/>, for a
    /// dispatch that ended with a result, or <see cref="ErrorTypeTag"/>, for
    /// one an exception aborted (its own cancellation).
    /// </summary>
    public const string DispatchDuration = "archpillar.commands.dispatch.duration";

    /// <summary>
    /// The tag every dispatch's span and every <see cref="DispatchDuration"/>
    /// measurement carries: the full name of
    /// <see cref="CommandContext.CommandType"/>, the dispatched command's
    /// runtime type.
    /// </summary>
    public const string CommandTypeTag = "command.type";

    /// <summary>
    /// The tag a failed dispatch's span, and the
    /// <see cref="DispatchDuration"/> measurement of every dispatch that ended
    /// with a result, carries: the result's
    /// <see cref="Operations.OperationStatus"/> as its number.
    /// </summary>
    public const string StatusTag = "command.status";

    /// <summary>
    /// The tag a <see cref="DispatchDuration"/> measurement carries in place
    /// of <see cref="StatusTag"/> when an exception aborted the dispatch, which
    /// only its own cancellation does: the full name of the exception's type.
    /// The name follows OpenTelemetry's <c>error.type</c> convention.
    /// </summary>
    public const string ErrorTypeTag = "error.type";

    /// <summary>
    /// The tag every <see cref="DispatchDuration"/> measurement carries: how
    /// the command was dispatched, one of <c>command</c>, <c>batch</c>,
    /// <c>validation</c> or <c>batch validation</c>.
    /// </summary>
    public const string DispatchKindTag = "command.dispatch.kind";

    /// <summary>
    /// The tag a batch dispatch's span carries: the number of commands in the
    /// batch.
    /// </summary>
    public const string BatchSizeTag = "command.batch.size";

    /// <summary>
    /// The tag a validate-only dispatch's span carries, with the value
    /// <c>true</c>.
    /// </summary>
    public const string ValidateOnlyTag = "command.validate_only";
}
