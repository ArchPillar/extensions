using System.Linq.Expressions;
using System.Reflection;

namespace ArchPillar.Extensions.Mapper.Internal;

/// <summary>
/// Gives member chains in an in-memory mapping expression <c>?.</c> semantics, which
/// C# does not allow inside expression trees. A member access or instance call whose
/// receiver is itself a member access or call short-circuits when that receiver is
/// <see langword="null"/>:
/// <list type="bullet">
/// <item>a reference-typed result becomes <see langword="null"/>;</item>
/// <item>a value-typed result converted straight to <c>T?</c> becomes <see langword="null"/>;</item>
/// <item>any other value-typed result has no value to give, so it fails with a message naming the member.</item>
/// </list>
/// Under <see cref="NullHandling.Strict"/>, a <see langword="null"/> receiver declared
/// non-nullable fails instead. Inline <c>new Dto { … }</c> initializers get the same
/// non-nullable target check as the mapper's own properties
/// (<see cref="NullSource.RequireNonNull"/>).
/// <para>
/// Runs on a mapping expression before nested mappers are inlined, so each nested mapper
/// keeps its own <see cref="NullHandling"/>. Chains rooted in a captured value (a closure,
/// a mapper reference, a variable) are left alone. Only used for in-memory mapping: LINQ
/// providers propagate <see langword="null"/> through navigations themselves.
/// </para>
/// </summary>
internal sealed class NullPropagator(
    NullHandling nullHandling, NullabilityInfoContext nullability, string owner) : ExpressionVisitor
{
    protected override Expression VisitMember(MemberExpression node)
        => node.Expression is null ? base.VisitMember(node) : RewriteChain(node, liftTo: null) ?? base.VisitMember(node);

    protected override Expression VisitMethodCall(MethodCallExpression node)
        => node.Object is null ? base.VisitMethodCall(node) : RewriteChain(node, liftTo: null) ?? base.VisitMethodCall(node);

    protected override Expression VisitUnary(UnaryExpression node)
    {
        // int? Count = s.A!.Count — lift the chain to T? instead of failing on a null link.
        if (node.NodeType == ExpressionType.Convert
            && Nullable.GetUnderlyingType(node.Type) == node.Operand.Type
            && node.Operand is MemberExpression { Expression: not null } or MethodCallExpression { Object: not null }
            && RewriteChain(node.Operand, liftTo: node.Type) is { } lifted)
        {
            return lifted;
        }

        return base.VisitUnary(node);
    }

    protected override Expression VisitMemberInit(MemberInitExpression node)
    {
        var newExpression = (NewExpression)Visit(node.NewExpression);
        var bindings = new List<MemberBinding>(node.Bindings.Count);

        foreach (MemberBinding binding in node.Bindings)
        {
            if (binding is MemberAssignment assignment)
            {
                Expression value = NullSource.RequireNonNull(
                    Visit(assignment.Expression), assignment.Member, nullability, owner);
                bindings.Add(Expression.Bind(assignment.Member, value));
            }
            else
            {
                bindings.Add(VisitMemberBinding(binding));
            }
        }

        return node.Update(newExpression, bindings);
    }

    /// <summary>
    /// Rewrites the member chain ending at <paramref name="outermost"/> the way C# lowers
    /// <c>?.</c>: each link that can be <see langword="null"/> is evaluated once into a
    /// variable, and everything after it is built inside its non-null branch, so a null
    /// link short-circuits the rest of the chain. Returns <see langword="null"/> when the
    /// chain starts at a captured value and is left alone.
    /// </summary>
    private Expression? RewriteChain(Expression outermost, Type? liftTo)
    {
        var links = new List<Expression>();
        Expression root = outermost;
        while (true)
        {
            if (root is MemberExpression { Expression: { } memberReceiver })
            {
                links.Add(root);
                root = memberReceiver;
            }
            else if (root is MethodCallExpression { Object: { } callReceiver })
            {
                links.Add(root);
                root = callReceiver;
            }
            else
            {
                break;
            }
        }

        if (root is ConstantExpression or UnaryExpression { Operand: ConstantExpression })
        {
            return null;
        }

        links.Reverse();
        Type resultType = liftTo ?? outermost.Type;

        // A static member or call at the root can return null too; a parameter cannot.
        var rootCanBeNull = !root.Type.IsValueType && root is MemberExpression or MethodCallExpression;
        return Build(0, Visit(root), rootCanBeNull, root);

        Expression Build(int index, Expression current, bool canBeNull, Expression original)
        {
            if (index == links.Count)
            {
                return liftTo is null ? current : Expression.Convert(current, liftTo);
            }

            if (!canBeNull)
            {
                return Next(index, current);
            }

            ParameterExpression target = Expression.Variable(current.Type, "link");
            return Expression.Block(
                resultType,
                [target],
                Expression.Assign(target, current),
                Expression.Condition(
                    Expression.Equal(target, Expression.Constant(null, target.Type)),
                    WhenNull(original, resultType),
                    Next(index, target)));
        }

        Expression Next(int index, Expression receiver)
        {
            Expression link = links[index];
            Expression applied = link switch
            {
                MemberExpression member => Expression.MakeMemberAccess(receiver, member.Member),
                MethodCallExpression call => Expression.Call(
                    receiver, call.Method, call.Arguments.Select(argument => Visit(argument))),
                _ => throw new InvalidOperationException($"Unexpected chain link '{link.NodeType}'."),
            };

            return Build(index + 1, applied, !link.Type.IsValueType, link);
        }
    }

    private Expression WhenNull(Expression receiver, Type resultType)
    {
        if (nullHandling == NullHandling.Strict
            && NullSource.ReadState(receiver, nullability) == NullabilityState.NotNull)
        {
            return NullSource.BuildFail(
                resultType,
                $"{owner}: {NullSource.Describe(receiver)} is null, but it is declared non-nullable. Load or " +
                "initialise it, or declare it nullable. This mapper uses NullHandling.Strict.");
        }

        if (resultType.IsValueType && Nullable.GetUnderlyingType(resultType) is null)
        {
            return NullSource.BuildFail(
                resultType,
                $"{owner}: {NullSource.Describe(receiver)} is null, so a value of type " +
                $"'{TypeDisplay.Describe(resultType)}' read through it cannot be mapped. Make sure it is not null, " +
                "or map the value into a nullable destination.");
        }

        return Expression.Constant(null, resultType);
    }
}
