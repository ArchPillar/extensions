using System.Linq.Expressions;
using System.Reflection;

namespace ArchPillar.Extensions.Mapper.Internal;

/// <summary>
/// Supports <see cref="NullHandling"/> for in-memory mapping: reads the declared
/// nullability of a source expression or destination member, and builds the call
/// that fails a <see cref="NullHandling.Strict"/> mapping on a <see langword="null"/>
/// its declarations rule out.
/// <para>
/// The failure is a call to <see cref="Fail{T}"/> rather than a <c>throw</c>
/// expression, and it is only emitted into expressions compiled for in-memory
/// mapping, never into a LINQ projection.
/// </para>
/// </summary>
internal static class NullSource
{
    private static readonly MethodInfo _failMethod =
        typeof(NullSource).GetMethod(nameof(Fail), BindingFlags.Static | BindingFlags.Public)!;

    /// <summary>Throws the <see cref="NullHandling.Strict"/> failure; called from compiled mapping delegates.</summary>
    public static T Fail<T>(string message)
    {
        throw new InvalidOperationException(message);
    }

    internal static Expression BuildFail(Type type, string message)
        => Expression.Call(_failMethod.MakeGenericMethod(type), Expression.Constant(message));

    /// <summary>
    /// Wraps <paramref name="value"/> in <c>value ?? Fail(…)</c> when it is assigned to a
    /// reference-typed <paramref name="target"/> declared non-nullable, so in-memory mapping
    /// never writes <see langword="null"/> into it, whatever produced the <see langword="null"/>.
    /// Values that cannot be <see langword="null"/> (constructed objects, non-null constants)
    /// are returned as they are.
    /// </summary>
    internal static Expression RequireNonNull(
        Expression value, MemberInfo target, NullabilityInfoContext context, string owner)
    {
        if (value.Type.IsValueType
            || value is NewExpression or MemberInitExpression or NewArrayExpression
            || value is ConstantExpression { Value: not null }
            || WriteState(target, context) != NullabilityState.NotNull)
        {
            return value;
        }

        return Expression.Coalesce(
            value,
            BuildFail(
                value.Type,
                $"{owner}: destination property '{target.DeclaringType?.Name}.{target.Name}' is declared " +
                "non-nullable, but its mapping produced null. Map it from a value that is not null, or declare " +
                "the property nullable."));
    }

    internal static NullabilityState ReadState(Expression expression, NullabilityInfoContext context)
        => expression is MemberExpression { Member: var member }
            ? member switch
            {
                PropertyInfo property => context.Create(property).ReadState,
                FieldInfo field       => context.Create(field).ReadState,
                _                     => NullabilityState.Unknown,
            }
            : NullabilityState.Unknown;

    internal static NullabilityState WriteState(MemberInfo member, NullabilityInfoContext context)
        => member switch
        {
            PropertyInfo property => context.Create(property).WriteState,
            FieldInfo field       => context.Create(field).WriteState,
            _                     => NullabilityState.Unknown,
        };

    internal static string Describe(Expression expression)
        => expression is MemberExpression { Member: var member }
            ? $"'{member.DeclaringType?.Name}.{member.Name}'"
            : $"'{expression}'";
}
