using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Linq2GraphQL.Client.Converters;
using Linq2GraphQL.Client.Schema;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Linq2GraphQL.Client;

public class GraphClient
{
    private readonly IMemoryCache cache;
    private readonly IOptions<GraphClientOptions> options;
    private readonly bool includeDeprecated;

    /// <summary>
    /// Constructor for backward compatibility with code compiled against 0.13.83 and earlier.
    /// This constructor calls the 4-parameter constructor with includeDeprecated = false.
    /// </summary>
    public GraphClient(HttpClient httpClient, IOptions<GraphClientOptions> options, IServiceProvider provider)
        : this(httpClient, options, provider, false)
    {
    }

    /// <summary>
    /// Constructor with optional includeDeprecated parameter.
    /// </summary>
    public GraphClient(HttpClient httpClient, IOptions<GraphClientOptions> options, IServiceProvider provider,
        bool includeDeprecated = false)
        : this(httpClient, options, provider, includeDeprecated, null)
    {
    }

    /// <summary>
    /// Constructor for generated clients that bring JSON metadata for their types.
    /// </summary>
    /// <remarks>
    /// The type info resolver describes the client's types to System.Text.Json, usually the generated
    /// <c>JsonSerializerContext</c>, so their metadata is not built with reflection. Types it does not know fall
    /// back to reflection. Clients given the same resolver instance share one <see cref="SerializerOptions"/> and
    /// its metadata cache. Null uses reflection only.
    /// </remarks>
    public GraphClient(HttpClient httpClient, IOptions<GraphClientOptions> options, IServiceProvider provider,
        bool includeDeprecated, IJsonTypeInfoResolver typeInfoResolver)
    {
        this.options = options;
        this.includeDeprecated = includeDeprecated;
        if (options.Value.UseSafeMode)
        {
            cache = provider.GetRequiredService<IMemoryCache>();
        }

        HttpClient = httpClient;

        // Shared frozen options: one metadata cache per resolver instead of one per request.
        SerializerOptions = Common.ClientJson.For(typeInfoResolver);

        SubscriptionUrl = GetSubscriptionUrl();
    }

    private GraphClient(GraphClient source, Func<HttpRequestMessage, CancellationToken, ValueTask> configureRequest)
    {
        options = source.options;
        includeDeprecated = source.includeDeprecated;
        cache = source.cache;
        HttpClient = source.HttpClient;
        SerializerOptions = source.SerializerOptions;
        SubscriptionUrl = source.SubscriptionUrl;
        requestConfigurations = [..source.requestConfigurations, configureRequest];
    }

    /// <summary>
    /// Hooks added with <see cref="WithRequestConfiguration"/>, run in order after
    /// <see cref="GraphClientOptions.ConfigureRequest"/>.
    /// </summary>
    private readonly Func<HttpRequestMessage, CancellationToken, ValueTask>[] requestConfigurations = [];

    /// <summary>
    /// A client that shares this client's HttpClient, options, schema cache and serializer settings, and also
    /// runs <paramref name="configureRequest"/> on every request it sends, after the hooks already in place.
    /// Use it for per-user or per-conversation headers such as an access token. Creating one is cheap, and
    /// this client is not changed.
    /// </summary>
    public GraphClient WithRequestConfiguration(Func<HttpRequestMessage, CancellationToken, ValueTask> configureRequest)
    {
        ArgumentNullException.ThrowIfNull(configureRequest);
        return new GraphClient(this, configureRequest);
    }

    /// <summary>
    /// Executes a query written as GraphQL text and returns the whole <c>data</c> object as JSON, together
    /// with any errors and extensions. GraphQL errors, including a server rejecting the document, are
    /// returned in the result rather than thrown; only transport failures throw
    /// <see cref="GraphQueryRequestException"/>. The request goes through the same hooks as typed queries.
    /// </summary>
    public Task<GraphResult<JsonElement>> ExecuteAsync(string query, IDictionary<string, object> variables = null,
        CancellationToken cancellationToken = default)
    {
        return ExecuteAsync(query, variables, null, null, cancellationToken);
    }

    /// <inheritdoc cref="ExecuteAsync(string, IDictionary{string, object}, CancellationToken)"/>
    /// <param name="query">The GraphQL document.</param>
    /// <param name="variables">The operation's variables, or null.</param>
    /// <param name="operationName">
    /// The operation to run, sent as the request's <c>operationName</c>; null sends none. It must name an operation
    /// in <paramref name="query"/>: the text is sent as it is.
    /// </param>
    /// <param name="usePersistedQuery">
    /// Whether to send the query as an automatic persisted query; null follows
    /// <see cref="GraphClientOptions.PersistedQueries"/>.
    /// </param>
    /// <param name="cancellationToken">Cancels the request.</param>
    public Task<GraphResult<JsonElement>> ExecuteAsync(string query, IDictionary<string, object> variables,
        string operationName, bool? usePersistedQuery = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(query);
        if (operationName != null)
        {
            OperationNameRules.Validate(operationName, nameof(operationName));
        }

        var request = new GraphQLRequest
        {
            Query = query,
            OperationName = operationName,
            UsePersistedQuery = usePersistedQuery,
            Variables = variables == null ? null : new Dictionary<string, object>(variables)
        };
        return new QueryExecutor<JsonElement>(this).ExecuteDocumentAsync(request, cancellationToken);
    }

    public string SubscriptionUrl { get; }
    public SubscriptionProtocol SubscriptionProtocol => options.Value.SubscriptionProtocol;
    public HttpClient HttpClient { get; }
    public JsonSerializerOptions SerializerOptions { get; }

    internal GraphClientOptions ClientOptions => options.Value;

    /// <summary>
    ///     The name of an operation with these root fields: <paramref name="explicitName" /> when set, else the
    ///     provider's, else the one <see cref="GraphClientOptions.OperationNames" /> gives. Null sends the
    ///     operation without a name.
    /// </summary>
    internal string GetOperationName(OperationType operationType, IReadOnlyList<string> rootFields, bool isBatch,
        string explicitName = null)
    {
        if (explicitName != null)
        {
            return explicitName;
        }

        if (options.Value.OperationNameProvider is { } provider &&
            provider(new OperationNameContext(operationType, rootFields, isBatch)) is { } provided)
        {
            return OperationNameRules.Validate(provided, nameof(GraphClientOptions.OperationNameProvider));
        }

        return options.Value.OperationNames == OperationNaming.RootField
            ? OperationNameRules.FromRootFields(rootFields, isBatch)
            : null;
    }

    private int acceptedBatchSize;

    /// <summary>
    /// The largest number of merged queries the server accepted after rejecting a bigger batch request, or null
    /// when no batch request has been rejected yet.
    /// </summary>
    internal int? AcceptedBatchSize => acceptedBatchSize == 0 ? null : acceptedBatchSize;

    internal void RememberAcceptedBatchSize(int size)
    {
        int current;
        do
        {
            current = acceptedBatchSize;
            if (current != 0 && current <= size)
            {
                return;
            }
        } while (Interlocked.CompareExchange(ref acceptedBatchSize, size, current) != current);
    }


    /// <summary>
    ///     The <c>connection_init</c> payload delegate from <see cref="GraphClientOptions.ConnectionInitPayload"/>,
    ///     exposed for callers that build transports by hand. The obsolete
    ///     <see cref="WSConnectionInitPayload"/> is the fallback when this is null.
    /// </summary>
    public Func<GraphClient, CancellationToken, ValueTask<object>> ConnectionInitPayload =>
        options.Value.ConnectionInitPayload;

    [Obsolete("Use ConnectionInitPayload instead: it can return any JSON object (an authorization payload, "
              + "for example), not just a GraphQLRequest.")]
    public Func<GraphClient, Task<GraphQLRequest>> WSConnectionInitPayload => options.Value.WSConnectionInitPayload;

    internal async ValueTask<object> GetConnectionInitPayloadAsync(CancellationToken cancellationToken)
    {
        if (options.Value.ConnectionInitPayload is { } payload)
        {
            return await payload(this, cancellationToken).ConfigureAwait(false);
        }

#pragma warning disable CS0618 // WSConnectionInitPayload is the legacy shape, kept for source compatibility.
        if (options.Value.WSConnectionInitPayload is { } legacy)
        {
            return await legacy(this).ConfigureAwait(false);
        }
#pragma warning restore CS0618

        return null;
    }

    internal async ValueTask ConfigureRequestAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (options.Value.ConfigureRequest is { } configureRequest)
        {
            await configureRequest(request, cancellationToken);
        }

        foreach (var requestConfiguration in requestConfigurations)
        {
            await requestConfiguration(request, cancellationToken);
        }
    }

    private string GetSubscriptionUrl()
    {
        var baseAddress = HttpClient?.BaseAddress;
        if (baseAddress == null)
        {
            throw new ArgumentException(
                HttpClient == null
                    ? "The client needs an HttpClient whose BaseAddress is the GraphQL endpoint."
                    : "The HttpClient has no BaseAddress. Set it to the GraphQL endpoint, such as "
                      + "https://example.com/graphql/.",
                "httpClient");
        }

        if (SubscriptionProtocol == SubscriptionProtocol.ServerSentEvents)
        {
            return baseAddress.ToString();
        }

        return baseAddress.Scheme switch
        {
            "http" => new UriBuilder(baseAddress) { Scheme = "ws" }.Uri.ToString(),
            "https" => new UriBuilder(baseAddress) { Scheme = "wss" }.Uri.ToString(),
            _ => throw new ArgumentException(
                $"The HttpClient's BaseAddress {baseAddress} uses the scheme '{baseAddress.Scheme}'. A GraphQL "
                + "endpoint is an http or https address.", "httpClient")
        };
    }

    public Task<GraphQLSchema> GetSchemaForSafeModeAsync()
    {
        return GetSchemaForSafeModeAsync(CancellationToken.None);
    }

    /// <summary>
    /// The schema safe mode validates against, fetched once and cached per base address, deprecated-fields
    /// flag and schema cache key. Returns null when <see cref="GraphClientOptions.UseSafeMode"/> is off.
    /// </summary>
    /// <remarks>
    /// <paramref name="cancellationToken"/> cancels only this caller's schema query. That is safe with
    /// <c>IMemoryCache.GetOrCreateAsync</c>: it does not share one in-flight fetch between callers (each
    /// cache miss runs its own factory), and a factory that throws, including on cancellation, stores
    /// nothing, so a cancelled fetch is never cached. If the fetch is ever made shared (single-flight),
    /// it must not run on one caller's token; each caller would then stop waiting with
    /// <c>Task.WaitAsync(cancellationToken)</c> instead.
    /// </remarks>
    public async Task<GraphQLSchema> GetSchemaForSafeModeAsync(CancellationToken cancellationToken)
    {
        if (!options.Value.UseSafeMode)
        {
            return null;
        }

        // The schema type is part of the key: clients that carry their own copy of the runtime
        // share the app's IMemoryCache but cannot read each other's GraphQLSchema.
        var cacheKey = $"Linq2GraphQL_Schema:{typeof(GraphQLSchema).AssemblyQualifiedName}:{HttpClient.BaseAddress}:{includeDeprecated}:{options.Value.SchemaCacheKey}";

        return await cache.GetOrCreateAsync(cacheKey, async entry =>
        {
            var executor = new QueryExecutor<GraphQLSchema>(this);

            string query;
            if (includeDeprecated)
            {
                query = Helpers.SchemaQueryIncludeDeprecated;
            }
            else
            {
                query = Helpers.SchemaQuery;
            }

            var graphRequest = options.Value.OperationNames == OperationNaming.None
                ? new GraphQLRequest { Query = query }
                : new GraphQLRequest
                {
                    Query = "query " + OperationNameRules.IntrospectionQuery + " " + query,
                    OperationName = OperationNameRules.IntrospectionQuery
                };
            return (await executor.ExecuteRequestAsync("__schema", graphRequest, cancellationToken)).Data;
        });
    }
}