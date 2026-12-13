namespace Commands.AotSample.Inventory;

// The names of the commands DispatchAuditMiddleware saw, in dispatch order.
internal sealed class DispatchAudit
{
    private readonly List<string> _entries = [];

    public IReadOnlyList<string> Entries => _entries;

    public void Record(string commandName)
    {
        _entries.Add(commandName);
    }
}
