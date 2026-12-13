using ArchPillar.Extensions.Commands;

namespace Commands.AotSample.Inventory.Commands;

// Returns a reference type, where AddItem returns a Guid: NativeAOT compiles
// generic code separately for the two.
internal sealed record ImportItem(string Name) : ICommand<ItemReference>;
