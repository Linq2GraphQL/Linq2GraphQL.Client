using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace Linq2GraphQL.Client;

/// <remarks>
///     Every response path parses the GraphQL envelope with <see cref="Common.GraphEnvelopeReader"/>;
///     do not add a second envelope parser here.
/// </remarks>
public class QueryExecutor<T>
{
    private readonly GraphClient client;

    internal QueryExecutor(GraphClient client)
    {
        this.client = client;
    }

    internal async Task<GraphResult<T>> ExecuteRequestAsync(string name, GraphQLRequest graphRequest,
        CancellationToken cancellationToken = default, OperationType operationType = OperationType.Query)
    {
        var result = await ExecuteRawAsync(name, graphRequest, cancellationToken, operationType);

        if (result.HasErrors)
        {
            throw new GraphQueryExecutionException(result.Errors, graphRequest.Query, graphRequest.Variables);
        }

        return result;
    }

    internal async Task<GraphResult<T>> ExecuteRawAsync(string name, GraphQLRequest graphRequest,
        CancellationToken cancellationToken = default, OperationType operationType = OperationType.Query)
    {
        using var response = await GraphRequestSender.SendAsync(client, graphRequest, operationType,
            cancellationToken);
        if (response.IsSuccessStatusCode)
        {
            return Common.GraphEnvelopeReader.Read<T>(response.Body, name, client.SerializerOptions);
        }

        return Common.GraphEnvelopeReader.TryReadRejected<T>(response.Body, name, client.SerializerOptions)
               ?? throw RequestFailure(response, graphRequest);
    }

    private const int MaxErrorMessageLength = 4096;

    private static GraphQueryRequestException RequestFailure(GraphHttpResponse response, GraphQLRequest graphRequest)
    {
        var content = Encoding.UTF8.GetString(response.Body);
        if (content.Length > MaxErrorMessageLength)
        {
            content = content[..MaxErrorMessageLength] + "...(truncated)";
        }

        return new GraphQueryRequestException($"Http error! Status code {response.StatusCode} Error: {content}",
            graphRequest.Query, graphRequest.Variables);
    }

    /// <summary>
    /// Sends a request and returns the whole <c>data</c> object as JSON, for queries written as text rather
    /// than built from expressions.
    /// </summary>
    internal async Task<GraphResult<JsonElement>> ExecuteDocumentAsync(GraphQLRequest graphRequest,
        CancellationToken cancellationToken = default)
    {
        // The operation is GraphQL text the caller wrote: only a plain query is recognized, so anything else is
        // sent the way every request was before GET existed.
        using var response = await GraphRequestSender.SendAsync(client, graphRequest,
            OperationNameRules.IsPlainQuery(graphRequest.Query) ? OperationType.Query : null, cancellationToken);
        if (response.IsSuccessStatusCode)
        {
            return Common.GraphEnvelopeReader.ReadDocument(response.Body, client.SerializerOptions, out _);
        }

        return Common.GraphEnvelopeReader.TryReadRejected<JsonElement>(response.Body, null, client.SerializerOptions)
               ?? throw RequestFailure(response, graphRequest);
    }

    public T ProcessResponse(string con, string name, GraphQLRequest request)
    {
        var result = ProcessResponseFull(con, name);

        if (result.HasErrors)
        {
            throw new GraphQueryExecutionException(result.Errors, request.Query, request.Variables);
        }

        return result.Data;
    }

    /// <summary>
    ///     Parses a response from an already-materialized <see cref="JsonElement"/> root
    ///     (the full envelope) and throws <see cref="GraphQueryExecutionException"/> on errors.
    /// </summary>
    public T ProcessResponse(JsonElement root, string name, GraphQLRequest request)
    {
        var result = ProcessResponseFull(root, name);

        if (result.HasErrors)
        {
            throw new GraphQueryExecutionException(result.Errors, request.Query, request.Variables);
        }

        return result.Data;
    }

    /// <summary>
    ///     Parses a response envelope from raw UTF-8 bytes (used by the SSE byte path):
    ///     only the requested root field is deserialized — no JsonDocument and no UTF-16
    ///     round trip, matching the query path.
    /// </summary>
    public T ProcessResponse(byte[] utf8Json, string name, GraphQLRequest request)
    {
        var result = Common.GraphEnvelopeReader.Read<T>(utf8Json, name, client.SerializerOptions);

        if (result.HasErrors)
        {
            throw new GraphQueryExecutionException(result.Errors, request.Query, request.Variables);
        }

        return result.Data;
    }

    /// <summary>
    ///     Full-envelope parse from raw UTF-8 bytes (SSE/WS byte path). Returns data and
    ///     errors together and never throws on GraphQL <c>errors</c>.
    /// </summary>
    public GraphResult<T> ProcessResponseFull(byte[] utf8Json, string name)
    {
        return Common.GraphEnvelopeReader.Read<T>(utf8Json, name, client.SerializerOptions);
    }

    /// <summary>
    ///     Full-envelope parse from a JSON string. Transcodes to UTF-8 and goes through the same
    ///     parser as every other response path. An empty string yields a result with no data and
    ///     no errors.
    /// </summary>
    public GraphResult<T> ProcessResponseFull(string con, string name)
    {
        ArgumentNullException.ThrowIfNull(con);
        using var body = Common.ResponseBuffer.FromString(con);
        return Common.GraphEnvelopeReader.Read<T>(body.Span, name, client.SerializerOptions);
    }

    /// <summary>
    ///     Full-envelope parse from an already-materialized <see cref="JsonElement"/> root. The
    ///     element's raw UTF-8 text is handed to the same parser as every other response path.
    /// </summary>
    public GraphResult<T> ProcessResponseFull(JsonElement root, string name)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException("GraphQL response envelope must be a JSON object.");
        }

        return Common.GraphEnvelopeReader.Read<T>(JsonMarshal.GetRawUtf8Value(root), name, client.SerializerOptions);
    }
}
