using System.Reflection;
using System.Runtime.CompilerServices;

namespace Linq2GraphQL.Client;

internal static class Extensions
{
    private static readonly ConditionalWeakTable<Type, TypeFacts> typeFacts = new();

    internal static bool IsValueTypeOrString(this Type type)
    {
        return type != null && Facts(type).IsValueTypeOrString;
    }

    internal static bool IsListOfPrimitiveTypeOrString(this Type type)
    {
        return Facts(type).IsListOfPrimitiveTypeOrString;
    }

    internal static Type GetTypeOrListType(this Type type)
    {
        return Facts(type).TypeOrListType;
    }

    /// <summary>
    ///     The properties of <paramref name="type" /> that are GraphQL fields of a value type or string, the fields
    ///     a query fetches when it selects the whole object.
    /// </summary>
    internal static List<PrimitiveField> GetPrimitiveFields(this Type type)
    {
        return Facts(type).PrimitiveFields;
    }

    private static TypeFacts Facts(Type type)
    {
        return typeFacts.GetValue(type, static t => new TypeFacts(t));
    }

    internal sealed record PrimitiveField(PropertyInfo Property, GraphQLMemberAttribute Member);

    private sealed class TypeFacts
    {
        private readonly Type type;
        private List<PrimitiveField> primitiveFields;

        public TypeFacts(Type type)
        {
            this.type = type;
            IsValueTypeOrString = type.IsValueType || type == typeof(string) ||
                                  type.IsSubclassOf(typeof(CustomScalar));
            TypeOrListType = type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>)
                ? type.GetGenericArguments()[0].GetTypeOrListType()
                : type;
            IsListOfPrimitiveTypeOrString = TypeOrListType == type
                ? IsValueTypeOrString
                : TypeOrListType.IsValueTypeOrString();
        }

        public bool IsValueTypeOrString { get; }
        public Type TypeOrListType { get; }
        public bool IsListOfPrimitiveTypeOrString { get; }
        public List<PrimitiveField> PrimitiveFields => primitiveFields ??= FindPrimitiveFields();

        private List<PrimitiveField> FindPrimitiveFields()
        {
            var fields = new List<PrimitiveField>();
            foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (property.PropertyType.IsValueTypeOrString() && property.GetGraphQLMember() is { } member)
                {
                    fields.Add(new PrimitiveField(property, member));
                }
            }

            return fields;
        }
    }

    internal static string ToCamelCase(this string input)
    {
        if (char.IsLower(input[0]))
        {
            return input;
        }

        return string.Concat(input[..1].ToLower(), input.AsSpan(1));
    }

    internal static Type GetUnderlyingType(this MemberInfo member)
    {
        return member.MemberType switch
        {
            MemberTypes.TypeInfo => (Type)member,
            MemberTypes.Event => ((EventInfo)member).EventHandlerType,
            MemberTypes.Field => ((FieldInfo)member).FieldType,
            MemberTypes.Method => ((MethodInfo)member).ReturnType,
            MemberTypes.Property => ((PropertyInfo)member).PropertyType,
            _ => throw new ArgumentException
            (
                "Input MemberInfo must be if type TypeInfo, EventInfo, FieldInfo, MethodInfo, or PropertyInfo"
            )
        };
    }
}