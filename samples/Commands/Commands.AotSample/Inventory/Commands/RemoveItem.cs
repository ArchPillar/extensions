using ArchPillar.Extensions.Commands;

namespace Commands.AotSample.Inventory.Commands;

internal sealed record RemoveItem(Guid Id) : ICommand;
