using System.Net;
using System.Text;
using System.Text.Json;
using Linq2GraphQL.Client;
using Linq2GraphQL.TestClient;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Linq2GraphQL.Tests.Http;

/// <summary>A request as it went on the wire.</summary>
public sealed record RecordedHttpRequest(
    string Method,
    Uri Uri,
    string? Accept,
    string? ContentType,
    bool Preflight,
    string Body)
{
    /// <summary>The JSON body of a POST, or the parameters of a GET, as one JSON object.</summary>
    public JsonElement Json
    {
        get
        {
            if (Method == "GET")
            {
                var parameters = Uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
                    .Select(pair => pair.Split('=', 2))
                    .ToDictionary(pair => Uri.UnescapeDataString(pair[0]), pair => Uri.UnescapeDataString(pair[1]));
                var json = new StringBuilder("{");
                foreach (var (name, value) in parameters)
                {
                    if (json.Length > 1)
                    {
                        json.Append(',');
                    }

                    json.Append(JsonSerializer.Serialize(name)).Append(':');
                    json.Append(name is "variables" or "extensions" ? value : JsonSerializer.Serialize(value));
                }

                return JsonDocument.Parse(json.Append('}').ToString()).RootElement;
            }

            return JsonDocument.Parse(Body).RootElement;
        }
    }

    public string? Query => Json.TryGetProperty("query", out var query) ? query.GetString() : null;

    public string? OperationName =>
        Json.TryGetProperty("operationName", out var name) ? name.GetString() : null;

    public string? PersistedQueryHash =>
        Json.TryGetProperty("extensions", out var extensions) &&
        extensions.TryGetProperty("persistedQuery", out var persisted)
            ? persisted.GetProperty("sha256Hash").GetString()
            : null;
}

/// <summary>Records every request a client sends, before passing it on.</summary>
public sealed class RecordingHttpHandler : DelegatingHandler
{
    private readonly List<RecordedHttpRequest> requests = [];

    public IReadOnlyList<RecordedHttpRequest> Requests
    {
        get
        {
            lock (requests)
            {
                return requests.ToList();
            }
        }
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var body = request.Content == null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
        var record = new RecordedHttpRequest(request.Method.Method, request.RequestUri!,
            request.Headers.Accept.Count == 0 ? null : request.Headers.Accept.ToString(),
            request.Content?.Headers.ContentType?.MediaType,
            request.Headers.Contains("GraphQL-preflight"), body);

        lock (requests)
        {
            requests.Add(record);
        }

        return await base.SendAsync(request, cancellationToken);
    }
}

/// <summary>Answers every request with the same response, after recording it.</summary>
public sealed class StubHttpHandler(Func<HttpRequestMessage, (HttpStatusCode Status, string Body)> respond)
    : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var (status, body) = respond(request);
        return Task.FromResult(new HttpResponseMessage(status)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"), RequestMessage = request
        });
    }
}

/// <summary>The in-memory test server, with a recorder in front of every client made from it.</summary>
public sealed class HttpTestServer : IDisposable
{
    public static readonly Uri BaseAddress = new("https://localhost:7184/graphql/");

    private readonly WebApplicationFactory<Program> application = new();
    private readonly IServiceProvider services = new ServiceCollection().AddMemoryCache().BuildServiceProvider();

    public RecordingHttpHandler Recorder { get; } = new();

    public HttpTestServer()
    {
        Recorder.InnerHandler = application.Server.CreateHandler();
    }

    public SampleClient CreateClient(GraphClientOptions? options = null, Uri? baseAddress = null)
    {
        return CreateClient(Recorder, options, baseAddress);
    }

    public SampleClient CreateClient(HttpMessageHandler handler, GraphClientOptions? options = null,
        Uri? baseAddress = null)
    {
        var httpClient = new HttpClient(handler, disposeHandler: false) { BaseAddress = baseAddress ?? BaseAddress };
        return new SampleClient(httpClient, Options.Create(options ?? new GraphClientOptions()), services);
    }

    public void Dispose()
    {
        application.Dispose();
    }
}
