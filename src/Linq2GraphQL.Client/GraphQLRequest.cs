using System.Text.Json.Serialization;

namespace Linq2GraphQL.Client;

public class GraphQLRequest
{
    /// <summary>The GraphQL document. Left out of the request when null, as a persisted query's first request is.</summary>
    [JsonPropertyName("query")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string Query { get; set; }

    /// <summary>The name of the operation in <see cref="Query" /> to run. Left out of the request when null.</summary>
    [JsonPropertyName("operationName")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string OperationName { get; set; }

    [JsonPropertyName("variables")] public Dictionary<string, object> Variables { get; set; }

    /// <summary>
    ///     Request extensions, such as the hash of a persisted query. Left out of the request when null.
    /// </summary>
    [JsonPropertyName("extensions")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, object> Extensions { get; set; }

    /// <summary>
    ///     Whether this request is sent as an automatic persisted query: null follows
    ///     <see cref="GraphClientOptions.PersistedQueries" />. Not part of the request body.
    /// </summary>
    [JsonIgnore]
    internal bool? UsePersistedQuery { get; set; }
}
