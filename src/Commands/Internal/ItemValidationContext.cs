using ArchPillar.Extensions.Commands.Validation;
using ArchPillar.Extensions.Operations;

namespace ArchPillar.Extensions.Commands.Internal;

// One batch item's view of the dispatch's validation. The item's validator sees
// only its own errors; each error also lands on the dispatch's context, keyed by
// the item's index: "[2].field", or "[2]" for an error with no field.
internal sealed class ItemValidationContext(IValidationContext dispatch, int index) : IValidationContext
{
    private readonly ValidationContext _item = new();

    public bool HasErrors => _item.HasErrors;

    public IReadOnlyList<ValidationEntry> Entries => _item.Entries;

    public void AddError(string? field, OperationError error)
    {
        _item.AddError(field, error);
        dispatch.AddError(field is null ? $"[{index}]" : $"[{index}].{field}", error);
    }
}
