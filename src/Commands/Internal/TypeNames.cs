namespace ArchPillar.Extensions.Commands.Internal;

// Names a type the way it reads in C#: OperationResult<IReadOnlyList<Guid>>.
internal static class TypeNames
{
    public static string Describe(Type type)
    {
        var arity = type.Name.IndexOf('`');

        // A type nested in a generic class is generic through its outer type
        // but has no arity of its own; its plain name is the readable one.
        if (!type.IsGenericType || arity < 0)
        {
            return type.Name;
        }

        return $"{type.Name[..arity]}<{string.Join(", ", type.GetGenericArguments().Select(Describe))}>";
    }
}
