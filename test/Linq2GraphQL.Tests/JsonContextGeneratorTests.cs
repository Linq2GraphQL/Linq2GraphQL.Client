using Linq2GraphQL.Generator;
using Shouldly;

namespace Linq2GraphQL.Tests;

[Collection(GeneratorCollection.Name)]
public class JsonContextGeneratorTests
{
    private const string Sdl = """
        type Query { count: Int names: [String] status: Status thing: Thing things: [Thing!]! }
        type Thing { id: ID! }
        enum Status { OPEN CLOSED }
        input ThingInput { id: ID! }
        """;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Context_ListsOutputAndResultTypes_WithoutNullableReferenceAnnotations(bool nullable)
    {
        var files = Generator(nullable, jsonContext: true).GenerateFromSdl(Sdl);

        var context = files.Single(e => e.FileName == "TestClientJsonContext.cs").Content;
        var types = context.ReplaceLineEndings("\n").Split('\n')
            .Where(e => e.StartsWith("[JsonSerializable(typeof("))
            .Select(e => e["[JsonSerializable(typeof(".Length..^"))]".Length]);

        types.ShouldBe(["int?", "List<string>", "List<Thing>", "Status?", "Thing"], ignoreOrder: true);
        context.ShouldContain("internal partial class TestClientJsonContext : JsonSerializerContext");
        files.Single(e => e.FileName == "TestClient.cs").Content.ShouldContain("TestClientJsonContext.Default");
    }

    [Fact]
    public void Context_RenamesTypesNamedAfterContextMembers()
    {
        var files = Generator(false, jsonContext: true)
            .GenerateFromSdl("type Query { default: Default } type Default { e: Equals } enum Equals { A }");

        var context = files.Single(e => e.FileName == "TestClientJsonContext.cs").Content;
        context.ShouldContain("""[JsonSerializable(typeof(Default), TypeInfoPropertyName = "__Default")]""");
        context.ShouldContain("""[JsonSerializable(typeof(Equals), TypeInfoPropertyName = "__Equals")]""");
    }

    [Fact]
    public void WithoutTheFlag_TheClientHasNoContext()
    {
        const string sdl = """
            type Query { thing: Thing animal: Animal }
            type Thing implements Animal { id: ID! name(upper: Boolean): String }
            interface Animal { id: ID! }
            """;

        var files = Generator(false, jsonContext: false).GenerateFromSdl(sdl);

        files.ShouldNotContain(e => e.FileName == "TestClientJsonContext.cs");
        files.ShouldAllBe(e => !e.Content.Contains("JsonContext") && !e.Content.Contains("__TypeInfoResolver"));
        files.Single(e => e.FileName == "Animal.cs").Content
            .ShouldContain("Deserialize(string typeName, JsonObject json) => typeName switch");
    }

    private static ClientGenerator Generator(bool nullable, bool jsonContext) =>
        new("TestNs", "TestClient", false, EnumGeneratorStrategy.FailIfMissing, nullable, false,
            jsonContext: jsonContext);
}
