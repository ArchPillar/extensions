namespace Oracle.Fakes;

public sealed class RecordingUnitOfWork : IUnitOfWork
{
    public List<string> Calls { get; } = [];

    public Task BeginAsync(CancellationToken cancellationToken)
    {
        Calls.Add("Begin");
        return Task.CompletedTask;
    }

    public Task CommitAsync(CancellationToken cancellationToken)
    {
        Calls.Add("Commit");
        return Task.CompletedTask;
    }

    public Task RollbackAsync(CancellationToken cancellationToken)
    {
        Calls.Add("Rollback");
        return Task.CompletedTask;
    }
}
