using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Linq2GraphQL.Client.Common;

namespace Linq2GraphQL.Client;

/// <summary>
///     A response body read into a pooled buffer, with the status it came with. Parse it before
///     <see cref="Dispose" />: the buffer goes back to the pool.
/// </summary>
internal sealed class GraphHttpResponse(
    HttpStatusCode statusCode,
    ResponseBuffer body,
    string contentType = null,
    Uri requestUri = null) : IDisposable
{
    public HttpStatusCode StatusCode { get; } = statusCode;

    /// <summary>The media type of the body, such as <c>application/json</c>; null when the server sent none.</summary>
    public string ContentType { get; } = contentType;

    /// <summary>The address the request went to, after any redirects.</summary>
    public Uri RequestUri { get; } = requestUri;

    public bool IsSuccessStatusCode => (int)StatusCode is >= 200 and <= 299;

    public ReadOnlySpan<byte> Body => body.Span;

    public void Dispose()
    {
        body.Dispose();
    }
}

/// <summary>
///     Turns a <see cref="GraphQLRequest" /> into HTTP and reads the response body. Every request path (typed
///     queries, <see cref="GraphClient.ExecuteAsync(string, IDictionary{string, object}, CancellationToken)" /> and batches) sends through here, so how a request goes on
///     the wire is decided in one place: the Accept header, POST or GET, automatic persisted queries and multipart
///     uploads. Each caller parses the body itself, with <see cref="GraphEnvelopeReader" />.
/// </summary>
internal static class GraphRequestSender
{
    /// <summary>The GraphQL-over-HTTP media type first, plain JSON for servers that predate it.</summary>
    private static readonly MediaTypeWithQualityHeaderValue[] AcceptedMediaTypes =
    [
        new("application/graphql-response+json"),
        new("application/json", 0.9)
    ];

    /// <summary>
    ///     The base addresses whose server answered that it does not support persisted queries. A static of this
    ///     type, so a standalone copy of the runtime keeps its own.
    /// </summary>
    private static readonly ConcurrentDictionary<string, bool> PersistedQueriesUnsupported = new();

    /// <summary>
    ///     Sends <paramref name="graphRequest" /> and reads the whole response body. <c>HttpClient.Timeout</c>
    ///     covers reading the body too, and running out of it throws <see cref="TaskCanceledException" /> with a
    ///     <see cref="TimeoutException" /> inside, the way <see cref="HttpClient" /> reports a timeout.
    /// </summary>
    /// <param name="client">The client whose HttpClient, options and request hooks are used.</param>
    /// <param name="graphRequest">The request to send.</param>
    /// <param name="operationType">The request's operation, or null when it is not known (GraphQL text).</param>
    /// <param name="cancellationToken">Cancels sending and reading.</param>
    internal static async Task<GraphHttpResponse> SendAsync(GraphClient client, GraphQLRequest graphRequest,
        OperationType? operationType, CancellationToken cancellationToken)
    {
        var files = GraphFileCollector.Collect(graphRequest.Variables);
        if (files.Count > 0)
        {
            // A stream cannot be read twice, so uploads skip the persisted-query retry; and files never go in a URL.
            return await SendOnceAsync(client, CreateMultipartRequest(client, graphRequest, files), cancellationToken);
        }

        var options = client.ClientOptions;
        var isQuery = operationType == OperationType.Query;

        if (!UsesPersistedQuery(client, graphRequest, operationType))
        {
            return await SendOnceAsync(client,
                CreateRequest(client, graphRequest, isQuery && options.QueryHttpMethod == GraphHttpMethod.Get),
                cancellationToken);
        }

        var persistedQuery = new Dictionary<string, object>
        {
            ["version"] = 1,
            ["sha256Hash"] = Sha256Hex(graphRequest.Query)
        };
        var extensions = graphRequest.Extensions == null
            ? new Dictionary<string, object>()
            : new Dictionary<string, object>(graphRequest.Extensions);
        extensions["persistedQuery"] = persistedQuery;

        var hashOnly = new GraphQLRequest
        {
            OperationName = graphRequest.OperationName,
            Variables = graphRequest.Variables,
            Extensions = extensions
        };

        var response = await SendOnceAsync(client,
            CreateRequest(client, hashOnly, isQuery && options.QueryHttpMethod != GraphHttpMethod.Post),
            cancellationToken);

        var answer = ReadPersistedQueryAnswer(response, client.SerializerOptions);
        if (answer == PersistedQueryAnswer.Result)
        {
            return response;
        }

        response.Dispose();

        GraphQLRequest withQuery;
        if (answer == PersistedQueryAnswer.NotSupported)
        {
            PersistedQueriesUnsupported[BaseAddressKey(client)] = true;
            withQuery = graphRequest;
        }
        else
        {
            withQuery = new GraphQLRequest
            {
                Query = graphRequest.Query,
                OperationName = graphRequest.OperationName,
                Variables = graphRequest.Variables,
                Extensions = extensions
            };
        }

        return await SendOnceAsync(client,
            CreateRequest(client, withQuery, isQuery && options.QueryHttpMethod == GraphHttpMethod.Get),
            cancellationToken);
    }

    private static bool UsesPersistedQuery(GraphClient client, GraphQLRequest graphRequest,
        OperationType? operationType)
    {
        return (graphRequest.UsePersistedQuery
                ?? client.ClientOptions.PersistedQueries == PersistedQueryMode.Automatic)
               && !string.IsNullOrEmpty(graphRequest.Query)
               && operationType != OperationType.Subscription
               && !PersistedQueriesUnsupported.ContainsKey(BaseAddressKey(client));
    }

    private static string BaseAddressKey(GraphClient client)
    {
        return client.HttpClient.BaseAddress?.AbsoluteUri ?? "";
    }

    /// <summary>The lowercase hex SHA-256 of the UTF-8 query text, as the persisted query protocol defines it.</summary>
    internal static string Sha256Hex(string query)
    {
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(query)));
    }

    private enum PersistedQueryAnswer
    {
        /// <summary>The server ran the query, or failed it for another reason: the response is the result.</summary>
        Result,

        /// <summary>The server does not know the hash yet: send the query text with it.</summary>
        NotFound,

        /// <summary>The server does not support persisted queries: send the query text without the hash.</summary>
        NotSupported
    }

    private static PersistedQueryAnswer ReadPersistedQueryAnswer(GraphHttpResponse response,
        JsonSerializerOptions options)
    {
        var (errors, hasData) = GraphEnvelopeReader.TryReadErrors(response.Body, options);
        if (hasData || errors is not { Count: > 0 })
        {
            return PersistedQueryAnswer.Result;
        }

        if (errors.Any(IsNotFound))
        {
            return PersistedQueryAnswer.NotFound;
        }

        return errors.Any(IsNotSupported) ? PersistedQueryAnswer.NotSupported : PersistedQueryAnswer.Result;
    }

    private static bool IsNotFound(GraphQueryError error)
    {
        return error.ErrorCode == GraphErrorCode.PersistedQueryNotFound
               || string.Equals(error.Message, "PersistedQueryNotFound", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsNotSupported(GraphQueryError error)
    {
        return error.ErrorCode == GraphErrorCode.PersistedQueryMismatch
               || string.Equals(error.Message, "PersistedQueryNotSupported", StringComparison.OrdinalIgnoreCase);
    }

    private static HttpRequestMessage CreateRequest(GraphClient client, GraphQLRequest graphRequest, bool useGet)
    {
        if (useGet && TryCreateGetUri(client, graphRequest) is { } uri)
        {
            return new HttpRequestMessage(HttpMethod.Get, uri);
        }

        return new HttpRequestMessage(HttpMethod.Post, "")
        {
            Content = JsonContent.Create(graphRequest, options: client.SerializerOptions)
        };
    }

    /// <summary>
    ///     The URL of a GET request for <paramref name="graphRequest" /> under the GraphQL-over-HTTP spec, or null
    ///     when it would be longer than <see cref="GraphClientOptions.MaxGetUrlLength" />.
    /// </summary>
    private static Uri TryCreateGetUri(GraphClient client, GraphQLRequest graphRequest)
    {
        var parameters = new List<string>(4);
        if (graphRequest.Query != null)
        {
            parameters.Add("query=" + Uri.EscapeDataString(graphRequest.Query));
        }

        if (graphRequest.OperationName != null)
        {
            parameters.Add("operationName=" + Uri.EscapeDataString(graphRequest.OperationName));
        }

        if (graphRequest.Variables is { Count: > 0 })
        {
            parameters.Add("variables=" + Uri.EscapeDataString(
                JsonSerializer.Serialize(graphRequest.Variables, client.SerializerOptions)));
        }

        if (graphRequest.Extensions is { Count: > 0 })
        {
            parameters.Add("extensions=" + Uri.EscapeDataString(
                JsonSerializer.Serialize(graphRequest.Extensions, client.SerializerOptions)));
        }

        var builder = new UriBuilder(client.HttpClient.BaseAddress!);
        var existing = builder.Query.TrimStart('?');
        var added = string.Join('&', parameters);
        builder.Query = existing.Length == 0 ? added : existing + "&" + added;

        var uri = builder.Uri;
        return uri.AbsoluteUri.Length <= client.ClientOptions.MaxGetUrlLength ? uri : null;
    }

    /// <summary>A request under the GraphQL multipart request spec: operations, map, then one part per file.</summary>
    private static HttpRequestMessage CreateMultipartRequest(GraphClient client, GraphQLRequest graphRequest,
        List<(GraphFile File, List<string> Paths)> files)
    {
        var map = new Dictionary<string, List<string>>(files.Count);
        for (var index = 0; index < files.Count; index++)
        {
            map[index.ToString()] = files[index].Paths;
        }

        var content = new MultipartFormDataContent
        {
            // The files serialize as null: their parts carry them, and the map says where they go.
            { JsonContent.Create(graphRequest, options: client.SerializerOptions), "operations" },
            { JsonContent.Create(map, options: client.SerializerOptions), "map" }
        };

        for (var index = 0; index < files.Count; index++)
        {
            var file = files[index].File;
            content.Add(file.CreateContent(), index.ToString(), file.FileName);
        }

        var request = new HttpRequestMessage(HttpMethod.Post, "") { Content = content };

        // Servers such as Hot Chocolate refuse a multipart request without it, as protection against CSRF.
        request.Headers.Add("GraphQL-preflight", "1");
        return request;
    }

    private static async Task<GraphHttpResponse> SendOnceAsync(GraphClient client, HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        using (request)
        {
            if (client.HttpClient.DefaultRequestHeaders.Accept.Count == 0)
            {
                foreach (var mediaType in AcceptedMediaTypes)
                {
                    request.Headers.Accept.Add(mediaType);
                }
            }

            // After the defaults, so a hook can replace them; run for every attempt, so a retry gets fresh headers.
            await client.ConfigureRequestAsync(request, cancellationToken);

            // With ResponseHeadersRead, HttpClient.Timeout only covers the time until the
            // headers arrive. Extend it over reading the body with a linked token source.
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            if (client.HttpClient.Timeout != Timeout.InfiniteTimeSpan)
            {
                timeoutCts.CancelAfter(client.HttpClient.Timeout);
            }

            try
            {
                using var response = await client.HttpClient.SendAsync(request,
                    HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token);
                var body = await ResponseBuffer.ReadAsync(response.Content, timeoutCts.Token);
                return new GraphHttpResponse(response.StatusCode, body, response.Content.Headers.ContentType?.MediaType,
                    response.RequestMessage?.RequestUri ?? request.RequestUri);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // Only the timeout fired — surface it the way HttpClient does.
                throw new TaskCanceledException("The request timed out.", new TimeoutException());
            }
        }
    }
}
