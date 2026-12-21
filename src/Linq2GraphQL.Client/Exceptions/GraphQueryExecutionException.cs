using System.Text.Json.Serialization;

namespace Linq2GraphQL.Client;

/// <summary>
///     Thrown when the server answered with GraphQL <c>errors</c>: the request reached it and was read as GraphQL,
///     but the operation failed in part or in full. The message summarizes the errors, with each one's path and
///     code; <see cref="Errors" /> has them in full.
/// </summary>
public class GraphQueryExecutionException : Exception
{
    public GraphQueryExecutionException(string query, Dictionary<string, object> variables) : base(
        "Unexpected error response received from server.")
    {
        GraphQLQuery = query;
        GraphQLVariables = variables;
    }

    public GraphQueryExecutionException(IEnumerable<GraphQueryError> errors, string query,
        Dictionary<string, object> variables)
        : this(errors?.ToList() ?? [], query, variables)
    {
    }

    private GraphQueryExecutionException(List<GraphQueryError> errors, string query,
        Dictionary<string, object> variables)
        : base(GraphErrorMessages.ForErrors(errors, OperationNameRules.FromText(query)))
    {
        Errors = errors;
        GraphQLQuery = query;
        GraphQLVariables = variables;
    }

    public string GraphQLQuery { get; private set; }
    public Dictionary<string, object> GraphQLVariables { get; private set; }

    public IEnumerable<GraphQueryError> Errors { get; private set; }

    /// <summary>
    ///     The code of the first error that has one the client recognizes (see <see cref="GraphQueryError.ErrorCode" />),
    ///     or <see cref="GraphErrorCode.Unknown" />.
    /// </summary>
    public GraphErrorCode ErrorCode =>
        Errors?.Select(error => error?.ErrorCode ?? GraphErrorCode.Unknown)
            .FirstOrDefault(code => code != GraphErrorCode.Unknown) ?? GraphErrorCode.Unknown;

    /// <summary>The name of the operation that failed, read from <see cref="GraphQLQuery" />; null when it has none.</summary>
    public string OperationName => OperationNameRules.FromText(GraphQLQuery);
}

public class GraphQueryError
{
    [JsonPropertyName("message")] public string Message { get; set; }

    [JsonPropertyName("locations")] public ErrorLocation[] Locations { get; set; }

    [JsonPropertyName("path")] public List<object> Path { get; set; }

    [JsonPropertyName("extensions")] public Dictionary<string, object> Extensions { get; set; }

    public GraphErrorCode ErrorCode =>
        Extensions?.TryGetValue("code", out var codeObj) == true
            ? GraphErrorCodeClassifier.Classify(codeObj?.ToString())
            : GraphErrorCode.Unknown;

    /// <summary>The error's message with its path, code and location, as the exception message shows it.</summary>
    public override string ToString()
    {
        return GraphErrorMessages.Describe(this);
    }
}

public class ErrorLocation
{
    [JsonPropertyName("line")] public int Line { get; set; }

    [JsonPropertyName("column")] public int Column { get; set; }
}
