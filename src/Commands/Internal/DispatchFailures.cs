using ArchPillar.Extensions.Operations;

namespace ArchPillar.Extensions.Commands.Internal;

// The failures that mean the dispatch itself is broken, not the command: a
// missing handler, or a middleware that ended the dispatch without a usable
// result. Each is a 500 with its own problem type.
internal static class DispatchFailures
{
    public static OperationFailure HandlerMissing(Type commandType, BatchHandlerRegistration? batchHandler)
    {
        var detail = batchHandler is null
            ? $"No command handler is registered for {commandType.FullName}. Register one with AddCommandHandler."
            : CommandHandlerRequired(batchHandler);

        return Build("command_handler_missing", detail);
    }

    // Also the startup validation's message for a batch handler registered alone.
    public static string CommandHandlerRequired(BatchHandlerRegistration batchHandler)
    {
        return $"{batchHandler.CommandType.FullName} has a batch handler but no command handler. The batch handler is optional; "
            + $"the command handler is required: register {Describe(batchHandler.CommandHandlerType)} with AddCommandHandler.";
    }

    public static OperationFailure ResultMissing(Type commandType)
    {
        return Build(
            "command_result_missing",
            $"The dispatch of {commandType.FullName} ended without a result: a middleware returned without calling next "
                + "and without setting CommandContext.Result.");
    }

    public static OperationFailure ResultTypeMismatch(Type commandType, Type expected, Type actual)
    {
        return Build(
            "command_result_type_mismatch",
            $"The dispatch of {commandType.FullName} ended with {Describe(actual)} where {Describe(expected)} was expected: "
                + "a middleware set CommandContext.Result to a result of the wrong type.");
    }

    private static OperationFailure Build(string type, string detail)
    {
        return OperationResult.Failure(
            OperationStatus.InternalServerError,
            type,
            OperationStatus.InternalServerError.Title(),
            detail);
    }

    // A generic type as it reads in C#: OperationResult<IReadOnlyList<Guid>>.
    private static string Describe(Type type)
    {
        if (!type.IsGenericType)
        {
            return type.Name;
        }

        var name = type.Name[..type.Name.IndexOf('`')];
        return $"{name}<{string.Join(", ", type.GetGenericArguments().Select(Describe))}>";
    }
}
