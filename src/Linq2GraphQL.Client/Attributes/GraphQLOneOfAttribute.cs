namespace Linq2GraphQL.Client;

/// <summary>
/// Marks a generated input class whose GraphQL input object is <c>@oneOf</c>: exactly one of its fields must be
/// set, and not to null. The class's setters enforce it, and sending one with no field set throws.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class GraphQLOneOfAttribute : Attribute;
