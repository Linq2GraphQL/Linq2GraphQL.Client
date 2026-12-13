using System.Net.WebSockets;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Websocket.Client;

namespace Linq2GraphQL.Client.Subscriptions;

public class WSClient : IAsyncDisposable
{
    private readonly GraphClient graphClient;
    private readonly GraphQLRequest payload;
    // Raw string feed kept for backward compatibility. Synchronized: the watchdog, the retry loop and
    // DisposeAsync complete it on other threads than the receive loop.
    private readonly Subject<string> rawSubscriptionSource = new();
    private readonly ISubject<string> subscriptionSubject;
    private readonly ISubject<JsonElement> payloadSubject = Subject.Synchronize(new Subject<JsonElement>());
    private readonly ISubject<GraphQueryExecutionException> errorSubject =
        Subject.Synchronize(new Subject<GraphQueryExecutionException>());
    private readonly ISubject<Exception> failureSubject = Subject.Synchronize(new Subject<Exception>());
    private readonly WebsocketClient client;
    // Shared frozen options (same instance as GraphClient.SerializerOptions) — outgoing
    // protocol messages only, but reusing it keeps one metadata cache process-wide.
    private readonly JsonSerializerOptions jsonOptions = Linq2GraphQL.Client.Common.ClientJson.Default;
    private readonly string subscriptionId = Guid.NewGuid().ToString();
    private readonly object stateLock = new();
    private TaskCompletionSource<bool> ackSource;
    private readonly CancellationTokenSource cancellationSource = new();
    private readonly IDisposable messageSubscription;
    private readonly IDisposable disconnectionSubscription;
    private Task initializationTask;
    private bool acknowledged;
    private int retryAttemptsUsed;
    private readonly int maxRetryAttempts;
    private bool retryLoopRunning;
    private bool subscriptionSent;
    private bool initSent;
    private bool disposed;
    private bool intentionalDisconnection;
    private int terminalFailure;
    // Own no-message watchdog: Websocket.Client's ReconnectTimeout only acts when its own
    // reconnection is enabled, which this class disables (verified: no NoMessageReceived event).
    private Timer watchdog;
    private long lastMessageTicks;
    private long lastPingTicks;
    // connection_init payload of the CURRENT connection. Resolved in the connection factory,
    // before the socket connects, so the payload delegate runs inside ConnectTimeout and cannot
    // hold an open socket past the server's connection_init wait (graphql-ws closes with 4408).
    // Read by SendConnectionInit, which runs after the factory for the same generation.
    private volatile object connectionInitPayload;
    // The last failure of the pre-connect preparation (request hooks, payload delegate).
    // Websocket.Client wraps any factory exception in its own WebsocketException; this lets
    // Start() and the retry loop surface the caller's original exception instead.
    private volatile ExceptionDispatchInfo preparationFailure;

    // Headers the WebSocket handshake owns; a hook setting them must not break the upgrade.
    private static readonly HashSet<string> HandshakeOwnedHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Host",
        "Connection",
        "Upgrade",
        "Sec-WebSocket-Key",
        "Sec-WebSocket-Version",
        "Sec-WebSocket-Protocol",
        "Sec-WebSocket-Extensions",
    };

    public WSClient(GraphClient graphClient, GraphQLRequest payload)
    {
        this.graphClient = graphClient;
        this.payload = payload;
        subscriptionSubject = Subject.Synchronize(rawSubscriptionSource);
        maxRetryAttempts = Math.Max(0, graphClient.ClientOptions.SubscriptionRetryAttempts);

        // The async connection factory runs for EVERY connect, including each reconnect attempt
        // inside the retry loop — so request hooks (WithAccessToken etc.) run per connection and
        // a refreshed token is picked up on reconnect. It must return an already-connected socket.
        var factory = new Func<Uri, CancellationToken, Task<WebSocket>>(async (uri, cancellationToken) =>
        {
            var socket = new ClientWebSocket();
            try
            {
                try
                {
                    socket.Options.AddSubProtocol(GetSubprotocolString());
                    var authorization = await ApplyRequestHooksAsync(socket.Options, cancellationToken)
                        .ConfigureAwait(false);
                    connectionInitPayload = await BuildConnectionInitPayloadAsync(authorization, cancellationToken)
                        .ConfigureAwait(false);
                    preparationFailure = null;
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    // Cancellation (ConnectTimeout elapsed, disposal) stays wrapped: a bare
                    // OperationCanceledException from Start() would read as the caller's own cancel.
                    preparationFailure = ExceptionDispatchInfo.Capture(exception);
                    throw;
                }

                await socket.ConnectAsync(uri, cancellationToken).ConfigureAwait(false);
                return socket;
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        });

        client = new WebsocketClient(new Uri(graphClient.SubscriptionUrl), null, factory)
        {
            // This class owns reconnection (bounded, with backoff) and silence detection. The
            // library's own loop retries forever and goes silent after an Error.
            ReconnectTimeout = null,
            IsReconnectionEnabled = false,
            // The default 5 s budget covers only the socket connect; the request hooks (token
            // fetch, e.g. an IdP round-trip) run inside the same window, so give them room.
            ConnectTimeout = TimeSpan.FromSeconds(30),
        };

        messageSubscription = client.MessageReceived.Subscribe(HandleMessage, ReportFailure);
        disconnectionSubscription = client.DisconnectionHappened.Subscribe(HandleDisconnection, ReportFailure);
    }

    /// <summary>
    ///     Runs the request hooks for one upgrade request and copies the resulting headers onto the
    ///     socket. Returns the effective <c>Authorization</c> value (for
    ///     <see cref="GraphClientOptions.SendAuthorizationInConnectionInit"/>), or null.
    /// </summary>
    private async Task<string> ApplyRequestHooksAsync(ClientWebSocketOptions socketOptions,
        CancellationToken cancellationToken)
    {
        // The hooks are HttpRequestMessage-based (same shape as queries and SSE); run them on a
        // dummy request for the subscription URL, then copy the resulting headers onto the socket.
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(graphClient.SubscriptionUrl));
        await graphClient.ConfigureRequestAsync(request, cancellationToken).ConfigureAwait(false);

        // Queries get HttpClient.DefaultRequestHeaders from HttpClient.SendAsync; the upgrade does
        // not go through HttpClient, so merge them here. Same precedence as SendAsync: a header
        // already on the request (set by a hook) wins over the default of the same name.
        var defaults = graphClient.HttpClient?.DefaultRequestHeaders;
        var headers = new List<(string Name, string Value)>();
        if (defaults is not null)
        {
            foreach (var (key, values) in defaults)
            {
                if (!request.Headers.Contains(key))
                {
                    headers.Add((key, string.Join(", ", values)));
                }
            }
        }

        foreach (var (key, values) in request.Headers)
        {
            headers.Add((key, string.Join(", ", values)));
        }

        var authorization = request.Headers.Authorization?.ToString() ?? defaults?.Authorization?.ToString();

        // Browsers do not allow custom headers on WebSocket requests: the Authorization value
        // returned here travels in the connection_init payload instead (Blazor WebAssembly).
        if (OperatingSystem.IsBrowser())
        {
            return authorization;
        }

        foreach (var (name, value) in headers)
        {
            if (!HandshakeOwnedHeaders.Contains(name) && !string.IsNullOrEmpty(value))
            {
                socketOptions.SetRequestHeader(name, value);
            }
        }

        return authorization;
    }

    public IObservable<string> Subscription => subscriptionSubject.AsObservable();
    internal IObservable<JsonElement> Payloads => payloadSubject.AsObservable();
    public IObservable<GraphQueryExecutionException> Errors => errorSubject.AsObservable();
    internal IObservable<Exception> Failures => failureSubject.AsObservable();

    /// <summary>
    ///     A connection that delivers no frame (data, ping or keep-alive) for this long is treated
    ///     as lost and goes through the reconnect loop. Mirrors the previous 30 s ReconnectTimeout.
    ///     On graphql-transport-ws the client sends a ping after half of it, so a healthy quiet
    ///     server answers with a pong in time.
    /// </summary>
    internal TimeSpan NoMessageTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    ///     Delay before reconnect attempt n (0-based). Tests shorten it so "no background retry"
    ///     assertions do not depend on outwaiting the real backoff.
    /// </summary>
    internal Func<int, TimeSpan> RetryDelay { get; set; } = BackoffDelay;

    public async ValueTask DisposeAsync()
    {
        lock (stateLock)
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            intentionalDisconnection = true;
        }

        cancellationSource.Cancel();
        watchdog?.Dispose();
        messageSubscription.Dispose();
        disconnectionSubscription.Dispose();

        try
        {
            if (client.IsRunning)
            {
                await client.SendInstant(JsonSerializer.Serialize(
                    new WebsocketRequest(GetCompleteCommand()) { Id = subscriptionId }, jsonOptions)).ConfigureAwait(false);
            }

            await client.Stop(WebSocketCloseStatus.NormalClosure, string.Empty).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Disposal must still release client resources if the transport already failed.
        }

        client.Dispose();
        payloadSubject.OnCompleted();
        subscriptionSubject.OnCompleted();
        errorSubject.OnCompleted();
        failureSubject.OnCompleted();
        // cancellationSource is intentionally not disposed: a retry loop still unwinding after
        // Cancel() may read its token, and an undisposed CTS without timers holds no resources.
    }

    public Task Start()
    {
        lock (stateLock)
        {
            if (disposed)
            {
                throw new ObjectDisposedException(nameof(WSClient));
            }

            initializationTask ??= InitializeAsync();
            return initializationTask;
        }
    }

    private async Task InitializeAsync()
    {
        // Created before StartOrFail so an eager ack arriving during the handshake
        // completes this generation's source instead of racing a null field (L2).
        ackSource = CreateAckSource();
        try
        {
            await StartTransportAsync().ConfigureAwait(false);

            // Initial connect: a missing subprotocol is a protocol violation and stays terminal.
            var negotiated = client.NativeClient?.SubProtocol;
            if (string.IsNullOrEmpty(negotiated))
            {
                throw new InvalidDataException("WebSocket server did not negotiate a GraphQL subprotocol.");
            }

            ValidateNegotiatedSubprotocol(negotiated);
            SendConnectionInit();
            await WaitForAckAsync().ConfigureAwait(false);
        }
        catch
        {
            // Any failure of the initial connect/handshake propagates to the caller from Start().
            // The transport may still surface the same failure later (e.g. the server closing on
            // its own ack timeout); without marking it terminal the retry loop would run the
            // full bounded budget in the background and report a second, delayed error for a
            // failure the caller already handled.
            Interlocked.Exchange(ref terminalFailure, 1);
            throw;
        }

        StartWatchdog();
    }

    /// <summary>
    ///     <see cref="WebsocketClient.StartOrFail"/>, but a failure of our own pre-connect step
    ///     (a request hook or the connection_init payload delegate) is rethrown as the original
    ///     exception, with its stack, instead of Websocket.Client's <c>WebsocketException</c>
    ///     wrapper - so callers can catch their own types (e.g. a token service's exception).
    /// </summary>
    private async Task StartTransportAsync()
    {
        preparationFailure = null;
        try
        {
            await client.StartOrFail().ConfigureAwait(false);
        }
        catch (Exception exception) when (preparationFailure is { } failure
                                          && ReferenceEquals(exception.InnerException, failure.SourceException))
        {
            failure.Throw();
        }
    }

    private void StartWatchdog()
    {
        Volatile.Write(ref lastMessageTicks, Environment.TickCount64);
        var period = TimeSpan.FromMilliseconds(Math.Max(100, NoMessageTimeout.TotalMilliseconds / 4));
        lock (stateLock)
        {
            if (disposed || watchdog is not null)
            {
                return;
            }

            watchdog = new Timer(_ => CheckSilence(), null, period, period);
        }
    }

    private void CheckSilence()
    {
        var now = Environment.TickCount64;
        var silentMs = now - Volatile.Read(ref lastMessageTicks);
        if (silentMs < NoMessageTimeout.TotalMilliseconds)
        {
            PingWhenQuiet(now, silentMs);
            return;
        }

        lock (stateLock)
        {
            if (disposed || retryLoopRunning || Volatile.Read(ref terminalFailure) != 0)
            {
                return;
            }
        }

        StartRetryLoop(new IOException(
            $"No WebSocket message received for {NoMessageTimeout.TotalSeconds:0.#} s; connection treated as lost."));
    }

    /// <summary>
    ///     graphql-transport-ws servers (the graphql-ws reference server among them) do not send pings
    ///     of their own: the client pings, and the pong counts as a message for the watchdog.
    /// </summary>
    private void PingWhenQuiet(long now, long silentMs)
    {
        var pingAfterMs = NoMessageTimeout.TotalMilliseconds / 2;
        if (graphClient.SubscriptionProtocol != SubscriptionProtocol.GraphQLWebSocket
            || silentMs < pingAfterMs
            || now - Volatile.Read(ref lastPingTicks) < pingAfterMs)
        {
            return;
        }

        lock (stateLock)
        {
            if (disposed || !acknowledged || retryLoopRunning || Volatile.Read(ref terminalFailure) != 0)
            {
                return;
            }
        }

        Volatile.Write(ref lastPingTicks, now);
        try
        {
            SendRequest(new WebsocketRequest(WebsocketRequestTypes.PING));
        }
        catch (IOException)
        {
            // The send queue is closed: the connection is going down and the watchdog reconnects it.
        }
    }

    private async Task WaitForAckAsync()
    {
        var source = ackSource;
        using var registration = cancellationSource.Token.Register(
            () => source.TrySetCanceled(cancellationSource.Token));
        try
        {
            await source.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationSource.Token).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            throw new GraphQueryRequestException(
                "WebSocket connection_ack was not received within 10 seconds.",
                payload.Query, payload.Variables);
        }
    }

    private static TaskCompletionSource<bool> CreateAckSource()
    {
        return new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private void SendConnectionInit()
    {
        // The payload was resolved by the connection factory for this connection (before the
        // socket opened), so nothing slow runs between the open socket and connection_init.
        var initRequest = new WebsocketRequest(WebsocketRequestTypes.CONNECTION_INIT)
        {
            Payload = connectionInitPayload
        };

        SendRequest(initRequest);
        lock (stateLock)
        {
            initSent = true;
        }

        // An eager server may ack before init was queued; if so, subscribe now.
        // SendSubscription is idempotent (subscriptionSent) and no-ops otherwise.
        SendSubscription();
    }

    private async ValueTask<object> BuildConnectionInitPayloadAsync(string authorization,
        CancellationToken cancellationToken)
    {
        // New option wins; the obsolete WSConnectionInitPayload is the fallback (resolved inside
        // GraphClient so the deprecation pragma lives in exactly one place).
        var payload = await graphClient.GetConnectionInitPayloadAsync(cancellationToken).ConfigureAwait(false);

        if (!graphClient.ClientOptions.SendAuthorizationInConnectionInit || string.IsNullOrEmpty(authorization))
        {
            return payload;
        }

        // Blazor WebAssembly path: the browser drops headers on WebSocket requests, so the token
        // produced by the request hooks travels inside connection_init (graphql-ws/Apollo style
        // "Authorization" connection parameter). The hook value wins on key conflicts.
        if (payload is null)
        {
            return new JsonObject { ["Authorization"] = authorization };
        }

        // Merge on the JSON the payload serializes to - with the same options it would be sent
        // with - so any shape that is a JSON object merges: dictionaries of any value type,
        // anonymous objects, POCOs ([JsonPropertyName] honored), JsonObject and JsonElement.
        if (JsonSerializer.SerializeToNode(payload, payload.GetType(), jsonOptions) is JsonObject merged)
        {
            merged["Authorization"] = authorization;
            return merged;
        }

        throw new InvalidOperationException(
            "SendAuthorizationInConnectionInit requires the ConnectionInitPayload to serialize to a JSON "
            + "object (or be null) so the Authorization connection parameter can be merged; "
            + $"it was {payload.GetType()}.");
    }

    private void ValidateNegotiatedSubprotocol(string negotiatedProtocol)
    {
        // Null on reconnect can mean the handshake has not completed yet. Skipping
        // (instead of failing) lets the library's reconnect cycle retry; a wrong
        // non-null protocol is a real mismatch and stays terminal.
        if (string.IsNullOrEmpty(negotiatedProtocol))
        {
            return;
        }

        var expected = GetSubprotocolString();
        if (!string.Equals(negotiatedProtocol, expected, StringComparison.Ordinal))
        {
            throw new InvalidDataException($"WebSocket server negotiated '{negotiatedProtocol}', expected '{expected}'.");
        }
    }

    private void HandleMessage(ResponseMessage message)
    {
        Volatile.Write(ref lastMessageTicks, Environment.TickCount64);
        if (Volatile.Read(ref terminalFailure) != 0 || disposed)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(message.Text))
        {
            ReportFailure(new InvalidDataException("Received an empty WebSocket frame."));
            return;
        }

        try
        {
            using var document = JsonDocument.Parse(message.Text);
            var root = document.RootElement;
            var type = root.TryGetProperty("type", out var typeElement) ? typeElement.GetString() : null;
            var id = root.TryGetProperty("id", out var idElement) ? idElement.GetString() : null;

            switch (type)
            {
                case null:
                    return;
                case WebsocketRequestTypes.CONNECTION_ACK:
                    lock (stateLock)
                    {
                        if (disposed)
                        {
                            return;
                        }

                        acknowledged = true;
                        retryAttemptsUsed = 0;
                    }

                    ackSource?.TrySetResult(true);
                    SendSubscription();
                    return;
                case WebsocketRequestTypes.CONNECTION_ERROR:
                    ReportFailure(CreateServerException(root.TryGetProperty("payload", out var connectionError)
                        ? connectionError
                        : root));
                    return;
                case WebsocketRequestTypes.PING:
                    SendPong(root.TryGetProperty("payload", out var pingPayload) ? pingPayload : null);
                    return;
                case WebsocketRequestTypes.PONG:
                    return;
                case "ka":
                    return;
                case WebsocketRequestTypes.ERROR:
                    if (MatchesActiveSubscription(id))
                    {
                        ReportFailure(CreateServerException(root.TryGetProperty("payload", out var errorPayload)
                            ? errorPayload
                            : default));
                    }

                    return;
                case WebsocketRequestTypes.COMPLETE:
                    if (MatchesActiveSubscription(id))
                    {
                        // Typed consumers (GraphSubscriptionExecute) listen to payloadSubject;
                        // completing only the string feed left their observable open forever.
                        payloadSubject.OnCompleted();
                        subscriptionSubject.OnCompleted();
                    }

                    return;
                case WebsocketRequestTypes.NEXT:
                case WebsocketRequestTypes.DATA:
                    if (MatchesActiveSubscription(id) && root.TryGetProperty("payload", out var nextPayload))
                    {
                        // Cloned so the element outlives the disposed JsonDocument.
                        payloadSubject.OnNext(nextPayload.Clone());
                        if (rawSubscriptionSource.HasObservers)
                        {
                            subscriptionSubject.OnNext(nextPayload.GetRawText());
                        }
                    }

                    return;
                default:
                    // Unknown message types (proxy injections, forward-compatible server
                    // additions like graphql-ws "ping"/"pong") are ignored, matching the
                    // SSE transport's tolerance for unknown event types — a single
                    // unknown type must not kill the subscription.
                    return;
            }
        }
        catch (Exception exception)
        {
            ReportFailure(exception);
        }
    }

    // graphql-ws reference client (client.ts shouldRetryConnectOrThrow): these close codes are
    // fatal and never retried. 4403 Forbidden, 4408 init timeout, 4499 and 4504 are retryable.
    private static readonly int[] FatalCloseCodes =
    {
        4004, 4005, 4400, 4401, 4406, 4409, 4429, 4500,
    };

    // Internal WebSocket close codes in [1000, 1999] are fatal except the normal/transient ones.
    private static readonly int[] NonFatalInternalCloseCodes = { 1000, 1001, 1005, 1006, 1012, 1013, 1014 };

    internal static bool IsFatalCloseCodeForTests(int code) => IsFatalCloseCode(code);

    private static bool IsFatalCloseCode(int code)
    {
        if (Array.IndexOf(FatalCloseCodes, code) >= 0)
        {
            return true;
        }

        return code is >= 1000 and <= 1999 && Array.IndexOf(NonFatalInternalCloseCodes, code) < 0;
    }

    private void HandleDisconnection(DisconnectionInfo info)
    {
        if (info.Type == DisconnectionType.Exit || info.Type == DisconnectionType.ByUser)
        {
            return;
        }

        bool initialHandshake;
        lock (stateLock)
        {
            if (disposed || intentionalDisconnection || Volatile.Read(ref terminalFailure) != 0)
            {
                return;
            }

            initialHandshake = watchdog is null;
        }

        if (info.Type == DisconnectionType.Error)
        {
            // A failed connect/reconnect attempt: the retry loop below decides whether to continue.
            RetryOrFailHandshake(info, initialHandshake);
            return;
        }

        // A protocol-level close code means the server rejected this client or operation;
        // reconnecting would retry into the same rejection (spec: fatal, never retried).
        if (info.CloseStatus is { } closeStatus && IsFatalCloseCode((int)closeStatus))
        {
            // Stop the transport from reconnecting in the background after a terminal close.
            info.CancelReconnection = true;
            ReportFailure(new IOException(
                $"WebSocket closed with fatal protocol code {(int)closeStatus}: {info.CloseStatusDescription}"));
            return;
        }

        // Recoverable disconnect (Lost / NoMessageReceived / ByServer): reconnect through the
        // bounded retry loop so a transient outage does not terminate the subscription.
        RetryOrFailHandshake(info, initialHandshake);
    }

    private void RetryOrFailHandshake(DisconnectionInfo info, bool initialHandshake)
    {
        if (!initialHandshake)
        {
            StartRetryLoop(info.Exception);
            return;
        }

        // Start() still waits for the first connection_ack: fail it now with the real cause. A retry here
        // would replace ackSource, leave Start() to time out and keep a subscription that nobody reads.
        ackSource?.TrySetException(new IOException(
            $"WebSocket closed before connection_ack ({info.Type}, close status "
            + $"{info.CloseStatus?.ToString() ?? "none"}): {info.CloseStatusDescription}", info.Exception));
    }

    private void StartRetryLoop(Exception cause)
    {
        lock (stateLock)
        {
            if (retryLoopRunning)
            {
                return;
            }

            retryLoopRunning = true;
            acknowledged = false;
            subscriptionSent = false;
            initSent = false;
        }

        _ = RunRetryLoopAsync(cause);
    }

    // graphql-ws reference client behaviour: bounded retries, exponential backoff with jitter
    // (2^n seconds + 300-3000 ms), a fatal close or an exhausted budget reports ONE terminal error.
    private async Task RunRetryLoopAsync(Exception lastException)
    {
        try
        {
            while (true)
            {
                int attempt;
                bool exhausted;
                lock (stateLock)
                {
                    if (disposed || Volatile.Read(ref terminalFailure) != 0)
                    {
                        return;
                    }

                    attempt = retryAttemptsUsed;
                    exhausted = attempt >= maxRetryAttempts;
                    if (!exhausted)
                    {
                        retryAttemptsUsed++;
                    }
                }

                if (exhausted)
                {
                    // Reported outside stateLock: subscribers may dispose synchronously from OnError,
                    // and DisposeAsync takes stateLock. Keeps the last cause as the inner exception.
                    ReportFailure(new IOException(
                        $"WebSocket reconnect failed after {attempt} attempts; giving up.", lastException));
                    return;
                }

                var delay = RetryDelay(attempt);
                await Task.Delay(delay, cancellationSource.Token).ConfigureAwait(false);

                // Re-check after the backoff: a terminal failure (e.g. the initial connect's
                // Start() already threw) can be flagged while this loop is sleeping, and the
                // attempt below must not run hooks for a client that already reported failure.
                if (Volatile.Read(ref terminalFailure) != 0)
                {
                    return;
                }

                try
                {
                    // Websocket.Client keeps a failed/aborted socket as its current one: a bare StartOrFail()
                    // after a failed attempt returns at once with State=Aborted and no connection (verified).
                    // Stop() resets it so every attempt opens a real socket.
                    await client.Stop(WebSocketCloseStatus.NormalClosure, string.Empty).ConfigureAwait(false);
                    await StartTransportAsync().ConfigureAwait(false);
                    // A fresh ack source per handshake: the previous one is already completed and would
                    // make WaitForAckAsync return without waiting for this connection's connection_ack.
                    ValidateNegotiatedSubprotocol(client.NativeClient?.SubProtocol);
                    ackSource = CreateAckSource();
                    SendConnectionInit();
                    await WaitForAckAsync().ConfigureAwait(false);
                    Volatile.Write(ref lastMessageTicks, Environment.TickCount64);
                    return;
                }
                catch (OperationCanceledException) when (cancellationSource.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception exception)
                {
                    lastException = exception;
                }
            }
        }
        catch (OperationCanceledException) when (cancellationSource.IsCancellationRequested)
        {
            // Disposal ends the loop without reporting.
        }
        finally
        {
            lock (stateLock)
            {
                retryLoopRunning = false;
            }
        }
    }

    private static TimeSpan BackoffDelay(int attempt)
    {
        // attempt 0 -> 1 s, 1 -> 2 s, 2 -> 4 s ... capped at 30 s; plus 300-3000 ms jitter.
        var seconds = Math.Min(30, Math.Pow(2, attempt));
        var jitterMs = Random.Shared.Next(300, 3001);
        return TimeSpan.FromSeconds(seconds) + TimeSpan.FromMilliseconds(jitterMs);
    }

    private void SendSubscription()
    {
        lock (stateLock)
        {
            if (disposed || !initSent || !acknowledged || subscriptionSent
                || Volatile.Read(ref terminalFailure) != 0)
            {
                return;
            }

            subscriptionSent = true;
        }

        SendRequest(new WebsocketRequest(GetSubscribeCommand())
        {
            Id = subscriptionId,
            Payload = payload
        });
    }

    private bool MatchesActiveSubscription(string id)
    {
        return !string.IsNullOrEmpty(id) && string.Equals(id, subscriptionId, StringComparison.Ordinal);
    }

    private Exception CreateServerException(JsonElement payloadElement)
    {
        List<GraphQueryError> errors;
        if (payloadElement.ValueKind == JsonValueKind.Object
            && payloadElement.TryGetProperty("errors", out var errorsElement))
        {
            errors = errorsElement.Deserialize<List<GraphQueryError>>(graphClient.SerializerOptions);
        }
        else if (payloadElement.ValueKind == JsonValueKind.Array)
        {
            errors = payloadElement.Deserialize<List<GraphQueryError>>(graphClient.SerializerOptions);
        }
        else
        {
            errors = new List<GraphQueryError>
            {
                new() { Message = payloadElement.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null
                    ? "Unknown subscription error"
                    : payloadElement.GetRawText() }
            };
        }

        return new GraphQueryExecutionException(errors, payload.Query, payload.Variables);
    }

    private void ReportFailure(Exception exception)
    {
        // Idempotent: the first failure terminates the stream; late/concurrent
        // callbacks (message pump, reconnect, disconnect) must not re-emit after
        // OnCompleted, and the recoverable paths must not resubscribe post-failure.
        if (Interlocked.Exchange(ref terminalFailure, 1) != 0)
        {
            return;
        }

        intentionalDisconnection = true;

        if (exception is GraphQueryExecutionException executionException)
        {
            errorSubject.OnNext(executionException);
        }

        failureSubject.OnNext(exception);
        failureSubject.OnCompleted();
        // Failure was already published above, so the typed pipeline keeps the error
        // (its terminal transition is first-wins); this only releases the feed.
        payloadSubject.OnCompleted();
        subscriptionSubject.OnCompleted();
        ackSource?.TrySetException(exception);
    }

    private void SendPong(JsonElement? payloadElement)
    {
        var response = new WebsocketRequest(WebsocketRequestTypes.PONG);
        if (payloadElement is { } value && value.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined))
        {
            // Serialize the element directly (valid while the parsed document is alive).
            response.Payload = value;
        }

        SendRequest(response);
    }

    private string GetSubprotocolString()
    {
        return graphClient.SubscriptionProtocol switch
        {
            SubscriptionProtocol.GraphQLWebSocket => SubscriptionProtocols.GRAPGQL_TRANSPORT_WS,
            SubscriptionProtocol.ApolloWebSocket => SubscriptionProtocols.GRAPHQL_WS,
            _ => throw new InvalidOperationException($"{graphClient.SubscriptionProtocol} is unknown")
        };
    }

    private string GetSubscribeCommand()
    {
        return graphClient.SubscriptionProtocol switch
        {
            SubscriptionProtocol.GraphQLWebSocket => SubscribeCommands.SUBSCRIBE,
            SubscriptionProtocol.ApolloWebSocket => SubscribeCommands.START,
            _ => throw new InvalidOperationException($"{graphClient.SubscriptionProtocol} is unknown")
        };
    }

    private string GetCompleteCommand()
    {
        return graphClient.SubscriptionProtocol == SubscriptionProtocol.ApolloWebSocket
            ? SubscribeCommands.STOP
            : WebsocketRequestTypes.COMPLETE;
    }

    private void SendRequest(WebsocketRequest request)
    {
        var json = JsonSerializer.Serialize(request, jsonOptions);
        if (!client.Send(json))
        {
            throw new IOException("WebSocket message could not be queued for sending.");
        }
    }
}
