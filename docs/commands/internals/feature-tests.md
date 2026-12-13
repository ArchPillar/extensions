# ArchPillar.Extensions.Commands — Feature-to-test map

This page lists every behaviour the [feature guide](../features.md) promises, the test
that proves it, and the [NativeAOT sample](../../../samples/Commands/Commands.AotSample/Program.cs)
check that exercises it when there is one. A row proved only by its AOT check says why
in its Proved by cell.
`FeatureMapTests` fails when a test or check named here disappears, or when a section of
the feature guide has no rows. A change to the guide or to the tests updates this page in
the same change.

## Command dispatch

| Promise | Proved by | AOT check |
| --- | --- | --- |
| An `ICommand` dispatch returns an `OperationResult` carrying the handler's status | `CommandDispatcherTests.SendAsync_NoResultCommand_ReturnsNoContentAsync`, `CommandDispatcherTests.SendAsync_NoResultHandlerCompletesAsynchronously_ReturnsItsResultAsync` | `no-result dispatch` |
| An `ICommand<TResult>` dispatch returns an `OperationResult<TResult>` carrying the status and the payload | `CommandDispatcherTests.SendAsync_ResultBearingCommand_ReturnsCreatedAsync`, `CommandDispatcherTests.SendAsync_ResultBearingHandlerCompletesAsynchronously_ReturnsItsResultAsync`, `CommandDispatcherTests.SendAsyncOfTResult_HandlerWithoutValidateAsync_HandlesTheCommandAsync` | `typed dispatch`, `nested dispatch` |

### Dispatching a command known only at runtime

| Promise | Proved by | AOT check |
| --- | --- | --- |
| `SendAsync(IDispatchable)` dispatches a command by its runtime type, through the same handler and pipeline as a typed call | `CommandDispatcherTests.SendAsync_ResultBearingCommandAsDispatchable_ReturnsTheHandlersTypedResultAsync`, `CommandDispatcherTests.SendAsync_ResultBearingCommandAsDispatchable_MiddlewareSeesTheTypedResultAsync` | `runtime-typed dispatch` |
| A runtime-typed dispatch runs the same validation as a typed call | `ValidationOrderingTests.UserMiddleware_WrapsValidationOnFailure_TooAsync`, `ValidateDispatchTests.ValidateAsync_InvalidCommand_ReturnsTheSendValidationFailureAsync`, `CommandDispatcherTests.SendAsync_InvalidResultBearingCommandAsDispatchable_ReturnsTheTypedCallsValidationFailureAsync` | — |
| The untyped result of a result-bearing command is still the handler's `OperationResult<TResult>` | `CommandDispatcherTests.SendAsync_ResultBearingCommandAsDispatchable_ReturnsTheHandlersTypedResultAsync` | `runtime-typed dispatch` |
| A command is looked up by its exact runtime type: a record derived from a registered command, without its own handler, fails as `command_handler_missing` | `CommandDispatcherTests.SendAsync_DerivedRecordOfARegisteredCommand_ReturnsHandlerMissingAsync`, `BatchDispatcherTests.SendBatchAsync_BaseTypedListOfDerivedCommands_LooksUpTheDerivedTypeAsync` | — |

## Handlers

| Promise | Proved by | AOT check |
| --- | --- | --- |
| The handler's return value, success or failure, becomes the dispatch outcome | `CommandDispatcherTests.SendAsync_ResultBearingCommand_ReturnsCreatedAsync`, `CommandDispatcherTests.SendAsync_NoResultCommand_ReturnsNoContentAsync`, `DispatchValidationMiddlewareTests.SendAsyncOfTResult_HandlerReturnsFailure_PassesItThroughAsync` | `typed dispatch`, `no-result dispatch` |
| A handler's constructor dependencies are resolved from DI, in the dispatch's scope | `ServiceCollectionExtensionsTests.AddCommands_ScopedUserMiddleware_ResolvesFromTheDispatchScopeAsync`, `ServiceProviderDispatchExtensionsTests.DispatchAsync_UsesAFreshScopePerDispatchAsync` | `typed dispatch` |

### Base classes

| Promise | Proved by | AOT check |
| --- | --- | --- |
| Implementing `ICommandHandler<…>` directly works: the handler runs without declaring `ValidateAsync` | `CommandDispatcherTests.SendAsync_HandlerWithoutValidateAsync_HandlesTheCommandAsync`, `CommandDispatcherTests.SendAsyncOfTResult_HandlerWithoutValidateAsync_HandlesTheCommandAsync` | `exception becomes a 500` |
| The status factories (`Ok`, `Created`, `Accepted`, `NoContent`, `NotModified`, `NotFound`, `Conflict`, `Unauthorized`, `Forbidden`, `BadRequest`) produce their status | `CommandHandlerBaseTests.SendAsync_HandlerUsesABaseHelper_ReturnsItsStatusAsync`, `CommandHandlerBaseTests.SendAsyncOfTResult_HandlerUsesABaseHelper_ReturnsItsStatusAsync`, `CommandDispatcherTests.SendAsync_ResultBearingCommand_ReturnsCreatedAsync`, `BatchDispatcherTests.SendBatchAsync_ItemByItem_AllItemsCreated_ReturnsCreatedAsync`, `CommandDispatcherTests.SendAsync_NoResultCommand_ReturnsNoContentAsync`, `CommandTelemetryMiddlewareTests.SendAsync_HandlerReturnsNotModified_LeavesTheSpanStatusUnsetAsync`, `BatchDispatcherTests.SendBatchAsync_ItemByItem_HandlerFailureCarriesItsIndexAsync`, `BatchDispatcherTests.SendBatchAsyncOfTResult_ItemByItem_ReturnsValuesInOrderAsync` | `typed dispatch`, `no-result dispatch` |
| The failure factories convert implicitly to the typed result, so a typed handler can `return Conflict(...)` | `CommandHandlerBaseTests.SendAsyncOfTResult_HandlerUsesABaseHelper_ReturnsItsStatusAsync`, `BatchDispatcherTests.SendBatchAsyncOfTResult_ItemByItem_HandlerFailureCarriesItsIndexAsync`, `DispatchValidationMiddlewareTests.SendAsyncOfTResult_HandlerReturnsFailure_PassesItThroughAsync` | — |
| The `Ensure*` helpers (`EnsureFound`, `Ensure`, `EnsureAuthorized`, `EnsureNoConflict`) throw an `OperationException` carrying their status, and the dispatch returns that status | `CommandHandlerBaseTests.SendAsync_HandlerUsesABaseHelper_ReturnsItsStatusAsync`, `CommandHandlerBaseTests.SendAsyncOfTResult_HandlerUsesABaseHelper_ReturnsItsStatusAsync`, `CommandDispatcherTests.SendAsync_HandlerThrowsOperationException_UnwrapsResultAsync` | `operation exception gives back its failure` |
| The base classes leave `ValidateAsync` abstract, so a subclass must implement it | `CommandHandlerBaseTests.ValidateAsync_DeclaredByTheBaseClasses_IsAbstract` | — |

## Validation

| Promise | Proved by | AOT check |
| --- | --- | --- |
| The router calls the handler's `ValidateAsync` immediately before `HandleAsync`, on the same handler | `ValidationOrderingTests.UserMiddleware_WrapsValidationAndHandlerAsync`, `CommandDispatcherTests.SendAsync_TransientHandler_ValidatesAndHandlesWithOneInstanceAsync` | — |
| When any entry was added, the handler is skipped | `ValidationOrderingTests.UserMiddleware_WrapsValidationOnFailure_TooAsync`, `ValidateDispatchTests.ValidateAsync_InvalidCommand_ReturnsTheSendValidationFailureAsync` | — |
| The accumulated errors become a failed `OperationResult` whose `Problem.Errors` is keyed by field name | `CommandDispatcherTests.SendAsync_ValidationFails_ReturnsBadRequestAsync`, `CommandDispatcherTests.SendAsync_NestedDispatchFails_ReturnsTheNestedFailureAsync` | `validation failure` |
| The helpers chain: each returns the context, and every failed check adds its entry | `ValidationExtensionsTests.Chained_AccumulatesAllErrors` | `validation failure` |
| `NotNull` / `NotEmpty` / `NotBlank` record a `BadRequest` error under the captured field | `ValidationExtensionsTests.NotNull_NullValue_AddsRequiredError`, `ValidationExtensionsTests.NotEmpty_EmptyString_AddsRequiredError`, `ValidationExtensionsTests.NotEmpty_EmptyCollection_AddsRequiredError`, `ValidationExtensionsTests.NotBlank_Whitespace_AddsBlankError`, `BatchDispatcherTests.SendBatchAsync_ItemByItem_KeysFieldErrorsByIndexAsync` | `validation failure` |
| `Range` / `MaxLength` / `MinLength` / `Matches` record a `BadRequest` error under the captured field and populate `Extensions` (`min`/`max`/`actual`/`length`/`pattern`) | `ValidationExtensionsTests.Range_OutOfRange_AddsOutOfRangeErrorWithExtensions`, `ValidationExtensionsTests.MinLength_TooShort_AddsTooShortErrorWithExtensions`, `ValidationExtensionsTests.MaxLength_TooLong_AddsTooLongError`, `ValidationExtensionsTests.Matches_NotMatching_AddsInvalidFormatError` | `validation failure` |
| `Exists<T>` records a top-level `NotFound` error | `ValidationExtensionsTests.Exists_NullEntity_AddsNotFoundTopLevelError` | — |
| Alone, a top-level error's message becomes the problem's `Type`/`Detail` | `ValidationContextExtensionsTests.ToFailureResult_FieldlessError_PromotesItsTypeAndDetail` | — |
| `Authenticate` records a top-level `Unauthorized` error | `ValidationExtensionsTests.Authenticate_FalseCondition_HasNoExtensions` | — |
| `Authorize` records a top-level `Forbidden` error | `ValidationExtensionsTests.Authorize_FalseCondition_AddsForbiddenTopLevelError`, `ValidationExtensionsTests.Authorize_FalseCondition_UsesFixedDetail` | — |
| `Conflict` records a top-level `Conflict` error | `ValidationExtensionsTests.Conflict_FalseCondition_HasNoExtensions` | — |
| `Must` records a `BadRequest` error, with an optional field | `ValidationExtensionsTests.Must_FalseCondition_AddsBadRequest` | — |
| `Require` records an error with the caller's status, with an optional field | `ValidationContextExtensionsTests.ToFailureResult_FieldlessError_PromotesItsTypeAndDetail`, `ValidationContextExtensionsTests.ToFailureResult_OnlyGone_ReturnsGone` | — |

### Automatic field-name capture

| Promise | Proved by | AOT check |
| --- | --- | --- |
| A shape helper records the field as the expression of its first argument (`command.Customer`) | `ValidationExtensionsTests.NotNull_NullValue_AddsRequiredError`, `CommandDispatcherTests.SendAsync_NestedDispatchFails_ReturnsTheNestedFailureAsync`, `BatchDispatcherTests.SendBatchAsync_ItemByItem_KeysFieldErrorsByIndexAsync` | `validation failure` |
| Passing `field:` records that label instead | — (an xUnit test needs a Sonar S3236 suppression in the test project) | `batch validation by the batch handler` |

### Status precedence

| Promise | Proved by | AOT check |
| --- | --- | --- |
| `401` and `403` win; otherwise the smallest status wins, whatever order the errors were recorded in | `ValidationContextExtensionsTests.ToFailureResult_TwoErrors_TakeTheLeadingStatusInEitherOrder`, `ValidationContextExtensionsTests.ToFailureResult_OnlyUnprocessableEntityErrors_Returns422` | — |
| One error: its status, its type and detail, listed under its field when it has one | `ValidationContextExtensionsTests.ToFailureResult_SingleFieldError_TakesItsTypeAndDetailAndListsIt`, `ValidationContextExtensionsTests.ToFailureResult_FieldlessError_PromotesItsTypeAndDetail`, `ValidationContextExtensionsTests.ToFailureResult_OnlyGone_ReturnsGone`, `BatchDispatcherTests.SendBatchAsync_ItemByItem_KeysFieldlessErrorsByIndexAloneAsync` | — |
| A `401` or `403` among other errors: that status, with the access error alone | `ValidationContextExtensionsTests.ToFailureResult_AccessFailure_DiscardsTheOtherErrors` | — |
| Several errors: the smallest status, type `validation`, "One or more validation errors occurred.", every error in `errors` by field (`""` for errors without one) | `ValidationContextExtensionsTests.ToFailureResult_SeveralErrors_StatesAGenericProblemListingEveryError` | `validation failure` |
| Recording a validation error with a status below `400` throws `ArgumentException` | `ValidationContextTests.AddError_NotAnErrorStatus_Throws`, `BatchDispatcherTests.SendBatchAsync_ItemValidatorRecordsASuccessStatus_ReturnsInternalServerErrorAsync` | — |
| Validation runs inside the router, so a middleware wrapping the dispatch wraps both the validation read and the handler write | `ValidationOrderingTests.UserMiddleware_WrapsValidationAndHandlerAsync`, `ValidationOrderingTests.UserMiddleware_WrapsValidationOnFailure_TooAsync` | — |

## Validate without handling

| Promise | Proved by | AOT check |
| --- | --- | --- |
| `ValidateAsync` returns `Ok` for a valid command, and no handler handles it | `ValidateDispatchTests.ValidateAsync_ValidCommand_ReturnsOkWithoutHandlingAsync` | `validate only` |
| For a command `SendAsync` would reject, `ValidateAsync` returns the same failure, and no handler handles it | `ValidateDispatchTests.ValidateAsync_InvalidCommand_ReturnsTheSendValidationFailureAsync`, `ValidateDispatchTests.ValidateAsync_UnregisteredCommand_ReturnsHandlerMissingAsync`, `ValidateDispatchTests.ValidateAsync_ValidatorThrowsOperationException_ReturnsItsFailureAsync`, `ValidateDispatchTests.ValidateAsync_ValidatorThrows_ReturnsInternalServerErrorAsync` | `validate only` |
| The result is a plain `OperationResult`, whatever the command's result type | `ValidateDispatchTests.ValidateAsync_ResultBearingCommand_ReturnsPlainOkAsync`, `ValidateDispatchTests.ValidateBatchAsync_WithoutBatchHandlerAllValid_ReturnsPlainOkWithoutHandlingAsync`, `ValidateDispatchTests.ValidateBatchAsync_WithBatchHandlerAllValid_ReturnsPlainOkWithoutHandlingAsync` | — |
| `ValidateBatchAsync` validates through the batch handler's `ValidateAsync` when one is registered | `ValidateDispatchTests.ValidateBatchAsync_WithBatchHandlerAllValid_ReturnsPlainOkWithoutHandlingAsync`, `ValidateDispatchTests.ValidateBatchAsync_WithBatchHandlerInvalid_ReturnsItsFailureAsync` | `batch validation by the batch handler` |
| Without a batch handler, `ValidateBatchAsync` validates every item, with errors keyed by index, and handles none | `ValidateDispatchTests.ValidateBatchAsync_WithoutBatchHandler_ReturnsIndexKeyedErrorsAndHandlesNoneAsync`, `ValidateDispatchTests.ValidateBatchAsync_DispatchableList_ValidatesByTheItemsRuntimeTypeAsync` | `batch validation item by item` |
| An empty batch is valid: `Ok`, without a handler lookup | `ValidateDispatchTests.ValidateBatchAsync_Empty_ReturnsPlainOkWithoutRunningMiddlewaresAsync`, `ValidateDispatchTests.ValidateBatchAsync_EmptyBatchWithoutHandler_ReturnsOkAsync` | — |
| Your middlewares run on a validate-only dispatch, and `context.IsValidateOnly` is `true` there (`false` for `SendAsync`) | `ValidateDispatchTests.ValidateAsync_UserMiddleware_SeesIsValidateOnlyAsync` | — |
| A valid result is a snapshot: a later `SendAsync` validates again, against the state at that time | `ValidateDispatchTests.SendAsync_StateChangedAfterValidating_ValidatesAgainAndFailsAsync` | — |

## Cross-cutting middleware

| Promise | Proved by | AOT check |
| --- | --- | --- |
| A middleware registered with `AddPipelineMiddleware<CommandContext, TMiddleware>()` joins the shared `Pipeline<CommandContext>` and runs on a dispatch | `ServiceCollectionExtensionsTests.AddCommands_RegistersDispatcher_AndPipeline`, `ValidationOrderingTests.UserMiddleware_WrapsValidationAndHandlerAsync` | `custom middleware` |
| A middleware registered once applies to every command type | `ServiceCollectionExtensionsTests.AddCommands_MiddlewareRegisteredOnce_RunsForEveryCommandTypeAsync` | — |
| Your middlewares run after the built-in ones, whether registered before or after `AddCommands()` | `ServiceCollectionExtensionsTests.AddCommands_MiddlewareRegisteredBefore_RunsInsideTheSpanAsync`, `ServiceCollectionExtensionsTests.AddCommands_MiddlewareRegisteredBefore_HasItsExceptionTurnedIntoAResultAsync`, `DispatchValidationMiddlewareTests.SendAsync_NoHandlerRegistered_SkipsUserMiddlewaresAsync` | — |
| Your middlewares run in the order you register them, the first registered outermost | `ServiceCollectionExtensionsTests.AddCommands_TwoMiddlewares_RunInRegistrationOrderFirstOutermostAsync`, `DispatchValidationMiddlewareTests.SendAsyncOfTResult_InnerMiddlewareSetsWrongTypedSuccess_OuterMiddlewareRollsBackAsync` | — |
| Your middlewares wrap the router, and therefore both validation and the handler | `ValidationOrderingTests.UserMiddleware_WrapsValidationAndHandlerAsync`, `ValidationOrderingTests.UserMiddleware_WrapsValidationOnFailure_TooAsync` | — |
| A middleware can target one command type through `context.CommandType` or `context.Command` | `CommandContextTests.CommandAndCommandType_SeenByAMiddleware_AreTheDispatchedCommandAsync` | `custom middleware` |
| A retry middleware can call `next` again after an exception, and the second run's result stands | `DispatchValidationMiddlewareTests.SendAsync_RetryMiddlewareCallsNextTwice_ReturnsTheSecondResultAsync` | — |
| `CommandContext.Validation` belongs to the dispatch and keeps its errors across `next()` calls | `DispatchValidationMiddlewareTests.SendAsync_RetryAfterAValidationFailure_KeepsTheErrorsAndSkipsTheHandlerAsync` | — |
| A command dispatched from a handler runs through the pipeline again, so a transaction middleware sees the nested dispatch | `DispatchValidationMiddlewareTests.SendAsync_HandlerDispatchesNestedCommand_RunsTheUserMiddlewaresForBothAsync`, `DispatchValidationMiddlewareTests.SendAsync_HandlerDispatchesNestedCommand_BothSucceedWithTheirOwnSpansAsync`, `CommandTelemetryMiddlewareTests.SendAsync_NestedDispatch_RecordsOneMeasurementPerDispatchAsync` | — |
| Calling `AddPipeline<CommandContext, …>()` after `AddCommands()` replaces the command pipeline and drops the built-in middlewares | `ServiceCollectionExtensionsTests.AddPipeline_AfterAddCommands_DropsTheBuiltInMiddlewaresAsync` | — |

## Result transport and exceptions

| Promise | Proved by | AOT check |
| --- | --- | --- |
| A handler can return a failure or throw it, with the same outcome to the caller | `CommandHandlerBaseTests.SendAsync_HandlerUsesABaseHelper_ReturnsItsStatusAsync`, `CommandHandlerBaseTests.SendAsyncOfTResult_HandlerUsesABaseHelper_ReturnsItsStatusAsync` | `operation exception gives back its failure` |
| An `OperationException` carrying a failure (`EnsureFound`, `Ensure`, `Unwrap()`, `throw OperationResult.NotFound(...)`) yields that failure, with the `Problem` body intact | `DispatchValidationMiddlewareTests.SendAsyncOfTResult_HandlerThrowsOperationExceptionWithOtherTypedResult_ReturnsThatFailureAsync`, `CommandDispatcherTests.SendAsync_HandlerThrowsOperationException_UnwrapsResultAsync`, `ValidateDispatchTests.ValidateAsync_ValidatorThrowsOperationException_ReturnsItsFailureAsync`, `CommandHandlerBaseTests.SendAsync_HandlerUsesABaseHelper_ReturnsItsStatusAsync` | `operation exception gives back its failure` |
| The `OperationException` may come from a result of another type (a nested dispatch's `OperationResult<TOther>`); the caller still gets its status and problem | `DispatchValidationMiddlewareTests.SendAsyncOfTResult_HandlerThrowsOperationExceptionWithOtherTypedResult_ReturnsThatFailureAsync`, `CommandDispatcherTests.SendAsync_NestedDispatchFails_ReturnsTheNestedFailureAsync` | — |
| An `OperationCanceledException` from cancelling the dispatch is re-thrown unchanged | `DispatchValidationMiddlewareTests.SendAsync_DispatchCancelled_PropagatesTheCancellationAsync`, `CommandDispatcherTests.SendAsync_ResultBearingHandlerCancelledByTheDispatch_PropagatesAsync` | `cancellation propagates` |
| An `OperationCanceledException` the dispatch did not ask for (an `HttpClient` timeout) is a 500 | `DispatchValidationMiddlewareTests.SendAsync_HandlerTimesOut_ReturnsInternalServerErrorAsync` | — |
| Any other exception becomes `OperationResult.Failed(ex)`: status 500 with the exception captured | `CommandDispatcherTests.SendAsync_HandlerThrows_ReturnsInternalServerErrorAsync`, `CommandDispatcherTests.SendAsync_ResultBearingHandlerFaultsAsynchronously_ReturnsInternalServerErrorAsync`, `ServiceCollectionExtensionsTests.AddCommands_MiddlewareRegisteredBefore_HasItsExceptionTurnedIntoAResultAsync`, `ValidateDispatchTests.ValidateAsync_ValidatorThrows_ReturnsInternalServerErrorAsync`, `BatchDispatcherTests.SendBatchAsync_ItemValidatorThrows_ReturnsTheUnhandledExceptionFailureAsync` | `exception becomes a 500` |
| An `OperationException` carrying a success is handled like any other exception: a 500 | `DispatchValidationMiddlewareTests.SendAsync_OperationExceptionWithSuccessResult_IsAnUnhandledExceptionAsync` | — |
| The 500's `Problem.Detail` is the exception's message | `CommandDispatcherTests.SendAsync_HandlerThrows_ReturnsInternalServerErrorAsync` | — |
| A middleware can end a dispatch early by setting `CommandContext.Result` without calling `next`; any failure is accepted | `DispatchValidationMiddlewareTests.SendAsyncOfTResult_MiddlewareShortCircuitsWithFailure_PassesItThroughAsync`, `DispatchValidationMiddlewareTests.SendAsyncOfTResult_MiddlewareSetsPlainFailureResult_PassesItThroughAsync` | — |
| A short-circuit success of the command's result type reaches the caller | `DispatchValidationMiddlewareTests.SendAsyncOfTResult_MiddlewareSetsTypedSuccess_PassesItThroughAsync`, `DispatchValidationMiddlewareTests.SendBatchAsyncOfTResult_MiddlewareSetsTypedSuccess_PassesItThroughAsync` | — |

### When the dispatch itself is broken

| Promise | Proved by | AOT check |
| --- | --- | --- |
| No command handler registered: a 500 with problem type `command_handler_missing`, naming the command type | `DispatchValidationMiddlewareTests.SendAsync_NoHandlerRegistered_ReturnsHandlerMissingAsync`, `ValidateDispatchTests.ValidateAsync_UnregisteredCommand_ReturnsHandlerMissingAsync` | `missing handler` |
| For a missing handler your middlewares do not run, so no transaction is opened | `DispatchValidationMiddlewareTests.SendAsync_NoHandlerRegistered_SkipsUserMiddlewaresAsync` | — |
| When only a batch handler is registered, the detail says the command handler is still required | `DispatchValidationMiddlewareTests.SendAsync_OnlyBatchHandlerRegistered_SaysTheCommandHandlerIsRequiredAsync`, `DispatchValidationMiddlewareTests.SendBatchAsync_OnlyBatchHandlerRegistered_SaysTheCommandHandlerIsRequiredAsync`, `DispatchValidationMiddlewareTests.SendBatchAsyncOfTResult_OnlyBatchHandlerRegistered_NamesTheResultBearingCommandHandlerAsync` | — |
| A middleware that returns without calling `next` and without setting `Result` gives a 500 `command_result_missing` | `DispatchValidationMiddlewareTests.SendAsync_MiddlewareEndsWithoutResult_ReturnsResultMissingAsync` | — |
| A handler that returns `null` gives a 500 `command_result_missing` whose detail names the handler | `CommandDispatcherTests.SendAsync_HandlerReturnsNull_ReturnsResultMissingNamingTheHandlerAsync`, `CommandDispatcherTests.SendAsyncOfTResult_HandlerReturnsNull_ReturnsResultMissingNamingTheHandlerAsync`, `BatchDispatcherTests.SendBatchAsync_BatchHandlerReturnsNull_ReturnsResultMissingNamingTheHandlerAsync`, `CommandDispatcherTests.SendAsync_HandlerReturnsNull_WrappingMiddlewareSeesTheFailureAsync` | — |
| For an item of a batch, the `command_result_missing` failure carries the item's `index` | `BatchDispatcherTests.SendBatchAsync_ItemByItem_HandlerReturnsNull_ReturnsResultMissingWithIndexAsync` | — |
| A middleware that sets `Result` to a success of the wrong type gives a 500 `command_result_type_mismatch` | `DispatchValidationMiddlewareTests.SendAsyncOfTResult_MiddlewareSetsUntypedResult_ReturnsResultTypeMismatchAsync`, `DispatchValidationMiddlewareTests.SendBatchAsyncOfTResult_MiddlewareSetsWrongResult_ReturnsResultTypeMismatchAsync`, `DispatchValidationMiddlewareTests.SendAsyncOfTResult_MismatchOnAResultNestedInAGenericType_NamesItAsync` | — |
| The wrong-type setter throws at once, so a wrapping transaction middleware rolls back | `DispatchValidationMiddlewareTests.SendAsyncOfTResult_InnerMiddlewareSetsWrongTypedSuccess_OuterMiddlewareRollsBackAsync` | — |
| A command type that was never registered is invisible to startup validation and surfaces only at dispatch, as `command_handler_missing` | `ServiceCollectionExtensionsTests.ValidateCommandRegistrations_NoHandlers_Passes`, `DispatchValidationMiddlewareTests.SendAsync_NoHandlerRegistered_ReturnsHandlerMissingAsync` | — |

## Batch handling

| Promise | Proved by | AOT check |
| --- | --- | --- |
| The whole batch flows through the pipeline as a single dispatch: your middlewares run once and see the whole list | `BatchDispatcherTests.SendBatchAsync_BatchHandlerRegistered_RunsThroughPipelineOnceAsync`, `BatchDispatcherTests.SendBatchAsync_NoBatchHandler_RunsThroughPipelineOnceWithBatchContextAsync` | — |
| The batch's activity records `command.batch.size` once | `CommandTelemetryMiddlewareTests.SendBatchAsync_TagsTheSpanWithTheBatchSizeAsync` | — |
| `SendBatchAsync` copies the list before the dispatch starts, so changing the list afterwards cannot affect it | `BatchDispatcherTests.SendBatchAsync_BatchHandler_ReceivesACopyOfTheCallersListAsync` | — |
| A `null` item throws `ArgumentNullException` | `BatchDispatcherTests.SendBatchAsync_NullItem_ThrowsBeforeReturningATask`, `BatchDispatcherTests.SendBatchAsyncOfTResult_NullItem_ThrowsBeforeReturningATask` | — |
| A batch carries the command type its items share at runtime, so a list of `IDispatchable` dispatches like a typed list | `BatchDispatcherTests.SendBatchAsync_DispatchableList_DispatchesByTheItemsRuntimeTypeAsync`, `BatchDispatcherTests.SendBatchAsync_DispatchableListWithBatchHandler_GivesTheHandlerTypedCommandsAsync`, `BatchDispatcherTests.SendBatchAsync_BaseTypedListOfDerivedCommands_LooksUpTheDerivedTypeAsync` | `runtime-typed batch` |
| An `IDispatchable` batch returns an untyped result that, for a result-bearing command, is the typed list result | `BatchDispatcherTests.SendBatchAsync_ResultBearingDispatchableList_ReturnsTheTypedListAsync` | — |
| Items of different types throw `ArgumentException` at the call | `BatchDispatcherTests.SendBatchAsync_MixedCommandTypes_ThrowsBeforeReturningATask` | — |
| An empty batch, typed or of `IDispatchable`, returns `NotModified` before any handler lookup, so it needs no handler | `BatchDispatcherTests.SendBatchAsync_EmptyBatch_ReturnsNotModifiedAsync`, `BatchDispatcherTests.SendBatchAsync_EmptyBatchWithoutHandler_ReturnsNotModifiedAsync`, `BatchDispatcherTests.SendBatchAsync_EmptyBatchWithBatchHandler_DoesNotCallItAsync`, `BatchDispatcherTests.SendBatchAsync_EmptyDispatchableList_ReturnsNotModifiedAsync` | — |
| The result-bearing form answers an empty batch with `NotModified` and an empty list | `BatchDispatcherTests.SendBatchAsyncOfTResult_EmptyBatch_ReturnsNotModifiedWithEmptyListAsync`, `BatchDispatcherTests.SendBatchAsyncOfTResult_EmptyBatchWithoutHandler_ReturnsNotModifiedWithEmptyListAsync` | — |
| For an empty batch no middleware runs and no span is recorded | `BatchDispatcherTests.SendBatchAsync_EmptyBatch_RunsNoMiddlewareAndRecordsNoSpanAsync` | — |
| The untyped `SendBatchAsync` answers an empty batch of a result-bearing command with a plain `NotModified` | `BatchDispatcherTests.SendBatchAsync_EmptyResultBearingBatchUntyped_ReturnsPlainNotModifiedAsync` | — |

### With a registered batch handler

| Promise | Proved by | AOT check |
| --- | --- | --- |
| A registered batch handler receives the whole list, and its return value is what the caller sees | `BatchDispatcherTests.SendBatchAsync_BatchHandlerRegistered_AllValid_RunsHandlerOnFullListAsync`, `BatchDispatcherTests.SendBatchAsyncOfTResult_BatchHandler_ReturnsItsResultAsync` | `batch with a batch handler` |
| On this path the per-command handler is not consulted, for validation or for handling | `BatchDispatcherTests.SendBatchAsyncOfTResult_BatchHandler_ReturnsItsResultAsync`, `BatchDispatcherTests.SendBatchAsync_BatchHandlerRegistered_ValidationFails_HandlerNotInvokedAsync` | `batch with a batch handler` |
| Validation is all-or-nothing: if any entry was added, `HandleBatchAsync` is not invoked and the call returns the validation failure | `BatchDispatcherTests.SendBatchAsync_BatchHandlerRegistered_ValidationFails_HandlerNotInvokedAsync` | — |

### Without a batch handler

| Promise | Proved by | AOT check |
| --- | --- | --- |
| Without a batch handler, the router runs the per-command handler for each item | `BatchDispatcherTests.SendBatchAsync_DispatchableList_DispatchesByTheItemsRuntimeTypeAsync`, `BatchDispatcherTests.SendBatchAsyncOfTResult_ItemByItem_ReturnsValuesInOrderAsync` | `batch item by item`, `batch item by item with results` |
| Every item is validated before any is handled, and any error stops the batch before an item is handled | `BatchDispatcherTests.SendBatchAsync_ItemByItem_ValidatesEveryItemBeforeHandlingAnyAsync`, `BatchDispatcherTests.SendBatchAsync_ItemValidatorThrows_ReturnsTheUnhandledExceptionFailureAsync` | — |
| Each item's errors are keyed by its index: `[1].command.Customer`, or `[1]` for an error with no field | `BatchDispatcherTests.SendBatchAsync_ItemByItem_KeysFieldErrorsByIndexAsync`, `BatchDispatcherTests.SendBatchAsync_ItemByItem_KeysFieldlessErrorsByIndexAloneAsync`, `BatchDispatcherTests.SendBatchAsync_ItemByItem_ExposesTheErrorsOnContextValidationAsync` | `batch validation item by item` |
| Each item's validator sees only its own errors | `BatchDispatcherTests.SendBatchAsync_ItemByItem_EachValidatorSeesOnlyItsOwnErrorsAsync` | — |
| Handling stops at the first failure, which carries an `index` extension in its `Problem` naming the failed item | `BatchDispatcherTests.SendBatchAsync_ItemByItem_HandlerFailureCarriesItsIndexAsync`, `BatchDispatcherTests.SendBatchAsyncOfTResult_ItemByItem_HandlerFailureCarriesItsIndexAsync`, `BatchDispatcherTests.SendBatchAsync_ItemByItem_HandlerFailureWithoutProblem_GetsOneWithItsIndexAsync`, `BatchDispatcherTests.SendBatchAsync_ItemByItem_HandlerFailureWithExtensions_KeepsThemAndSetsTheIndexAsync` | — |
| Items handled before the failure are not rolled back by the library | `BatchDispatcherTests.SendBatchAsync_ItemByItem_HandlerFailureCarriesItsIndexAsync` | — |
| On full success the status is the one every item returned, or `Ok` when they differ | `BatchDispatcherTests.SendBatchAsync_ItemByItem_AllItemsCreated_ReturnsCreatedAsync`, `BatchDispatcherTests.SendBatchAsync_ItemByItem_MixedStatuses_ReturnsOkAsync`, `BatchDispatcherTests.SendBatchAsyncOfTResult_ItemByItem_AllItemsCreated_ReturnsCreatedAsync`, `BatchDispatcherTests.SendBatchAsync_AllItemsNotModified_ReturnsNotModifiedAsync` | `batch item by item`, `batch item by item with results` |
| The result-bearing form carries every item's value in input order | `BatchDispatcherTests.SendBatchAsyncOfTResult_ItemByItem_ReturnsValuesInOrderAsync`, `BatchDispatcherTests.SendBatchAsync_ResultBearingDispatchableList_ReturnsTheTypedListAsync` | `batch item by item with results` |

## Telemetry

| Promise | Proved by | AOT check |
| --- | --- | --- |
| `AddCommands()` registers the telemetry middleware: every dispatch gets a span on the Commands-owned `ActivitySource`, named `CommandTelemetry.Name` (`"ArchPillar.Extensions.Commands"`) | `CommandTelemetryMiddlewareTests.Dispatch_WithListener_StartsActivityForCommandAsync`, `CommandTelemetryTests.Constants_NamedByTheFeatureGuide_AreItsLiterals` | `telemetry: span` |
| Every dispatch records a duration on the `Meter` named `CommandTelemetry.Name`, from the container's `IMeterFactory` | `CommandTelemetryMiddlewareTests.SendAsync_RecordsTheDurationTaggedWithTypeStatusAndKindAsync`, `CommandInstrumentationTests.RecordEnded_TwoHosts_MeasuresOnlyOnTheDispatchingHostsMeterAsync` | `telemetry: duration` |
| The log lines are written in the logger category `CommandTelemetry.Name` | `CommandTelemetryMiddlewareTests.SendAsync_DebugEnabled_LogsTheDispatchWithItsStatusAsync` | `telemetry: logs` |
| The telemetry middleware runs first, so it sees every dispatch's final result, a broken dispatch and a middleware's exception included | `ServiceCollectionExtensionsTests.AddCommands_MiddlewareRegisteredBefore_RunsInsideTheSpanAsync`, `CommandTelemetryMiddlewareTests.SendAsync_MissingHandler_RecordsAnErrorSpanNamedAfterTheCommandAsync`, `CommandTelemetryMiddlewareTests.SendAsync_MiddlewareThrowsBeforeNext_LogsTheExceptionOnceAtErrorAsync` | — |
| Telemetry never changes the result | `CommandTelemetryMiddlewareTests.SendAsync_WithAndWithoutListeners_ReturnsTheSameResultAsync`, `CommandTelemetryMiddlewareTests.SendAsync_HandlerReturnsNotModified_LeavesTheSpanStatusUnsetAsync` | — |
| `AddCommands()` needs an `ILoggerFactory` and an `IMeterFactory`: without one, building the provider with `ValidateOnBuild` fails, naming it | `ServiceCollectionExtensionsTests.AddCommands_WithoutLogging_FailsToBuildNamingTheLoggerFactory`, `ServiceCollectionExtensionsTests.AddCommands_WithoutMetrics_FailsToBuildNamingTheMeterFactory` | — |

### Traces

| Promise | Proved by | AOT check |
| --- | --- | --- |
| A subscriber to the Commands source gets command dispatches without other pipelines' activities | `CommandTelemetryMiddlewareTests.ActivitySource_HostWithAnotherTracedPipeline_CarriesOnlyCommandDispatchesAsync` | — |
| Each activity is named `Commands.<CommandTypeName>`, after the command's runtime type | `CommandTelemetryMiddlewareTests.Dispatch_WithListener_StartsActivityForCommandAsync`, `CommandTelemetryMiddlewareTests.SendAsync_TwoDispatches_ReuseTheSpanNameAsync`, `CommandTelemetryMiddlewareTests.SendBatchAsync_DispatchableList_NamesTheSpanAfterTheItemsTypeAsync`, `CommandTelemetryMiddlewareTests.SendAsync_MissingHandler_RecordsAnErrorSpanNamedAfterTheCommandAsync` | — |
| Each activity carries a `command.type` tag with the command's full type name | `CommandTelemetryMiddlewareTests.Dispatch_WithListener_StartsActivityForCommandAsync`, `CommandActivityRecorderTests.For_RecordsOnlyTheRequestedCommandTypeAsync`, `CommandTelemetryTests.Constants_NamedByTheFeatureGuide_AreItsLiterals` | `telemetry: span` |
| A batch's activity carries `command.batch.size` | `CommandTelemetryMiddlewareTests.SendBatchAsync_TagsTheSpanWithTheBatchSizeAsync`, `CommandTelemetryTests.Constants_NamedByTheFeatureGuide_AreItsLiterals` | — |
| A validate-only dispatch's activity carries `command.validate_only` = `true`; a `SendAsync` activity does not | `CommandTelemetryMiddlewareTests.ValidateAsync_TagsTheSpanValidateOnlyAsync`, `CommandTelemetryTests.Constants_NamedByTheFeatureGuide_AreItsLiterals` | — |
| A failed dispatch (a throw dispatch validation absorbs, a broken dispatch, a failure the router writes) marks the activity `Error`, with the failure detail and a `command.status` tag | `CommandTelemetryMiddlewareTests.Dispatch_HandlerReturnsFailure_ActivityRecordsErrorStatusAsync`, `CommandTelemetryMiddlewareTests.Dispatch_HandlerThrowsOperationException_ActivityRecordsErrorStatusAsync`, `CommandTelemetryMiddlewareTests.SendAsync_MissingHandler_RecordsAnErrorSpanNamedAfterTheCommandAsync`, `DispatchValidationMiddlewareTests.SendAsync_NoHandlerRegistered_IsRecordedOnTheSpanAsync`, `CommandTelemetryTests.Constants_NamedByTheFeatureGuide_AreItsLiterals` | — |
| A failure that carries an exception adds an `exception` event with its type, message and stack trace | `CommandTelemetryMiddlewareTests.SendAsync_HandlerThrows_RecordsTheExceptionOnTheSpanAsync` | — |
| A command dispatched from inside a handler gets its own activity, a child of the outer one | `DispatchValidationMiddlewareTests.SendAsync_HandlerDispatchesNestedCommand_BothSucceedWithTheirOwnSpansAsync` | — |

### Metrics

| Promise | Proved by | AOT check |
| --- | --- | --- |
| Every dispatch, a nested one included, records one duration in seconds on the `archpillar.commands.dispatch.duration` histogram (`CommandTelemetry.DispatchDuration`) | `CommandTelemetryMiddlewareTests.SendAsync_RecordsTheDurationTaggedWithTypeStatusAndKindAsync`, `CommandTelemetryMiddlewareTests.DispatchDuration_IsInSecondsWithRequestDurationBucketsAsync`, `CommandTelemetryMiddlewareTests.SendAsync_NestedDispatch_RecordsOneMeasurementPerDispatchAsync`, `CommandTelemetryTests.Constants_NamedByTheFeatureGuide_AreItsLiterals` | `telemetry: duration` |
| A batch is one measurement | `CommandTelemetryMiddlewareTests.SendBatchAsync_RecordsOneMeasurementTaggedAsABatchAsync` | — |
| The `command.type` tag is the full name of the command's runtime type | `CommandTelemetryMiddlewareTests.SendAsync_RecordsTheDurationTaggedWithTypeStatusAndKindAsync`, `CommandTelemetryTests.Constants_NamedByTheFeatureGuide_AreItsLiterals` | `telemetry: duration` |
| The `command.status` tag is the result's status as its number | `CommandTelemetryMiddlewareTests.SendAsync_RecordsTheDurationTaggedWithTypeStatusAndKindAsync`, `CommandTelemetryMiddlewareTests.SendAsync_StatusOutsideTheEnum_TagsItsNumberAsync`, `CommandTelemetryTests.Constants_NamedByTheFeatureGuide_AreItsLiterals` | `telemetry: duration` |
| The `command.dispatch.kind` tag is `command`, `batch`, `validation` or `batch validation` | `CommandTelemetryMiddlewareTests.SendAsync_RecordsTheDurationTaggedWithTypeStatusAndKindAsync`, `CommandTelemetryMiddlewareTests.SendBatchAsync_RecordsOneMeasurementTaggedAsABatchAsync`, `CommandTelemetryMiddlewareTests.ValidateAsync_TagsTheMeasurementAsAValidationAsync`, `CommandTelemetryMiddlewareTests.ValidateBatchAsync_TagsTheMeasurementAsABatchValidationAsync`, `CommandTelemetryTests.Constants_NamedByTheFeatureGuide_AreItsLiterals` | `telemetry: duration` |
| The bucket boundaries run from 5 ms to 10 s, the ones ASP.NET Core advises for `http.server.request.duration` | `CommandTelemetryMiddlewareTests.DispatchDuration_IsInSecondsWithRequestDurationBucketsAsync` | — |
| The histogram exports nothing until the first dispatch | `CommandInstrumentationTests.RecordEnded_TwoHosts_MeasuresOnlyOnTheDispatchingHostsMeterAsync` | — |
| A cancelled dispatch is measured too, tagged `error.type` (the exception's full type name) instead of `command.status` | `CommandTelemetryMiddlewareTests.SendAsync_DispatchCancelled_RecordsTheDurationTaggedWithTheErrorTypeAsync`, `CommandTelemetryTests.Constants_NamedByTheFeatureGuide_AreItsLiterals` | `telemetry: cancellation` |

### Logs

| Promise | Proved by | AOT check |
| --- | --- | --- |
| The log methods are source-generated, so a disabled level costs one check and no formatting | `CommandTelemetryMiddlewareTests.SendAsync_DebugDisabled_ChecksTheLevelOnceAndWritesNothingAsync` | — |
| Event 1 `DispatchEnded`, at Debug, for every dispatch that ends with a result, with its command type, kind, elapsed time and status | `CommandTelemetryMiddlewareTests.SendAsync_DebugEnabled_LogsTheDispatchWithItsStatusAsync`, `CommandTelemetryMiddlewareTests.ValidateBatchAsync_DebugEnabled_LogsTheBatchValidationKindAsync` | `telemetry: logs` |
| Event 2 `DispatchFailed`, at Error, for a 5xx result, with its status, detail and the result's exception | `CommandTelemetryMiddlewareTests.SendAsync_HandlerThrows_LogsTheExceptionAtErrorAsync`, `CommandTelemetryMiddlewareTests.SendAsync_NoHandler_LogsAnErrorWithoutAnExceptionAsync`, `CommandTelemetryMiddlewareTests.SendAsync_ServerErrorWithoutAProblem_LogsTheStatusAsTheDetailAsync` | `telemetry: logs` |
| Event 3 `DispatchAborted`, at Debug, for a cancelled dispatch, naming the exception's type | `CommandTelemetryMiddlewareTests.SendAsync_DispatchCancelled_LogsTheAbortAtDebugAsync` | `telemetry: cancellation` |
| `DispatchKind` in the log lines is `command`, `batch`, `validation` or `batch validation` | `CommandTelemetryMiddlewareTests.SendAsync_DebugEnabled_LogsTheDispatchWithItsStatusAsync`, `CommandTelemetryMiddlewareTests.SendBatchAsync_DebugEnabled_LogsTheBatchKindAsync`, `CommandTelemetryMiddlewareTests.ValidateAsync_DebugEnabled_LogsTheValidationKindAsync`, `CommandTelemetryMiddlewareTests.ValidateBatchAsync_DebugEnabled_LogsTheBatchValidationKindAsync`, `CommandTelemetryMiddlewareTests.SendAsync_DispatchCancelled_LogsTheAbortAtDebugAsync` | — |
| A 4xx result gets only the Debug line | `CommandTelemetryMiddlewareTests.SendAsync_HandlerReturnsAClientError_LogsOnlyTheDebugLineAsync` | — |
| A server error is logged with the exception that dispatch validation turned into the result | `CommandTelemetryMiddlewareTests.SendAsync_HandlerThrows_LogsTheExceptionAtErrorAsync`, `CommandTelemetryMiddlewareTests.SendAsync_MiddlewareThrowsBeforeNext_LogsTheExceptionOnceAtErrorAsync` | — |
| The stack trace is logged once: when a nested dispatch's failure becomes the outer result, the outer Error line leaves the exception out | `CommandTelemetryMiddlewareTests.SendAsync_NestedDispatchThrows_LogsTheStackTraceOnceAsync` | — |
| A cancelled dispatch is not a failure: it gets only the Debug `DispatchAborted` line | `CommandTelemetryMiddlewareTests.SendAsync_DispatchCancelled_LogsTheAbortAtDebugAsync` | — |

## Cancellation

| Promise | Proved by | AOT check |
| --- | --- | --- |
| The `CancellationToken` flows through every middleware and into the handler | `CommandDispatcherTests.SendAsync_WithAToken_PassesItToEveryMiddlewareAndTheHandlerAsync` | `cancellation propagates` |
| Cancelling the dispatch is not converted into a result: the `OperationCanceledException` propagates through dispatch validation | `DispatchValidationMiddlewareTests.SendAsync_DispatchCancelled_PropagatesTheCancellationAsync`, `CommandDispatcherTests.SendAsync_ResultBearingHandlerCancelledByTheDispatch_PropagatesAsync` | `cancellation propagates` |
| An `OperationCanceledException` the dispatch did not ask for is a 500 | `DispatchValidationMiddlewareTests.SendAsync_HandlerTimesOut_ReturnsInternalServerErrorAsync` | — |
| A batch without a batch handler checks the token before validating and before handling each item, so a cancelled batch stops before its next item | `BatchDispatcherTests.SendBatchAsync_ItemByItem_CancelledDuringValidation_StopsBeforeTheNextItemAsync`, `BatchDispatcherTests.SendBatchAsync_ItemByItem_CancelledDuringBatch_StopsBeforeTheNextItemAsync`, `ValidateDispatchTests.ValidateBatchAsync_Cancelled_ThrowsOperationCanceledAsync` | — |

## DI registration

| Promise | Proved by | AOT check |
| --- | --- | --- |
| `AddCommands()` registers the dispatcher and the shared `Pipeline<CommandContext>`, composed with the built-in middlewares first | `ServiceCollectionExtensionsTests.AddCommands_RegistersDispatcher_AndPipeline`, `CommandTestHostTests.Create_RegistersTheDispatcher`, `ServiceCollectionExtensionsTests.AddCommands_MiddlewareRegisteredBefore_RunsInsideTheSpanAsync` | — |
| Calling `AddCommands()` twice changes nothing | `ServiceCollectionExtensionsTests.AddCommands_CalledTwice_RegistersEverythingOnce`, `ServiceCollectionExtensionsTests.AddCommands_CalledTwice_StartsOneSpanPerDispatchAsync` | — |
| Each handler is registered explicitly: a handler class that was not registered is not discovered | `DispatchValidationMiddlewareTests.SendAsync_NoHandlerRegistered_ReturnsHandlerMissingAsync` | — |
| Commands is AOT/trim-safe: no assembly scanning, no `MakeGenericMethod`, no source generator; each `AddCommandHandler` closes its generic types at the registration site | — | `typed dispatch`, `no-result dispatch`, `runtime-typed dispatch`, `nested dispatch`, `validate only`, `batch with a batch handler`, `batch item by item`, `batch item by item with results`, `runtime-typed batch`, `batch validation by the batch handler`, `batch validation item by item`, `ambiguous command is rejected`, `startup validation` |
| Handlers default to a `Scoped` lifetime | `ServiceCollectionExtensionsTests.AddCommandHandler_DefaultLifetime_CreatesAHandlerPerDispatchAsync`, `DispatchValidationMiddlewareTests.SendAsync_RetryMiddlewareCallsNextTwice_ReturnsTheSecondResultAsync` | — |
| Passing a `ServiceLifetime` overrides the default | `ServiceCollectionExtensionsTests.AddCommandHandler_SingletonLifetime_ReusesOneHandlerAcrossDispatchesAsync`, `ServiceCollectionExtensionsTests.AddCommandHandler_DefaultLifetime_CreatesAHandlerPerDispatchAsync` | — |
| A command type's registration is looked up on first dispatch and then cached | `CommandRegistryTests.TryGet_FirstCall_LooksUpTheRegistrationThenCachesIt` | — |
| Registering a command type twice is allowed: the last registration wins | `CommandDispatcherTests.SendAsync_HandlerRegisteredTwice_LastRegistrationWinsAsync` | — |
| A batch handler needs the command handler for the same command type | `DispatchValidationMiddlewareTests.SendBatchAsync_OnlyBatchHandlerRegistered_SaysTheCommandHandlerIsRequiredAsync`, `ServiceCollectionExtensionsTests.ValidateCommandRegistrations_BatchHandlerWithoutCommandHandler_Throws` | — |
| `AddCommandHandler` throws `InvalidOperationException` for a command type that implements more than one of `ICommand` and `ICommand<TResult>`, naming them | `ServiceCollectionExtensionsTests.AddCommandHandler_CommandIsAlsoAnotherCommand_Throws`, `ServiceCollectionExtensionsTests.AddCommandHandler_NoResultRegistrationOfACommandThatIsAlsoAnother_Throws`, `ServiceCollectionExtensionsTests.AddCommandHandler_CommandWithTwoResultTypes_Throws` | `ambiguous command is rejected` |

### Startup validation

| Promise | Proved by | AOT check |
| --- | --- | --- |
| Without startup validation, a registered handler that cannot be constructed surfaces on first dispatch | `ServiceCollectionExtensionsTests.ValidateCommandRegistrations_NotCalled_BrokenHandlerFailsAtFirstDispatchAsync` | — |
| `ValidateCommandRegistrations()` fails when a batch handler is registered without its command handler | `ServiceCollectionExtensionsTests.ValidateCommandRegistrations_BatchHandlerWithoutCommandHandler_Throws` | — |
| It resolves every registered command handler and batch handler in a scope, throwing `InvalidOperationException` naming the first command whose handler cannot be constructed | `ServiceCollectionExtensionsTests.ValidateCommandRegistrations_HandlerWithBrokenDependency_Throws`, `ServiceCollectionExtensionsTests.ValidateCommandRegistrations_BatchHandlerWithBrokenDependency_Throws` | — |
| With every registered handler constructible, it passes | `ServiceCollectionExtensionsTests.ValidateCommandRegistrations_AllResolvable_ReturnsTheProvider`, `ServiceCollectionExtensionsTests.ValidateCommandRegistrations_NoHandlers_Passes` | `startup validation` |
| It checks only what you registered: a command type never registered still fails at dispatch, with `command_handler_missing` | `ServiceCollectionExtensionsTests.ValidateCommandRegistrations_NoHandlers_Passes`, `DispatchValidationMiddlewareTests.SendAsync_NoHandlerRegistered_ReturnsHandlerMissingAsync` | — |

## Testing

| Promise | Proved by | AOT check |
| --- | --- | --- |
| `CommandTestHost.Create` calls `AddCommands()`, then your registrations | `CommandTestHostTests.Create_RegistersTheDispatcher` | — |
| It builds with scope and build validation turned on: a singleton that captures a scoped service fails when the host is built | `CommandTestHostTests.Create_SingletonCapturingAScopedService_FailsAtBuild` | — |
| `DispatchAsync` extends `IServiceProvider` and runs each call in a fresh scope | `ServiceProviderDispatchExtensionsTests.DispatchAsync_UsesAFreshScopePerDispatchAsync` | — |
| `CommandActivityRecorder` records the command activities that stop while it is alive, and none after it is disposed | `CommandActivityRecorderTests.For_RecordsOnlyTheRequestedCommandTypeAsync`, `CommandActivityRecorderTests.Dispose_StopsRecordingAsync` | — |
| `For<TCommand>()` returns one command type's activities, matched by the full type name, so a same-named command in another class does not interfere | `CommandActivityRecorderTests.For_RecordsOnlyTheRequestedCommandTypeAsync`, `CommandActivityRecorderTests.For_IgnoresASameNamedCommandOfAnotherClassAsync` | — |
