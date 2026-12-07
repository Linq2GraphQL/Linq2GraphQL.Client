namespace Linq2GraphQL.Generator;

/// <summary>
/// Where the schema comes from: an endpoint to introspect or an SDL file. The two are one setting, so
/// a source given on the command line replaces the config file's source as a whole: an endpoint
/// argument overrides <c>schema</c> in the file and <c>--schema</c> overrides <c>endpoint</c> in it.
/// Giving both is an error only when both come from the same place.
/// </summary>
public static class SchemaSource
{
    /// <summary>
    /// Returns the endpoint to introspect (and a null schema file), or the schema file (and a null endpoint).
    /// </summary>
    public static (Uri Endpoint, string SchemaFile) Resolve(Uri commandLineEndpoint, string commandLineSchema,
        string configEndpoint, string configSchema)
    {
        if (commandLineEndpoint != null || !string.IsNullOrWhiteSpace(commandLineSchema))
        {
            return Pick(commandLineEndpoint, commandLineSchema);
        }

        Uri configUri = null;
        if (!string.IsNullOrWhiteSpace(configEndpoint) &&
            !Uri.TryCreate(configEndpoint, UriKind.Absolute, out configUri))
        {
            throw new GeneratorConfigurationException($"\"endpoint\" is not a valid absolute uri: {configEndpoint}");
        }

        if (configUri == null && string.IsNullOrWhiteSpace(configSchema))
        {
            throw new GeneratorConfigurationException(
                "No endpoint given. Pass it as the first argument, set \"endpoint\" in the config file, " +
                "or generate from a schema file with --schema.");
        }

        return Pick(configUri, configSchema);
    }

    private static (Uri, string) Pick(Uri endpoint, string schema)
    {
        var hasSchema = !string.IsNullOrWhiteSpace(schema);
        if (endpoint != null && hasSchema)
        {
            throw new GeneratorConfigurationException(
                "Both an endpoint and a schema file are given. Use one of them.");
        }

        return hasSchema ? (null, schema) : (endpoint, null);
    }
}
