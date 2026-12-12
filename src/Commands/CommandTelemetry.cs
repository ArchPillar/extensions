using System.Diagnostics;

namespace ArchPillar.Extensions.Commands;

/// <summary>
/// The names Commands' telemetry uses. <see cref="Name"/> names the
/// <see cref="ActivitySource"/> every dispatch's span is started on and the
/// logger category of every dispatch's log lines; subscribers (OpenTelemetry,
/// a raw <see cref="ActivityListener"/>) reference it to activate tracing. The
/// tag names are the ones a span carries.
/// </summary>
/// <example>
/// With OpenTelemetry:
/// <code>
/// builder.Services.AddOpenTelemetry().WithTracing(b => b
///     .AddSource(CommandTelemetry.Name)
///     .AddOtlpExporter());
/// </code>
/// </example>
public static class CommandTelemetry
{
    /// <summary>
    /// The name of Commands' telemetry: the <see cref="ActivitySource"/> the
    /// dispatch spans are started on, and the category of the dispatch log
    /// lines.
    /// </summary>
    public const string Name = "ArchPillar.Extensions.Commands";

    /// <summary>
    /// The tag every dispatch's span carries: the full name of
    /// <see cref="CommandContext.CommandType"/>, the dispatched command's
    /// runtime type.
    /// </summary>
    public const string CommandTypeTag = "command.type";

    /// <summary>
    /// The tag a failed dispatch's span carries: the failure's
    /// <see cref="Operations.OperationStatus"/> as its number.
    /// </summary>
    public const string StatusTag = "command.status";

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

    internal static readonly ActivitySource Instance = new(
        Name,
        typeof(CommandTelemetry).Assembly.GetName().Version?.ToString());
}
