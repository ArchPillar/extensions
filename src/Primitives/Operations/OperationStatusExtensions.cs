namespace ArchPillar.Extensions.Operations;

/// <summary>
/// Extension methods on <see cref="OperationStatus"/>: the class a status
/// belongs to (success, client error, server error), and the canonical
/// RFC 7807 problem-type identifier and reason-phrase title. The single source
/// of truth for both: <see cref="OperationResult.IsSuccess"/> asks
/// <see cref="IsSuccess"/>, and the failure factories take their default
/// <see cref="OperationProblem"/> strings from <see cref="Type"/> and
/// <see cref="Title"/>.
/// </summary>
public static class OperationStatusExtensions
{
    /// <summary>
    /// <c>true</c> when the status is from 200 through 399: the operation
    /// succeeded. Every 3xx counts, so a redirect status arriving from an HTTP
    /// boundary is not an error; <see cref="OperationStatus.NotModified"/> is
    /// the one 3xx in the named set.
    /// </summary>
    public static bool IsSuccess(this OperationStatus status) => (int)status is >= 200 and < 400;

    /// <summary><c>true</c> when the status is from 400 through 499: the caller's request was rejected.</summary>
    public static bool IsClientError(this OperationStatus status) => (int)status is >= 400 and < 500;

    /// <summary><c>true</c> when the status is from 500 through 599: the operation failed on the server's side.</summary>
    public static bool IsServerError(this OperationStatus status) => (int)status is >= 500 and < 600;

    /// <summary>
    /// The canonical RFC 7807 <c>type</c> identifier for this status — a
    /// short snake-case slug. Used as the default <see cref="OperationProblem.Type"/>
    /// by the failure factories on <see cref="OperationResult"/>.
    /// </summary>
    public static string Type(this OperationStatus status) => status switch
    {
        OperationStatus.Ok => "ok",
        OperationStatus.Created => "created",
        OperationStatus.Accepted => "accepted",
        OperationStatus.NoContent => "no_content",
        OperationStatus.NotModified => "not_modified",
        OperationStatus.BadRequest => "bad_request",
        OperationStatus.Unauthorized => "unauthorized",
        OperationStatus.Forbidden => "forbidden",
        OperationStatus.NotFound => "not_found",
        OperationStatus.Conflict => "conflict",
        OperationStatus.Gone => "gone",
        OperationStatus.PreconditionFailed => "precondition_failed",
        OperationStatus.UnprocessableEntity => "unprocessable_entity",
        OperationStatus.TooManyRequests => "too_many_requests",
        OperationStatus.InternalServerError => "internal_error",
        OperationStatus.NotImplemented => "not_implemented",
        OperationStatus.ServiceUnavailable => "service_unavailable",
        _ => status.ToString().ToLowerInvariant(),
    };

    /// <summary>
    /// The canonical RFC 7807 <c>title</c> reason phrase for this status.
    /// Constant per status (only varies for localization, per the RFC). Used
    /// as the default <see cref="OperationProblem.Title"/> by the failure
    /// factories on <see cref="OperationResult"/>.
    /// </summary>
    public static string Title(this OperationStatus status) => status switch
    {
        OperationStatus.Ok => "OK",
        OperationStatus.Created => "Created",
        OperationStatus.Accepted => "Accepted",
        OperationStatus.NoContent => "No Content",
        OperationStatus.NotModified => "Not Modified",
        OperationStatus.BadRequest => "Bad Request",
        OperationStatus.Unauthorized => "Unauthorized",
        OperationStatus.Forbidden => "Forbidden",
        OperationStatus.NotFound => "Not Found",
        OperationStatus.Conflict => "Conflict",
        OperationStatus.Gone => "Gone",
        OperationStatus.PreconditionFailed => "Precondition Failed",
        OperationStatus.UnprocessableEntity => "Unprocessable Entity",
        OperationStatus.TooManyRequests => "Too Many Requests",
        OperationStatus.InternalServerError => "Internal Server Error",
        OperationStatus.NotImplemented => "Not Implemented",
        OperationStatus.ServiceUnavailable => "Service Unavailable",
        _ => status.ToString(),
    };
}
