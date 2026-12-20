using ArchPillar.Extensions.Commands;

namespace Commands.WebApiSample.Notes.Commands;

internal sealed record CopyNote(Guid Id) : ICommand<Guid>;
