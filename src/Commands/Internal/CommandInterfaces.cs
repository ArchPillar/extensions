using System.Diagnostics.CodeAnalysis;

namespace ArchPillar.Extensions.Commands.Internal;

// A command type is one command with one handler: it implements exactly one of
// ICommand and ICommand<TResult>.
internal static class CommandInterfaces
{
    public static void EnsureSingle([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.Interfaces)] Type commandType)
    {
        string[] names = [.. commandType.GetInterfaces()
            .Where(IsCommandInterface)
            .Select(TypeNames.Describe)
            .Order(StringComparer.Ordinal)];

        if (names.Length > 1)
        {
            throw new InvalidOperationException(
                $"{commandType.FullName} implements {string.Join(" and ", names)}. "
                + "A command type is one command with one handler: split it into separate command types.");
        }
    }

    private static bool IsCommandInterface(Type type)
    {
        return type == typeof(ICommand)
            || (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ICommand<>));
    }
}
