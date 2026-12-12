using ArchPillar.Extensions.Operations;

namespace ArchPillar.Extensions.Commands.Internal;

// The failures that mean the dispatch itself is broken, not the command: a
// missing handler, a handler that returned null, or a middleware that ended
// the dispatch without a usable result. Each is a 500; the problem type names
// the symptom (no handler, no result, wrong result type) and the detail names
// the culprit.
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
            + $"the command handler is required: register {TypeNames.Describe(batchHandler.CommandHandlerType)} with AddCommandHandler.";
    }

    public static OperationFailure ResultMissing(Type commandType)
    {
        return Build(
            "command_result_missing",
            $"The dispatch of {commandType.FullName} ended without a result: a middleware returned without calling next "
                + "and without setting CommandContext.Result.");
    }

    public static OperationFailure HandlerReturnedNull(Type commandType, Type handlerType, string method)
    {
        return Build(
            "command_result_missing",
            $"{TypeNames.Describe(handlerType)} returned null from {method} for {commandType.FullName}: "
                + "a handler must return an OperationResult.");
    }

    public static OperationFailure ResultTypeMismatch(Type commandType, Type expected, Type actual)
    {
        return Build(
            "command_result_type_mismatch",
            $"The dispatch of {commandType.FullName} was given {TypeNames.Describe(actual)} where {TypeNames.Describe(expected)} was expected: "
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
}
