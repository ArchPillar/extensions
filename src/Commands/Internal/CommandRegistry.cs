using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;

namespace ArchPillar.Extensions.Commands.Internal;

// Finds the registration, and any batch handler, for a command type. When a
// command type is registered more than once, the last registration wins, as it
// does for services.
internal sealed class CommandRegistry(
    IEnumerable<CommandRegistration> registrations,
    IEnumerable<BatchHandlerRegistration> batchHandlers)
{
    private readonly ConcurrentDictionary<Type, CommandRegistration?> _cache = new();

    public IEnumerable<CommandRegistration> Registrations { get; } = registrations;

    public IEnumerable<BatchHandlerRegistration> BatchHandlers { get; } = batchHandlers;

    public bool TryGet(Type commandType, [NotNullWhen(true)] out CommandRegistration? registration)
    {
        registration = _cache.GetOrAdd(commandType, static (type, registry) => registry.FindLast(type), this);
        return registration is not null;
    }

    public IEnumerable<BatchHandlerRegistration> BatchOnlyHandlers
        => BatchHandlers.Where(batchHandler => !TryGet(batchHandler.CommandType, out _));

    public BatchHandlerRegistration? FindBatchHandler(Type commandType)
    {
        return BatchHandlers.LastOrDefault(batchHandler => batchHandler.CommandType == commandType);
    }

    private CommandRegistration? FindLast(Type commandType)
    {
        return Registrations.LastOrDefault(registration => registration.CommandType == commandType);
    }
}
