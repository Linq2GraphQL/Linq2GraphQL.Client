# Changelog

All notable changes to the Linq2GraphQL client packages are documented here.
The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/).

## [Unreleased]

## [1.1.10-prerelease] - 2026-12-22

### Added

- The packages declare their MIT license, and `Linq2GraphQL.Client.Subscriptions`,
  `Linq2GraphQL.Client.AI` and `Linq2GraphQL.Generator` ship a README for their NuGet page, as
  `Linq2GraphQL.Client` already did.

### Changed

- A field selected once with arguments is aliased `<field>_args` instead of with a hash of its
  argument values, so the query text, and with it the persisted-query hash, stays the same when
  only the values change. Automatic persisted queries now store one document per query shape
  rather than one per set of values. The value hash is still used where the same field is selected
  more than once with different arguments.

## [1.1-prerelease] - 2026-12-21

The minor version moves to 1.1 for the changes below, made since the 1.0 prereleases. Many of
them were already published in later `1.0.x-prerelease` builds; from here on the packages are
`1.1.x-prerelease`.

### Added

- **Batches.** `CreateBatch().Query(...).OnResult(...).ExecuteAsync()` runs several queries
  together: they are merged into aliased root fields of one operation, split into chunks that are
  sent in parallel, and a request the server rejects is split and sent again. Mutations keep their
  order. The queries themselves do not change, so each can still be run on its own.
- **Generated clients explain themselves to coding agents.** The generator writes
  `schema.graphql` and a `README.md` next to every client: where to look, how GraphQL names map to
  C# and the rules for `Select`. It never overwrites a hand-written file of the same name.
  Generated methods get the schema description as their summary, a `param` line for each argument
  and a `cref` to the query type they return. The `Linq2GraphQL.Client` package ships a README.
- `LazyProperty<T>.Set(T)`, so generated properties of fields with arguments can be assigned
  (handy in tests).
- Generator API: `ClientGenerator.ReadSchemaAsync`, `ReadSchema`, `ReadSchemaFromSdl` and
  `Generate(RootSchema)` read a schema once and generate from it more than once, and
  `Schema.GetScalars()` lists the schema's scalars with the C# type each maps to. The online
  generator on the docs site uses them to review scalar mappings before generating.

- **Operation names.** Every operation is named after its root field, in the query text
  (`query Orders(...)`) and as the request's `operationName`, so server logs and tracing tools
  can group requests. `WithOperationName("Name")` after `Select` names one query, mutation or
  subscription; `GraphClientOptions.OperationNameProvider` names every operation of a client;
  `GraphClientOptions.OperationNames = OperationNaming.None` sends them unnamed, as before. A
  merged batch is named `Batch` followed by its root fields (at most 64 characters), and safe
  mode's schema query is named `IntrospectionQuery`. Text queries get a new overload,
  `GraphClient.ExecuteAsync(query, variables, operationName, usePersistedQuery, cancellationToken)`.
  A name that is not a valid GraphQL name throws `ArgumentException` straight away.
- **Automatic persisted queries**, off by default
  (`GraphClientOptions.PersistedQueries = PersistedQueryMode.Automatic`). A request first sends
  the SHA-256 hash of its query text and sends the text only when the server answers that it
  does not know the hash (the Apollo protocol, which Hot Chocolate, Apollo Server and
  graphql-java support). A server that answers that it has no support gets the full text, and the
  client stops sending hashes to that base address for the rest of the process. Queries,
  mutations, batches and text queries use it; subscriptions and uploads always send the text.
  `WithPersistedQuery(bool)` overrides the setting for one operation, and text queries take
  `usePersistedQuery`. In a merged batch, an item that turns it off turns it off for the
  request; otherwise an item that turns it on turns it on.
- **GET requests** (`GraphClientOptions.QueryHttpMethod`). `GraphHttpMethod.Get` sends queries as
  GET, with the request in the URL, so HTTP caches can keep the responses;
  `GraphHttpMethod.GetForPersistedQueries` uses GET only for the hash-only request of a persisted
  query. Mutations, subscriptions and uploads are always POST, and a request whose URL would be
  longer than `GraphClientOptions.MaxGetUrlLength` (default 2048) is sent as POST. The variables
  end up in the URL, where server and proxy logs keep them.
- **File uploads.** The generator maps the `Upload` scalar to the new `GraphFile`
  (`GraphFile.FromStream`, `FromBytes`, `FromPath`). A request whose variables hold a
  `GraphFile`, anywhere in them, is sent as a multipart request under the GraphQL multipart
  request spec, with the `GraphQL-preflight: 1` header Hot Chocolate requires. A stream passed to
  `FromStream` is read once and not disposed. Starting a subscription with a file throws
  `NotSupportedException`.
- **`@oneOf` input objects.** The generator reads `isOneOf` from introspection, and `@oneOf` from
  SDL schema files. A `@oneOf` input class gets a `FromX(...)` factory method per field, and its
  setters throw `InvalidOperationException` when a second field is set or a field is set to
  null; sending one with no field set throws too. A server that rejects `isOneOf` in the
  introspection query is asked again without it, and its inputs are generated as before.

- **Source generated JSON metadata, opt in** (`--json-context`, `-jc`, or `"jsonContext": true` in the
  settings file). The generator writes `Client/<ClientName>JsonContext.cs`, a System.Text.Json
  `JsonSerializerContext` for every output type and every operation result type. The client gives it to
  the new `GraphClient` constructor with an `IJsonTypeInfoResolver`, so System.Text.Json does not build
  the metadata of these types with reflection. In Blazor WebAssembly this halves the time of the first
  read of a type. Other types (inputs, enums, runtime types) continue to use reflection. With the
  context, generated interface converters override the new
  `InterfaceJsonConverter<T>.Deserialize(string, JsonObject, JsonSerializerOptions)` and read with the
  client's options. The generated assembly becomes larger: about 1.5 KB compressed for each output type.
  Without the flag the generated client does not change, and clients generated before this change
  continue to work. A run without the flag removes a context file that an earlier run generated.
- **Standalone clients** (`--standalone`, `-sa`, or `"standalone": true` in the settings file): the
  generator writes a copy of the runtime into `Runtime/` under `<namespace>.Runtime`, so the client
  references no Linq2GraphQL package. Clients generated with different generator versions can then be
  used in one app. `Runtime/RuntimeInfo.cs` records the runtime version and the packages it needs, which
  the generator also prints. With `--agent` the copy includes the agent tools from
  `Linq2GraphQL.Client.AI` too, in `<namespace>.Runtime.AI`.

- `GraphSubscriptionExecute.StartWithErrorsAsync()` returns `IObservable<GraphResult<T>>`.
  Each event carries its data AND its GraphQL `errors`. A `next` event with field errors
  no longer terminates the subscription: partial data and later events keep flowing.
  `StartAsync()` is unchanged and still ends on any event error (`OnError`).
- `GraphClientOptions.SubscriptionMaxBufferedEvents` and `SubscriptionOverflowPolicy`
  (`Fault`, `DropOldest`, `KeepLatest`) control the buffer between the transport and
  the observer. Each subscriber gets its own buffer.
- `GraphClientOptions.SubscriptionIdleTimeout` (SSE) fails a stalled stream. The timer runs
  only while a read waits for data, so time spent handling an event between reads never
  counts as idle; the error states the configured timeout exactly (`750 ms`, `30 s`).
- `GraphClientOptions.SubscriptionRetryAttempts` (WebSocket, default 5) bounds reconnects.
- `QueryExecutor.ProcessResponse(JsonElement, ...)` and `ProcessResponse(byte[], ...)`
  overloads for streaming callers.
- **WebSocket upgrades now run the request hooks** (`ConfigureRequest`,
  `WithRequestConfiguration`, `WithAccessToken`): the headers they produce are copied onto
  the upgrade request of the initial connect and of every reconnect, so a refreshed token
  is picked up on reconnect. `HttpClient.DefaultRequestHeaders` are sent too (a hook header
  of the same name wins), as they are for queries. Handshake-owned headers (`Host`,
  `Sec-WebSocket-*`, ...) are skipped; on browsers, where custom WebSocket headers are
  impossible, the hooks still run and the `Authorization` value is available for
  `SendAuthorizationInConnectionInit` (#117). The hooks count against the connect
  timeout, which is now 30 s (Websocket.Client's 5 s default covered only the socket
  connect). An exception thrown by a hook (or by `ConnectionInitPayload`) reaches the
  subscription's error path (`OnError`, `WhenConnected`) as itself, not wrapped in
  Websocket.Client's `WebsocketException`; on a reconnect it is the inner exception of the
  terminal `IOException`.
- `GraphClientOptions.ConnectionInitPayload` (and the matching `GraphClient` property)
  set the WebSocket `connection_init` payload. Unlike the old option it accepts any JSON
  object, e.g. `new Dictionary<string, object> { ["Authorization"] = $"Bearer {token}" }`
  (the graphql-ws/Apollo connection-parameter convention) or a server-specific
  `authToken`. Called before every (re)connect, before the socket opens (within the connect
  timeout), so a slow token fetch cannot hit the server's `connection_init` wait.
- `GraphClientOptions.SendAuthorizationInConnectionInit` (default off) merges the
  `Authorization` header produced by the request hooks into the `connection_init`
  payload — how a per-user token reaches the server on Blazor WebAssembly, where the
  browser does not allow headers on WebSocket requests. Wins on key conflicts with the
  `ConnectionInitPayload`, which must serialize to a JSON object (dictionary, anonymous
  object, POCO, `JsonObject`); any other shape throws.

### Deprecated

- `GraphClientOptions.WSConnectionInitPayload` / `GraphClient.WSConnectionInitPayload`: use
  `ConnectionInitPayload`, which can return any JSON object, not just a `GraphQLRequest`.
  The old option keeps working (and falls back) until removed; `ConnectionInitPayload`
  wins when both are set.

### Changed

Behaviour changes that callers may notice. None of them changes a public signature.

- **Exception messages say what failed and where.** `GraphQueryExecutionException` names the
  operation and gives each error's path and code (`Operation 'Customers' failed: Not allowed (path:
  customers[0].orders, code: AUTH_NOT_AUTHORIZED)`), and lists up to five errors when there are
  several, in place of `<first message> - Check Errors property for details`. It has new
  `ErrorCode` and `OperationName` properties, and `GraphResult.EnsureNoErrors` now fills in
  `GraphQLQuery` and `GraphQLVariables`. `GraphQueryError.ToString()` describes the error the same
  way. `GraphQueryRequestException` names the server address and status
  (`The GraphQL server at https://.../graphql/ answered 401 Unauthorized.`) with a hint for common
  statuses. It says when the body is an HTML page and gives the page title, not the markup. New
  `StatusCode`, `ResponseBody` (up to 64 KB) and `RequestUri` properties carry the response. Code
  that parsed the old message text needs to change.
- **A response value that does not fit its type names where it is.** The `JsonException` gives the
  value's path in the response (`$.data.customers.status`, also in `Path`) and the type it was read
  as. Before, it gave a path relative to the root field. An enum value the client does not know
  (usually a server whose schema gained a value) now throws this `JsonException`, naming the value,
  the values the enum has, and that the client may need regenerating. Before, it threw a
  `NotSupportedException` without a message. In a batch, such a value is now thrown as this
  `JsonException`; before, the batch reported the response as not being GraphQL.
- **Clearer configuration errors.** A client whose `HttpClient` has no `BaseAddress` throws
  `ArgumentException` saying so, not `NullReferenceException`. A base address that is not http or
  https throws `ArgumentException`, not `Exception`, and a subscription without a URL throws
  `InvalidOperationException`. An SSE subscription that fails to connect keeps the original error
  as `InnerException`.
- **`Select` projections are null safe.** A null object or list in the response gives null or the
  default value in the projection instead of a `NullReferenceException`.
- **Generator: the command line's schema source replaces the settings file's.** An endpoint
  argument or `--schema` on the command line replaces both `endpoint` and `schema` from
  `linq2graphql.json`, so a checked-in settings file with `endpoint` no longer blocks
  `Linq2GraphQL --schema schema.graphql`, and the other way round. Giving both an endpoint and a
  schema file is an error only when both come from the same place.
- **Generator: a built-in scalar cannot be mapped to null.** `"scalarMappings": { "Int": null }`
  (or `Float`, `String`, `Boolean`) now fails with a clear error. Before, it produced a client that
  referred to a class that was never generated. Mapping a built-in to another type still works.

- **Every request carries an operation name.** The query text and the request body change on
  the wire (`query Hello{ ... }` instead of `query{ ... }`, plus `operationName`). Servers
  ignore the name unless they use it, but one that only accepts documents it already knows by
  hash rejects the new text: set `GraphClientOptions.OperationNames = OperationNaming.None` to
  keep sending unnamed operations.
- **Requests send an `Accept` header**: `application/graphql-response+json,
  application/json;q=0.9`, the media types of the GraphQL-over-HTTP spec. It is not sent when
  the `HttpClient`'s `DefaultRequestHeaders.Accept` is set. A server that knows the first type
  answers a request it rejects (an unknown field, say) with a 4xx status and a GraphQL body,
  which the client reads as GraphQL errors, the same as a 200.
- **The `Upload` scalar is generated as `GraphFile`.** A client regenerated from a schema with
  an `Upload` scalar no longer gets an `Upload` class, and its arguments and input fields take
  `GraphFile`. To keep the old class, map the scalar to null in the settings file:
  `"scalarMappings": { "Upload": null }`.
- **Regenerated `@oneOf` inputs check their fields.** Code that set two fields of one, or set
  one to null, now throws `InvalidOperationException` where the server used to reject the
  request.

- **`GraphClient.SerializerOptions` is now a shared, frozen instance.** All clients of one
  generated client type use one `JsonSerializerOptions`; post-construction mutation of the
  returned options throws `InvalidOperationException`. `GraphClientOptions` does not
  expose serializer settings, so there is no supported way to customise them. If you
  relied on mutating `SerializerOptions`, open an issue describing the setting you need.
- **Extension-field reads use the shared client options.** `GetMethodValue` /
  `GetFirstMethodValue` deserialize with `ClientJson.Default` instead of .NET's default
  options. Only read-side behaviour is shared; `WhenWritingNull` does not affect reads.
- **`__AdditionalProperties` is null until first used.** `GraphQLTypeBase` no longer
  eagerly allocates the extension-data dictionary for every entity; guard with `?.` or
  assign before use when reading extension fields.
- **WebSocket handshake is no longer awaited by `StartAsync`.** Connection/ack failures
  surface as `OnError` on the subscription stream (previously thrown from `StartAsync`).
  Per-message parse errors also terminate the stream via `OnError` (previously silently
  swallowed). Applies to the WS transport; SSE already behaved this way.
- **An empty HTTP 200 body now yields `Data = default` instead of throwing.** The body
  used to be parsed with `JsonDocument.Parse`, which threw on an empty response. Callers
  that relied on the exception to detect a broken response must check
  `GraphResult.HasData` / `HasErrors` explicitly.
- **`QueryExecutor.ProcessResponseFull(string, name)` / `ProcessResponse(string, ...)`: an
  empty string no longer throws.** They used to parse with `JsonDocument.Parse`, which threw
  `JsonException` on `""`; they now return a result with `Data = default` and no errors, the
  same as an empty HTTP body. A `null` string throws `ArgumentNullException`; malformed or
  non-object JSON still throws `JsonException`.
- **One envelope parser for every response path.** Typed queries, `GraphClient.ExecuteAsync`
  (GraphQL text), the public `ProcessResponse` / `ProcessResponseFull` overloads (`string`,
  `byte[]`, `JsonElement`) and subscription payloads all parse `data` / `errors` /
  `extensions` with the internal `GraphEnvelopeReader` (`Utf8JsonReader`, no
  `JsonDocument`), so they can no longer disagree. The `JsonElement` overloads now reject
  a non-object root with `JsonException` instead of `InvalidOperationException`.
- **WebSocket: unknown message types are ignored** instead of terminating the
  subscription with `InvalidDataException`. This matches the SSE transport's tolerance for
  unknown event types and keeps forward compatibility with proxies/servers.
- **A failed initial WebSocket connect or handshake no longer retries in the background.** The
  exception surfaces from `StartAsync`; previously the transport's `Error` disconnect
  also started the bounded reconnect loop, re-running request hooks up to five times and
  reporting a second, delayed error for a failure the caller had already handled.
- **WebSocket close codes follow the graphql-ws reference client.** Fatal: `4004`, `4005`,
  `4400`, `4401`, `4406`, `4409`, `4429`, `4500` and fatal internal `1xxx` codes.
  Retryable: `4403`, `4408`, `4499` and `4504`. Previously `4408` was treated as fatal.
  After a fatal close the transport no longer reconnects in the background.
- **WebSocket reconnect is owned by the subscription** (not by Websocket.Client's own
  loop, which retries forever and goes silent after an error). A dropped connection
  retries up to `SubscriptionRetryAttempts` times with exponential backoff plus
  300-3000 ms jitter (graphql-ws default). A successful `connection_ack` resets the
  budget. When the budget is spent, the subscription fails once with an `IOException`
  whose inner exception is the last failure. Set to 0 to fail on the first drop. Every
  attempt opens a fresh socket.
- A WebSocket connection that delivers no frame for 30 s is treated as lost and
  reconnected (the same window as the previous `ReconnectTimeout`, now enforced by the
  subscription itself).

### Fixed

- **A field that gains only optional arguments stays queryable** (#151). When a field got
  arguments that are all optional (Hot Chocolate's `UseFiltering()` on a nested collection, say),
  the generator turned its property into a read-only accessor: `.Include(o => o.Lines)` still
  compiled but no longer selected the field, and code that assigned the property stopped
  compiling. Regenerated, the property keeps `[GraphQLMember]` and a setter, so `Include` selects
  the field without arguments, and the method `o.Lines(where)` stays next to it. Fields with
  required arguments still have no `[GraphQLMember]` on their property.
- Two arguments at the same depth under different parents got the same variable name, and the
  server rejected the query. Every variable now has a unique name.
- `GetFirstMethodValue` reads only the exact response key, so `relatedCustomer` no longer reads
  `relatedCustomers`.
- Calling `GetRequest()` before the first query no longer skips safe mode's setup.
- WebSocket: the client pings a quiet `graphql-transport-ws` connection, and `StartAsync` fails at
  once when the server closes the socket before `connection_ack`.
- Agent tools: omits apply through interfaces, each fragment is checked once for each parent type,
  duplicate or non-object variables and directives in the wrong place are rejected, and a transport
  failure is returned as `requestError`.
- Generator: types that implement two interfaces, lowercase type names, deprecation reasons with
  backslashes or line breaks, and the nullability of nested lists (taken from the outer list) generate
  correctly.
- Standalone clients compile in a project that builds XML docs with warnings as errors. The runtime
  copy had missing `param` tags and `cref`s that were ambiguous or resolved only under the package
  namespace. The standalone build check now builds with docs and warnings as errors.
- A batch now completes synchronously when the HTTP handler answers synchronously, as a single query
  already did. Before, the batch started its requests with `Parallel.ForEachAsync`, which always
  continues on new tasks. An app that prerenders on the host and answers the same requests in the
  browser from a recording now gets the batch data in the first render. The requests still run
  concurrently, with at most `MaxDegreeOfParallelism` in flight and off the caller's synchronization
  context, and a request that throws still stops the others. One change: the synchronous start of the
  first requests (request hooks, serialization, a handler that blocks) now runs on the caller's thread,
  one request after the other.
- Generated clients now compile in a project with `<ImplicitUsings>disable</ImplicitUsings>`. Generated
  files used `Func<>`, `HttpClient`, `CancellationToken` and other types from the implicit usings without
  a `using`; each file now writes out the ones it needs, as the standalone runtime copy already did. The
  test clients build with implicit usings off, and so does `scripts/check-standalone-build.ps1`.
- Standalone clients now compile in a project without Nerdbank.GitVersioning. The runtime copy read
  its User-Agent version from `ThisAssembly`, which only the packages have, so the build failed with
  CS0103 (`The name 'ThisAssembly' does not exist`). The copy now uses `RuntimeInfo.Version`; the
  packages still send their file version. CI builds the standalone test client in a project outside
  the repository (`scripts/check-standalone-build.ps1`) so this stays caught.
- The safe-mode schema cache key includes the schema type, so clients with their own runtime copy
  that share an `IMemoryCache` and an endpoint no longer read each other's cached schema
  (`InvalidCastException`).
- A server `complete` frame now completes the typed subscription observable. Previously
  the observable stayed open after the server finished the stream.
- A `Fault` overflow in one subscriber no longer starves other subscribers of the same
  observable.
- `WSConnectionInitPayload` default returns a completed task instead of a null task.
- `SSEClient` dispose race: the response handed off under the lock is now used via the
  local, so `Dispose()` during connect can no longer cause an NRE or a spurious
  failure report.
- Safe mode's one-time setup now honours the `CancellationToken` passed to `ExecuteAsync`,
  `ExecuteWithResultAsync` and the pager (#123). Before, a cancelled first query still
  waited for the setup lock and the schema query. A cancelled schema query is not cached:
  the next query runs it again. New overloads `GetRequestAsync(CancellationToken)`,
  `GetRequestAsJsonAsync(CancellationToken)` and
  `GraphClient.GetSchemaForSafeModeAsync(CancellationToken)` take the token; the existing
  parameterless methods are unchanged.

### Performance

- Responses are read as a stream and parsed directly from UTF-8 bytes
  (`GraphEnvelopeReader`): no `JsonDocument`, no UTF-16 round trip, sibling root fields
  are skipped without materializing them, and the buffered body is parsed in place
  (no second copy).
- One shared frozen `JsonSerializerOptions` per process instead of per-client metadata
  rebuilds.
- SSE events are delivered to subscribers as UTF-8 bytes; string decoding only happens
  for listeners actually attached to `Subscription`.
- A `Select(...)` projection is no longer compiled when the query is built. It runs interpreted
  first and is compiled only after its runs on one query object take about 0.5 ms, or before the
  first run when the response is 256 KB or larger. A query with a projection is built about 8 times
  faster (291 µs to 37 µs in `QueryBenchmarks`).
- `GraphQLMember` and `GraphQLArgument` attributes are read once for each member and cached. Parsing a
  projection lambda takes 4.6 µs instead of 30 µs, and a query with no lambda is built in 140 ns
  instead of 470 ns.
- The response body of a query, and the string given to `ProcessResponse`, are read into a buffer from
  `ArrayPool<byte>.Shared`. A body of 85 KB or more no longer goes on the large object heap: reading
  100 customers (105 KB) allocates 188 KB instead of 291 KB and causes no gen 2 collections.
- What the query builder needs to know about a type (list element type, scalar or object, its scalar
  fields) is found once for each type and cached, and the query text is written with one
  `StringBuilder`. Building and rendering a query with `Select()` takes 0.9 µs instead of 1.4 µs.
