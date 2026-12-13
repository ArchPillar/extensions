using ArchPillar.Extensions.Operations;

namespace Commands.AotSample.Checks;

// The assertions a check makes. Each throws CheckFailedException naming what it
// expected, so a check passes only by reaching its end.
internal static class Expect
{
    public static void That(bool condition, string expectation)
    {
        if (!condition)
        {
            throw new CheckFailedException($"expected {expectation}");
        }
    }

    public static void Status(OperationStatus expected, OperationResult result)
    {
        if (result.Status != expected)
        {
            var detail = result.Problem?.Detail is { } text ? $": {text}" : "";
            throw new CheckFailedException($"expected {expected}, got {result.Status}{detail}");
        }
    }

    public static void Error(OperationResult result, string field, string errorType)
    {
        if (result.Problem?.Errors?.GetValueOrDefault(field)?.Any(error => error.Type == errorType) != true)
        {
            throw new CheckFailedException($"expected a {errorType} error on {field}");
        }
    }

    public static TException Throws<TException>(Action action)
        where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException exception)
        {
            return exception;
        }

        throw new CheckFailedException($"expected {typeof(TException).Name}, but nothing was thrown");
    }

    public static async Task<TException> ThrowsAsync<TException>(Func<Task> action)
        where TException : Exception
    {
        try
        {
            await action();
        }
        catch (TException exception)
        {
            return exception;
        }

        throw new CheckFailedException($"expected {typeof(TException).Name}, but the dispatch returned a result");
    }
}
