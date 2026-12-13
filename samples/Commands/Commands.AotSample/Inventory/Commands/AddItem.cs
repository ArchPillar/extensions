using ArchPillar.Extensions.Commands;

namespace Commands.AotSample.Inventory.Commands;

internal sealed record AddItem(string Name, int Quantity) : ICommand<Guid>;
