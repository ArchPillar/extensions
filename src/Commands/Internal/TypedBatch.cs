using System.Collections;

namespace ArchPillar.Extensions.Commands.Internal;

// The dispatch's batch as the batch handler's command type. The dispatcher has
// checked that every item is a TCommand, so each cast succeeds.
internal sealed class TypedBatch<TCommand>(IReadOnlyList<IDispatchable> commands) : IReadOnlyList<TCommand>
    where TCommand : class
{
    public int Count => commands.Count;

    public TCommand this[int index] => (TCommand)commands[index];

    public IEnumerator<TCommand> GetEnumerator()
    {
        for (var i = 0; i < commands.Count; i++)
        {
            yield return (TCommand)commands[i];
        }
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return GetEnumerator();
    }
}
