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

    /// <summary>
    /// Throws an <see cref="OperationException"/> carrying this result if it is
    /// a failure whose status is not in <paramref name="except"/>.
    /// </summary>
    /// <remarks>
    /// Name the list at the call site —
    /// <c>ThrowIfFailed(except: OperationStatus.NotFound)</c> — so it cannot be
    /// read as "throw on NotFound".
    /// </remarks>
    /// <param name="except">Failure statuses to return instead of throwing.</param>
    /// <returns>The current result, for chaining.</returns>
    public OperationResult ThrowIfFailed(params ReadOnlySpan<OperationStatus> except)
    {
        if (IsSuccess)
        {
            return this;
        }

        foreach (OperationStatus excepted in except)
        {
            if (excepted == Status)
            {
                return this;
            }
        }

        throw new OperationException(this);
    }

    /// <summary>
    /// Asserts the operation succeeded. Throws <see cref="OperationException"/>
    /// on failure. The sync analogue to a <c>void</c>-returning method call.
    /// </summary>
    public void Unwrap() => ThrowIfFailed();

    /// <summary>
    /// Returns this result as an <see cref="OperationResult{TValue}"/>: itself
    /// when it already is one, or, for a failure of any other type, a new
    /// result with the same <see cref="Status"/>, <see cref="Problem"/> and
    /// <see cref="Exception"/>.
    /// </summary>
    /// <remarks>
    /// Use it to pass a failure on from code that returns a different result
    /// type, such as a handler forwarding a nested dispatch's failure.
    /// </remarks>
    /// <typeparam name="TValue">The value type the caller expects.</typeparam>
    /// <returns>The result as <see cref="OperationResult{TValue}"/>.</returns>
    /// <exception cref="InvalidOperationException">
    /// The result is a success of another type, so there is no
    /// <typeparamref name="TValue"/> value to carry.
    /// </exception>
    public virtual OperationResult<TValue> WithResult<TValue>()
    {
        if (IsFailure)
        {
            return new OperationResult<TValue>
            {
                Status = Status,
                Problem = Problem,
                Exception = Exception,
            };
        }

        throw new InvalidOperationException(
            $"A successful {DescribeType(GetType())} cannot become {DescribeType(typeof(OperationResult<TValue>))}: "
            + $"it carries no {typeof(TValue).Name} value.");
    }

    private static string DescribeType(Type type)
    {
        if (!type.IsGenericType)
        {
            return type.Name;
        }

        var name = type.Name[..type.Name.IndexOf('`', StringComparison.Ordinal)];
        return $"{name}<{string.Join(", ", type.GetGenericArguments().Select(DescribeType))}>";
    }
}
