using System.Text.Json.Serialization;

namespace ArchPillar.Extensions.Operations;

/// <summary>
/// The outcome of an operation. Carries an HTTP-aligned <see cref="Status"/>
/// and an optional <see cref="Problem"/> body describing why the operation
/// failed (RFC 7807 <c>application/problem+json</c> shape).
/// </summary>
/// <remarks>
/// <para>
/// On success <see cref="Problem"/> is <c>null</c> — the result is just a
/// status, no body to allocate. <see cref="OperationResult{TValue}"/> adds
/// the typed payload.
/// </para>
/// <para>
/// Construction goes through the static factories on this type. Failure
/// factories return <see cref="OperationFailure"/> so callers can return them
/// from any handler signature — an implicit conversion on
/// <see cref="OperationResult{TValue}"/> picks the failure up without forcing
/// the caller to repeat the value type.
/// </para>
/// </remarks>
public partial class OperationResult
{
    /// <summary>
    /// Initializes a new <see cref="OperationResult"/>. Prefer the static
    /// factories at call sites.
    /// </summary>
    public OperationResult()
    {
    }

    /// <summary>The HTTP-aligned status of the operation.</summary>
    [JsonPropertyName("status")]
    public OperationStatus Status { get; init; } = OperationStatus.None;

    /// <summary>
    /// The error body, populated on failure and <c>null</c> on success.
    /// Modelled after RFC 7807 <c>problem+json</c>.
    /// </summary>
    [JsonPropertyName("problem")]
    public OperationProblem? Problem { get; init; }

    /// <summary>
    /// The exception that caused the operation to fail, if any. Internal-only
    /// — never serialized over the wire.
    /// </summary>
    [JsonIgnore]
    public Exception? Exception { get; init; }

    /// <summary><c>true</c> when <see cref="Status"/> is in the 2xx range.</summary>
    [JsonIgnore]
    public bool IsSuccess => (int)Status is >= 200 and < 300;

    /// <summary><c>true</c> when <see cref="IsSuccess"/> is <c>false</c>.</summary>
    [JsonIgnore]
    public bool IsFailure => !IsSuccess;

    /// <summary>
    /// Wraps this result in a completed <see cref="Task{TResult}"/>.
    /// </summary>
    /// <param name="result">The result to wrap.</param>
    public static implicit operator Task<OperationResult>(OperationResult result)
        => Task.FromResult(result);

    /// <summary>
    /// Produces an <see cref="OperationException"/> that carries this result.
    /// Allows <c>throw result;</c> from any code path.
    /// </summary>
    /// <param name="result">The result to wrap.</param>
    public static implicit operator Exception(OperationResult result)
        => new OperationException(result);

    /// <summary>Throws an <see cref="OperationException"/> if the result is a failure.</summary>
    /// <returns>The current result, for chaining.</returns>
    public OperationResult ThrowIfFailed()
    {
        if (IsFailure)
        {
            throw new OperationException(this);
        }

        return this;
    }

    /// <summary>
    /// Asserts the operation succeeded. Throws <see cref="OperationException"/>
    /// on failure. The sync analogue to a <c>void</c>-returning method call.
    /// </summary>
    public void Unwrap() => ThrowIfFailed();
}
