using ArchPillar.Extensions.Operations;

namespace ArchPillar.Extensions.Commands.Validation;

/// <summary>
/// Builds <see cref="OperationResult"/> / <see cref="OperationProblem"/>
/// values from an <see cref="IValidationContext"/>'s accumulated entries.
/// </summary>
public static class ValidationContextExtensions
{
    /// <summary>
    /// Folds the accumulated entries into an <see cref="OperationFailure"/>.
    /// The status is the leading error's: <c>401</c> and <c>403</c> win over
    /// every other status; otherwise the smallest status wins, whatever order
    /// the errors were recorded in.
    /// <list type="bullet">
    /// <item><description><b>One error</b> describes the whole failure: the
    /// problem takes its type, detail and extensions, and lists it under its
    /// field when it has one.</description></item>
    /// <item><description><b>A <c>401</c> or <c>403</c></b> discards every
    /// other error: the problem describes the access failure
    /// alone.</description></item>
    /// <item><description><b>Several errors</b> make a generic problem of type
    /// <c>validation</c> that lists every error in
    /// <see cref="OperationProblem.Errors"/>, keyed by field; errors without a
    /// field are listed under the empty key.</description></item>
    /// </list>
    /// </summary>
    /// <param name="context">The validation context with accumulated entries.</param>
    /// <returns>
    /// An <see cref="OperationFailure"/> describing the failure (the
    /// concrete failure type, so callers can rely on the implicit conversion
    /// onto <see cref="OperationResult{TValue}"/>), or <c>null</c> when the
    /// context has no errors.
    /// </returns>
    public static OperationFailure? ToFailureResult(this IValidationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IReadOnlyList<ValidationEntry> entries = context.Entries;
        if (entries.Count == 0)
        {
            return null;
        }

        ValidationEntry lead = Lead(entries);
        return entries.Count == 1 || IsAccessFailure(lead.Error.Status)
            ? FromError(lead)
            : FromErrors(lead.Error.Status, entries);
    }

    // The entry whose status the failure takes; the first recorded among equals.
    private static ValidationEntry Lead(IReadOnlyList<ValidationEntry> entries)
    {
        ValidationEntry lead = entries[0];
        for (var i = 1; i < entries.Count; i++)
        {
            if (Precedes(entries[i].Error.Status, lead.Error.Status))
            {
                lead = entries[i];
            }
        }

        return lead;
    }

    // 401 and 403 win over every other status; otherwise the smaller status wins.
    private static bool Precedes(OperationStatus candidate, OperationStatus current)
    {
        if (IsAccessFailure(candidate) != IsAccessFailure(current))
        {
            return IsAccessFailure(candidate);
        }

        return candidate < current;
    }

    private static bool IsAccessFailure(OperationStatus status)
    {
        return status is OperationStatus.Unauthorized or OperationStatus.Forbidden;
    }

    private static OperationFailure FromError(ValidationEntry entry)
    {
        OperationError error = entry.Error;
        return new OperationFailure
        {
            Status = error.Status,
            Problem = new OperationProblem
            {
                Type       = error.Type,
                Title      = error.Status.Title(),
                Detail     = error.Detail,
                Errors     = entry.Field is null ? null : new Dictionary<string, IReadOnlyList<OperationError>> { [entry.Field] = [error] },
                Extensions = error.Extensions,
            },
        };
    }

    private static OperationFailure FromErrors(OperationStatus status, IReadOnlyList<ValidationEntry> entries)
    {
        var errors = entries
            .GroupBy(entry => entry.Field ?? string.Empty, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, IReadOnlyList<OperationError> (group) => [.. group.Select(entry => entry.Error)], StringComparer.Ordinal);

        return new OperationFailure
        {
            Status = status,
            Problem = new OperationProblem
            {
                Type   = "validation",
                Title  = status.Title(),
                Detail = "One or more validation errors occurred.",
                Errors = errors,
            },
        };
    }
}
