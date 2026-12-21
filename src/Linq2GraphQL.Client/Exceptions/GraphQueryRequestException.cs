using System.Net;

namespace Linq2GraphQL.Client;

/// <summary>
///     Thrown when a request did not get a GraphQL response: the server answered with an HTTP error and a body that
///     is not GraphQL, or the connection failed. A server that rejects a request with GraphQL <c>errors</c> causes a
///     <see cref="GraphQueryExecutionException" /> instead.
/// </summary>
public class GraphQueryRequestException : Exception
{
    public GraphQueryRequestException(string message, string query, Dictionary<string, object> variables) :
        base(message)
    {
        GraphQLQuery = query;
        GraphQLVariables = variables;
    }

    public GraphQueryRequestException(string message, string query, Dictionary<string, object> variables,
        Exception innerException) :
        base(message, innerException)
    {
        GraphQLQuery = query;
        GraphQLVariables = variables;
    }

    public GraphQueryRequestException(string message, string query, Dictionary<string, object> variables,
        HttpStatusCode? statusCode, string responseBody, Uri requestUri) :
        base(message)
    {
        GraphQLQuery = query;
        GraphQLVariables = variables;
        StatusCode = statusCode;
        ResponseBody = responseBody;
        RequestUri = requestUri;
    }

    public string GraphQLQuery { get; private set; }
    public Dictionary<string, object> GraphQLVariables { get; private set; }

    /// <summary>The HTTP status the server answered with; null when no response arrived.</summary>
    public HttpStatusCode? StatusCode { get; }

    /// <summary>
    ///     The body of the response, as text (at most 64 KB of it); null when no response arrived. The message has
    ///     only the start of it.
    /// </summary>
    public string ResponseBody { get; }

    /// <summary>The address the request was sent to; null when it is not known.</summary>
    public Uri RequestUri { get; }
}
