namespace ArchPillar.Extensions.Commands.Internal;

// Records that a batch handler is registered for a command type. The handler
// itself is resolved through the command's CommandRegistration.
internal sealed record BatchHandlerRegistration(Type CommandType);
