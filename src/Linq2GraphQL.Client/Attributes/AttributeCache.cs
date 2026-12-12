using System.Reflection;
using System.Runtime.CompilerServices;

namespace Linq2GraphQL.Client;

internal static class AttributeCache
{
    private static readonly ConditionalWeakTable<MemberInfo, StrongBox<GraphQLMemberAttribute>> members = new();
    private static readonly ConditionalWeakTable<ParameterInfo, StrongBox<GraphQLArgumentAttribute>> parameters = new();

    internal static GraphQLMemberAttribute GetGraphQLMember(this MemberInfo member) =>
        members.GetValue(member, static m => new(m.GetCustomAttribute<GraphQLMemberAttribute>())).Value;

    internal static GraphQLArgumentAttribute GetGraphQLArgument(this ParameterInfo parameter) =>
        parameters.GetValue(parameter, static p => new(p.GetCustomAttribute<GraphQLArgumentAttribute>())).Value;
}
