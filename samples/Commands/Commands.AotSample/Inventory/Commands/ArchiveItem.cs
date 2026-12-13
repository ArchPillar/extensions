using ArchPillar.Extensions.Commands;

namespace Commands.AotSample.Inventory.Commands;

// Deliberately never registered: dispatching it fails as command_handler_missing.
internal sealed record ArchiveItem(Guid Id) : ICommand;
