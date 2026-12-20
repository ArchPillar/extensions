namespace ArchPillar.Extensions.Operations;

public partial class OperationResult
{
    // ─────────────────────────────────────────────────────────────────────
    // Success
    // ─────────────────────────────────────────────────────────────────────

    /// <summary>Creates a successful result with <see cref="OperationStatus.Ok"/>.</summary>
    public static OperationResult Ok()
        => new() { Status = OperationStatus.Ok };

    /// <summary>
    /// Creates a successful <see cref="OperationResult{TValue}"/> carrying
    /// <paramref name="value"/>. <typeparamref name="TValue"/> is inferred
    /// from the argument.
    /// </summary>
    public static OperationResult<TValue> Ok<TValue>(TValue value)
        => new() { Status = OperationStatus.Ok, Value = value };

    /// <summary>Creates a successful result with <see cref="OperationStatus.Created"/>.</summary>
    public static OperationResult Created()
        => new() { Status = OperationStatus.Created };

    /// <summary>
    /// Creates a successful <see cref="OperationStatus.Created"/> result
    /// carrying <paramref name="value"/>.
    /// </summary>
    public static OperationResult<TValue> Created<TValue>(TValue value)
        => new() { Status = OperationStatus.Created, Value = value };

    /// <summary>Creates a successful result with <see cref="OperationStatus.Accepted"/>.</summary>
    public static OperationResult Accepted()
        => new() { Status = OperationStatus.Accepted };

    /// <summary>
    /// Creates a successful <see cref="OperationStatus.Accepted"/> result
    /// carrying <paramref name="value"/>.
    /// </summary>
    public static OperationResult<TValue> Accepted<TValue>(TValue value)
        => new() { Status = OperationStatus.Accepted, Value = value };

    /// <summary>Creates a successful result with <see cref="OperationStatus.NoContent"/>.</summary>
    public static OperationResult NoContent()
        => new() { Status = OperationStatus.NoContent };

    /// <summary>Creates a successful result with <see cref="OperationStatus.NotModified"/>: the operation changed nothing.</summary>
    public static OperationResult NotModified()
        => new() { Status = OperationStatus.NotModified };

    // ─────────────────────────────────────────────────────────────────────
    // Failure — return OperationFailure (implicit-converts to OperationResult<TValue>)
    // ─────────────────────────────────────────────────────────────────────

    /// <summary>Creates a <see cref="OperationStatus.BadRequest"/> failure.</summary>
    /// <param name="detail">Per-occurrence explanation. Required.</param>
    /// <param name="type">Override the default <c>"bad_request"</c> type identifier.</param>
    /// <param name="errors">Optional field-keyed validation errors.</param>
    /// <param name="extensions">Optional structured extras for the problem.</param>
    /// <param name="instance">Optional URI identifying this specific occurrence.</param>
    public static OperationFailure BadRequest(
        string detail,
        string? type = null,
        IReadOnlyDictionary<string, IReadOnlyList<OperationError>>? errors = null,
        IReadOnlyDictionary<string, object?>? extensions = null,
        string? instance = null)
        => Build(OperationStatus.BadRequest, type, detail, errors, extensions, instance);

    /// <summary>Creates an <see cref="OperationStatus.Unauthorized"/> failure.</summary>
    public static OperationFailure Unauthorized(
        string detail,
        string? type = null,
        IReadOnlyDictionary<string, object?>? extensions = null,
        string? instance = null)
        => Build(OperationStatus.Unauthorized, type, detail, errors: null, extensions, instance);

    /// <summary>Creates a <see cref="OperationStatus.Forbidden"/> failure.</summary>
    public static OperationFailure Forbidden(
        string detail,
        string? type = null,
        IReadOnlyDictionary<string, object?>? extensions = null,
        string? instance = null)
        => Build(OperationStatus.Forbidden, type, detail, errors: null, extensions, instance);

    /// <summary>Creates a <see cref="OperationStatus.NotFound"/> failure.</summary>
    public static OperationFailure NotFound(
        string detail,
        string? type = null,
        IReadOnlyDictionary<string, object?>? extensions = null,
        string? instance = null)
        => Build(OperationStatus.NotFound, type, detail, errors: null, extensions, instance);

    /// <summary>Creates a <see cref="OperationStatus.Conflict"/> failure.</summary>
    public static OperationFailure Conflict(
        string detail,
        string? type = null,
        IReadOnlyDictionary<string, IReadOnlyList<OperationError>>? errors = null,
        IReadOnlyDictionary<string, object?>? extensions = null,
        string? instance = null)
        => Build(OperationStatus.Conflict, type, detail, errors, extensions, instance);

    /// <summary>Creates a failure result from an <see cref="System.Exception"/>.</summary>
    public static OperationFailure Failed(
        Exception exception,
        OperationStatus status = OperationStatus.InternalServerError)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return new OperationFailure
        {
            Status = status,
            Exception = exception,
            Problem = new OperationProblem
            {
                Type = status.Type(),
                Title = status.Title(),
                Detail = exception.Message,
            },
        };
    }

    /// <summary>
    /// Creates a failure result with the supplied status, type, title, detail
    /// and optional structured extras. Use this when no purpose-built helper
    /// fits.
    /// </summary>
    public static OperationFailure Failure(
        OperationStatus status,
        string type,
        string title,
        string detail,
        IReadOnlyDictionary<string, IReadOnlyList<OperationError>>? errors = null,
        IReadOnlyDictionary<string, object?>? extensions = null,
        string? instance = null)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(detail);
        return new OperationFailure
        {
            Status = status,
            Problem = new OperationProblem
            {
                Type = type,
                Title = title,
                Detail = detail,
                Errors = errors,
                Extensions = extensions,
                Instance = instance,
            },
        };
    }

    private static OperationFailure Build(
        OperationStatus status,
        string? type,
        string detail,
        IReadOnlyDictionary<string, IReadOnlyList<OperationError>>? errors,
        IReadOnlyDictionary<string, object?>? extensions,
        string? instance)
    {
        ArgumentNullException.ThrowIfNull(detail);
        return new OperationFailure
        {
            Status = status,
            Problem = new OperationProblem
            {
                Type = type ?? status.Type(),
                Title = status.Title(),
                Detail = detail,
                Errors = errors,
                Extensions = extensions,
                Instance = instance,
            },
        };
    }
}
