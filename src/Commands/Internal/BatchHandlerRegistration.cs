namespace ArchPillar.Extensions.Commands.Internal;

// Records that a batch handler is registered for a command type, and which
// command handler interface that type also needs. The batch handler itself is
// resolved through the command's CommandRegistration.
internal sealed record BatchHandlerRegistration(Type CommandType, Type CommandHandlerType);
