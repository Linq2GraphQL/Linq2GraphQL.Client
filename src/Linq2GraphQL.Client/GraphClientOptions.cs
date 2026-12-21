namespace Linq2GraphQL.Client;

/// <summary>
///     What happens when the subscription event buffer (SubscriptionMaxBufferedEvents)
///     overflows because the observer cannot keep up.
/// </summary>
public enum SubscriptionOverflowPolicy
{
    /// <summary>Fault the subscription with an InvalidOperationException (default - never drops events silently).</summary>
    Fault = 0,

    /// <summary>Drop the oldest queued events to make room; the newest events are always delivered.</summary>
    DropOldest,

    /// <summary>Keep only the most recent event; observers that only need the latest value.</summary>
    KeepLatest,
}

/// <summary>Whether the client uses automatic persisted queries (see <see cref="GraphClientOptions.PersistedQueries"/>).</summary>
public enum PersistedQueryMode
{
    /// <summary>Every request carries the full query text. The default.</summary>
    Off = 0,

    /// <summary>
    ///     A request first carries only the SHA-256 hash of its query text, and the text too only when the server
    ///     answers that it does not know the hash yet (the Apollo automatic persisted query protocol).
    /// </summary>
    Automatic
}

/// <summary>How queries are sent over HTTP (see <see cref="GraphClientOptions.QueryHttpMethod"/>).</summary>
public enum GraphHttpMethod
{
    /// <summary>Every request is a POST with a JSON body. The default.</summary>
    Post = 0,

    /// <summary>
    ///     Queries are sent as GET, with the request in the URL, so HTTP caches can keep the responses. Mutations,
    ///     subscriptions, uploads and requests whose URL would be longer than
    ///     <see cref="GraphClientOptions.MaxGetUrlLength"/> are sent as POST.
    /// </summary>
    Get,

    /// <summary>
    ///     With <see cref="PersistedQueryMode.Automatic"/>, the first request of a query, which carries only its
    ///     hash, is a GET; the request that carries the query text is a POST. Query text never goes in a URL.
    /// </summary>
    GetForPersistedQueries
}

public class GraphClientOptions
{
    public bool UseSafeMode { get; set; } = false;

    /// <summary>
    ///     How operations are named in the query text and the request's <c>operationName</c>. Server logs and
    ///     tracing tools group requests by this name. The default, <see cref="OperationNaming.RootField" />,
    ///     names an operation after its root field; <see cref="OperationNaming.None" /> sends operations without
    ///     a name. A name set on a query with <c>WithOperationName</c>, or returned by
    ///     <see cref="OperationNameProvider" />, comes first.
    /// </summary>
    public OperationNaming OperationNames { get; set; } = OperationNaming.RootField;

    /// <summary>
    ///     Names the operations this client sends, in place of <see cref="OperationNames" />. Return null to fall
    ///     back to <see cref="OperationNames" />. A name must match <c>[_A-Za-z][_0-9A-Za-z]*</c>.
    /// </summary>
    public Func<OperationNameContext, string> OperationNameProvider { get; set; }

    /// <summary>
    ///     Sends queries and mutations as automatic persisted queries: the hash of the query text first, and the
    ///     text only when the server does not know the hash yet. Off by default. A server that answers that it does
    ///     not support persisted queries gets the full text from then on. Requests with files and subscriptions
    ///     always carry the full text.
    /// </summary>
    public PersistedQueryMode PersistedQueries { get; set; } = PersistedQueryMode.Off;

    /// <summary>
    ///     Whether queries are sent as POST (the default) or GET. GET lets CDNs and proxies cache responses, but
    ///     puts the variables in the URL, where server and proxy logs keep them.
    /// </summary>
    public GraphHttpMethod QueryHttpMethod { get; set; } = GraphHttpMethod.Post;

    /// <summary>The longest URL a GET request may have; a longer request is sent as POST. Default 2048.</summary>
    public int MaxGetUrlLength { get; set; } = 2048;
    public SubscriptionProtocol SubscriptionProtocol { get; set; } = default;

    /// <summary>
    /// Sets the <c>connection_init</c> payload of the WebSocket subscription transports. Return any
    /// JSON object the server expects as connection parameters, for example
    /// <c>new Dictionary&lt;string, object&gt; { ["Authorization"] = $"Bearer {token}" }</c> (the
    /// graphql-ws and Apollo convention) or <c>{ { "token", token } }</c>. Called before every
    /// (re)connect, before the socket opens, so a refreshed token is picked up and a slow token
    /// fetch cannot run into the server's <c>connection_init</c> wait; it counts within the connect
    /// timeout (30 s) together with the request hooks. Overrides the obsolete
    /// <see cref="WSConnectionInitPayload"/> when set. When
    /// <see cref="SendAuthorizationInConnectionInit"/> is enabled the payload must serialize to a
    /// JSON object (a dictionary, an anonymous object, a POCO, a <c>JsonObject</c>...) so the
    /// <c>Authorization</c> parameter can be merged.
    /// </summary>
    public Func<GraphClient, CancellationToken, ValueTask<object>> ConnectionInitPayload { get; set; }

    [Obsolete("Use ConnectionInitPayload instead: it can return any JSON object (an authorization payload, "
              + "for example), not just a GraphQLRequest. Superseded when ConnectionInitPayload is set.")]
    public Func<GraphClient, Task<GraphQLRequest>> WSConnectionInitPayload { get; set; } =
        _ => Task.FromResult<GraphQLRequest>(null!);

    /// <summary>
    /// Copies the <c>Authorization</c> header produced by <see cref="ConfigureRequest"/> and
    /// derived clients (<c>WithAccessToken</c> on a generated client) into the <c>connection_init</c>
    /// payload. This is how a per-user token reaches the server on Blazor WebAssembly, where the
    /// browser does not allow headers on the WebSocket upgrade request. An <c>Authorization</c> in
    /// <see cref="HttpClient.DefaultRequestHeaders"/> is used when no hook sets one. The header is
    /// merged into the JSON object from <see cref="ConnectionInitPayload"/> and wins on key conflicts. Like
    /// any <c>connection_init</c> payload, the token is only as protected as the transport: prefer
    /// <c>wss://</c> so it is not sent in clear text.
    /// </summary>
    public bool SendAuthorizationInConnectionInit { get; set; }

    /// <summary>
    /// Called for every request the client sends (queries, mutations, the safe-mode schema query,
    /// server-sent-event subscriptions and the WebSocket subscription upgrade) just before it is
    /// sent. On the WebSocket upgrade the hook's headers, together with the
    /// <see cref="HttpClient.DefaultRequestHeaders"/> (a hook header wins on a name conflict), are
    /// copied to the upgrade request. Use it
    /// to set per-request headers, such as an access token, without a
    /// <see cref="DelegatingHandler"/>. On Blazor WebAssembly the browser ignores headers on
    /// WebSocket requests; set <see cref="SendAuthorizationInConnectionInit"/> to send the token
    /// in the <c>connection_init</c> payload instead.
    /// </summary>
    public Func<HttpRequestMessage, CancellationToken, ValueTask> ConfigureRequest { get; set; }

    /// <summary>
    /// Separates the safe-mode schema cache entry of this client from other clients that use the same base
    /// address. Set it when such clients see different schemas, for example because they use different
    /// credentials.
    /// </summary>
    public string SchemaCacheKey { get; set; }

    /// <summary>
    ///     Maximum number of subscription events buffered between the transport and the
    ///     observer. Overflow behavior is controlled by SubscriptionOverflowPolicy.
    /// </summary>
    public int SubscriptionMaxBufferedEvents { get; set; } = 128;

    /// <summary>Behavior when the subscription event buffer overflows.</summary>
    public SubscriptionOverflowPolicy SubscriptionOverflowPolicy { get; set; } = SubscriptionOverflowPolicy.Fault;

    /// <summary>
    ///     Optional idle timeout for SSE subscriptions. If no bytes (including keep-alive
    ///     comments) arrive within this window, the subscription fails. The window is measured
    ///     per read while waiting for data, so time spent handling an event never counts as idle.
    ///     Null disables it.
    /// </summary>
    public TimeSpan? SubscriptionIdleTimeout { get; set; }

    /// <summary>
    ///     Maximum number of WebSocket reconnect attempts after a dropped connection before
    ///     the subscription fails with an error. Attempts use exponential backoff with jitter
    ///     (graphql-ws default: 2^n seconds plus 300-3000 ms). A successful connection resets
    ///     the count. Fatal close codes never retry. Default 5; 0 disables reconnection.
    /// </summary>
    public int SubscriptionRetryAttempts { get; set; } = 5;
}
