using Linq2GraphQL.Generator;
using Shouldly;

namespace Linq2GraphQL.Tests;

/// <summary>
/// Endpoint and schema file are one setting: the command line replaces the config file's source as a
/// whole, and both together is an error only when they come from the same place.
/// </summary>
public class SchemaSourceTests
{
    private static readonly Uri CommandLineEndpoint = new("https://cli.example/graphql");
    private const string ConfigEndpoint = "https://config.example/graphql";

    [Fact]
    public void CommandLineSchema_OverridesConfigEndpoint()
    {
        var (endpoint, schema) = SchemaSource.Resolve(null, "cli.graphql", ConfigEndpoint, null);

        endpoint.ShouldBeNull();
        schema.ShouldBe("cli.graphql");
    }

    [Fact]
    public void CommandLineEndpoint_OverridesConfigSchema()
    {
        var (endpoint, schema) = SchemaSource.Resolve(CommandLineEndpoint, null, null, "config.graphql");

        endpoint.ShouldBe(CommandLineEndpoint);
        schema.ShouldBeNull();
    }

    [Fact]
    public void CommandLineSource_IgnoresInvalidConfigEndpoint()
    {
        var (endpoint, schema) = SchemaSource.Resolve(null, "cli.graphql", "not a uri", "config.graphql");

        endpoint.ShouldBeNull();
        schema.ShouldBe("cli.graphql");
    }

    [Fact]
    public void BothOnCommandLine_Fails()
    {
        var ex = Should.Throw<GeneratorConfigurationException>(
            () => SchemaSource.Resolve(CommandLineEndpoint, "cli.graphql", null, null));

        ex.Message.ShouldContain("Both an endpoint and a schema file");
    }

    [Fact]
    public void BothInConfig_Fails()
    {
        var ex = Should.Throw<GeneratorConfigurationException>(
            () => SchemaSource.Resolve(null, null, ConfigEndpoint, "config.graphql"));

        ex.Message.ShouldContain("Both an endpoint and a schema file");
    }

    [Fact]
    public void ConfigOnly_UsesConfigEndpoint()
    {
        var (endpoint, schema) = SchemaSource.Resolve(null, null, ConfigEndpoint, null);

        endpoint.ShouldBe(new Uri(ConfigEndpoint));
        schema.ShouldBeNull();
    }

    [Fact]
    public void ConfigOnly_UsesConfigSchema()
    {
        var (endpoint, schema) = SchemaSource.Resolve(null, null, null, "config.graphql");

        endpoint.ShouldBeNull();
        schema.ShouldBe("config.graphql");
    }

    [Fact]
    public void InvalidConfigEndpoint_Fails()
    {
        var ex = Should.Throw<GeneratorConfigurationException>(
            () => SchemaSource.Resolve(null, null, "not a uri", null));

        ex.Message.ShouldContain("not a valid absolute uri");
    }

    [Fact]
    public void Nothing_Fails()
    {
        var ex = Should.Throw<GeneratorConfigurationException>(() => SchemaSource.Resolve(null, null, null, null));

        ex.Message.ShouldContain("No endpoint given");
    }
}
