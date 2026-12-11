using ArchPillar.Extensions.Commands;
using ArchPillar.Extensions.Commands.Validation;
using ArchPillar.Extensions.Operations;

namespace Commands.WebApiSample.Notes.Commands;

/// <summary>
/// Copies a note by dispatching <see cref="CreateNote"/> from inside this
/// handler. The nested dispatch runs through the pipeline again, so the
/// <c>TransactionMiddleware</c> gives it a savepoint within this command's
/// transaction, and <c>CreateNote</c>'s own validation applies to the copy.
/// </summary>
internal sealed class CopyNoteHandler(NotesDbContext context, ICommandDispatcher dispatcher)
    : CommandHandlerBase<CopyNote, Guid>
{
    public override Task ValidateAsync(CopyNote command, IValidationContext validation, CancellationToken cancellationToken)
        => Task.CompletedTask;

    public override async Task<OperationResult<Guid>> HandleAsync(CopyNote command, CancellationToken cancellationToken)
    {
        var note = await context.Notes.FindAsync([command.Id], cancellationToken);
        EnsureFound(note);

        return await dispatcher.SendAsync(new CreateNote($"{note.Title} (copy)", note.Body), cancellationToken);
    }
}
