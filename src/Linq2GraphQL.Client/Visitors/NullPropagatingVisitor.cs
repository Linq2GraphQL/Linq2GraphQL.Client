using System.Linq.Expressions;

namespace Linq2GraphQL.Client.Visitors;

/// <summary>
/// Rewrites a Select projection so it runs on a response where objects and lists are missing: a member access,
/// instance method call or LINQ operator on a null value yields the default of its type instead of throwing.
/// The projection is an expression tree, so callers cannot write <c>?.</c> themselves.
/// </summary>
internal sealed class NullPropagatingVisitor : ExpressionVisitor
{
    public static Expression<TDelegate> Rewrite<TDelegate>(Expression<TDelegate> projection) =>
        (Expression<TDelegate>)new NullPropagatingVisitor().Visit(projection);

    protected override Expression VisitMember(MemberExpression node)
    {
        if (node.Expression == null)
        {
            return node;
        }

        return WhenNotNull(Visit(node.Expression), target => Expression.MakeMemberAccess(target, node.Member));
    }

    protected override Expression VisitMethodCall(MethodCallExpression node)
    {
        var arguments = Visit(node.Arguments);

        if (node.Object != null)
        {
            return WhenNotNull(Visit(node.Object), target => Expression.Call(target, node.Method, arguments));
        }

        if (arguments.Count > 0 && (node.Method.DeclaringType == typeof(Enumerable) ||
                                    node.Method.IsDefined(typeof(GraphQLMemberAttribute), false)))
        {
            return WhenNotNull(arguments[0],
                source => Expression.Call(node.Method, arguments.Skip(1).Prepend(source)));
        }

        return node.Update(null, arguments);
    }

    private static Expression WhenNotNull(Expression target, Func<Expression, Expression> use)
    {
        if (target.Type.IsValueType || target is ConstantExpression)
        {
            return use(target);
        }

        var value = Expression.Variable(target.Type);
        var result = use(value);
        return Expression.Block(result.Type, [value],
            Expression.Assign(value, target),
            Expression.Condition(
                Expression.ReferenceEqual(value, Expression.Constant(null, target.Type)),
                Expression.Default(result.Type),
                result,
                result.Type));
    }
}
