using Linq2GraphQL.Generator;
using Shouldly;

namespace Linq2GraphQL.Tests;

/// <summary>The generator reads <c>@oneOf</c> input objects and generates classes that enforce one field.</summary>
[Collection(GeneratorCollection.Name)]
public class SdlOneOfTests
{
    private const string Schema = """
        type Query { pet(input: PetInput!): String, plain(input: PlainInput): String }
        input CatInput { name: String! }
        input PetInput @oneOf { cat: CatInput, fish: String }
        input PlainInput { cat: CatInput, fish: String }
        """;

    private static Dictionary<string, string> Generate(string sdl, bool nullable = false)
    {
        return new ClientGenerator("TestNs", "TestClient", true, EnumGeneratorStrategy.FailIfMissing, nullable, false)
            .GenerateFromSdl(sdl)
            .ToDictionary(e => e.FileName, e => e.Content);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OneOfInput_IsMarked_AndEnforcesOneField(bool nullable)
    {
        var pet = Generate(Schema, nullable)["PetInput.cs"];

        pet.ShouldContain("[GraphQLOneOf]");
        pet.ShouldContain("public static PetInput FromCat(CatInput value) => new() { Cat = value };");
        pet.ShouldContain("public static PetInput FromFish(string value) => new() { Fish = value };");
        pet.ShouldContain("set => SetOneOfValue(\"cat\", value);");
        pet.ShouldNotContain("SetValue(");
    }

    [Fact]
    public void OrdinaryInput_IsUnchanged()
    {
        var plain = Generate(Schema)["PlainInput.cs"];

        plain.ShouldNotContain("GraphQLOneOf");
        plain.ShouldNotContain("FromCat");
        plain.ShouldContain("set => SetValue(\"cat\", value);");
    }

    [Fact]
    public void OneOfDirective_OnAnExtension_IsRead()
    {
        var files = Generate("""
            type Query { pet(input: PetInput!): String }
            input PetInput { fish: String }
            extend input PetInput @oneOf
            """);

        files["PetInput.cs"].ShouldContain("[GraphQLOneOf]");
    }

    [Fact]
    public void SchemaFile_KeepsTheOneOfDirective()
    {
        var schema = Generate(Schema)[ClientGenerator.SchemaFileName];

        schema.ShouldContain("input PetInput @oneOf {");
        schema.ShouldContain("input PlainInput {");
    }

    [Fact]
    public void IntrospectionQueries_AskForIsOneOf_AndCanLeaveItOut()
    {
        foreach (var query in new[] { General.IntrospectionQuery, General.IntrospectionQueryIncludeDeprecated })
        {
            query.ShouldContain("isOneOf");
            General.WithoutOneOf(query).ShouldNotContain("isOneOf");
        }
    }

    [Fact]
    public void Introspection_NullIsOneOf_IsReadAsFalse()
    {
        var schema = new ClientGenerator("TestNs", "TestClient", true, EnumGeneratorStrategy.FailIfMissing, false,
                false)
            .ReadSchema("""
                {"data":{"__schema":{"queryType":{"name":"Query"},"types":[
                  {"name":"Query","kind":"OBJECT","isOneOf":null,"fields":[]},
                  {"name":"PetInput","kind":"INPUT_OBJECT","isOneOf":true,"inputFields":[]}]}}}
                """);

        schema.Data.Schema.Types.Single(t => t.Name == "Query").IsOneOf.ShouldBeFalse();
        schema.Data.Schema.Types.Single(t => t.Name == "PetInput").IsOneOf.ShouldBeTrue();
    }

    [Fact]
    public void UploadScalar_MapsToGraphFile()
    {
        var files = Generate("""
            scalar Upload
            type Query { hello: String }
            type Mutation { upload(file: Upload!, files: [Upload!]): String }
            input Attachment { file: Upload }
            """);

        files["MutationMethods.cs"].ShouldContain("GraphFile file");
        files["MutationMethods.cs"].ShouldContain("List<GraphFile> files");
        files["Attachment.cs"].ShouldContain("public GraphFile File");
        files.Keys.ShouldNotContain("Upload.cs");
        files["InputFactory.cs"].ShouldContain("Attachment File(this Attachment input, GraphFile val)");
    }
}
