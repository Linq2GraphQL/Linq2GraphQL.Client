using Linq2GraphQL.Generator;
using Shouldly;

namespace Linq2GraphQL.Tests;

/// <summary>
/// Schema shapes that the test servers do not have: lowercase type names, a type with two interfaces,
/// deprecation reasons that are not plain text and nested lists.
/// </summary>
[Collection(GeneratorCollection.Name)]
public class GeneratorSchemaShapeTests
{
    private const string Sdl = """
        schema { query: query_root }
        interface Node { id: ID! }
        interface Entity { name: String }
        type users implements Node & Entity {
          id: ID!
          name: String
          oldName: String @deprecated(reason: "Use \"name\" or C:\\path\nsecond line")
          matrix(rows: [[Int]!]): [[Int]]
          grid(rows: [[Int]]!): [[Int]]
        }
        type query_root {
          users: [users!]!
          node(id: ID!): Node
          legacy: String @deprecated(reason: "Old \\ thing\nUse users")
        }
        """;

    private static readonly Dictionary<string, string> Files =
        new ClientGenerator("TestNs", "TestClient", true, EnumGeneratorStrategy.FailIfMissing, false, true)
            .GenerateFromSdl(Sdl)
            .ToDictionary(e => e.FileName, e => e.Content);

    [Fact]
    public void LowercaseTypeNames_AreDeclaredWithTheirCSharpName()
    {
        Files["Users.cs"].ShouldContain("public partial class Users : GraphQLTypeBase, Node, Entity");
        Files["Users.cs"].ShouldContain("public static class UsersExtensions");
        Files["Query_rootMethods.cs"].ShouldContain("public class Query_rootMethods : IQuery_rootMethods");
        Files["IQuery_rootMethods.cs"].ShouldContain("public interface IQuery_rootMethods");
    }

    [Fact]
    public void TypeWithTwoInterfaces_IsListedOnBoth()
    {
        Files["Node.cs"].ShouldContain("\"users\" => json.Deserialize<Users>(");
        Files["Entity.cs"].ShouldContain("\"users\" => json.Deserialize<Users>(");
        Files["Node.cs"].ShouldContain("[GraphQLMember(\"users\", true)]");
    }

    [Fact]
    public void DeprecationReasons_AreEscaped()
    {
        Files["Users.cs"].ShouldContain("""[Obsolete("Use 'name' or C:\\path\nsecond line")]""");
        Files["Query_rootMethods.cs"].ShouldContain("""[Obsolete("Old \\ thing\nUse users")]""");
        Files["IQuery_rootMethods.cs"].ShouldContain("""[Obsolete("Old \\ thing\nUse users")]""");
    }

    [Fact]
    public void NestedListArguments_TakeTheOuterListsNullability()
    {
        Files["Users.cs"].ShouldContain("[GraphQLArgument(\"rows\", \"[[Int]!]\")] List<List<int?>> rows = null)");
        Files["Users.cs"].ShouldContain("[GraphQLArgument(\"rows\", \"[[Int]]!\")] List<List<int?>> rows)");
    }
}
