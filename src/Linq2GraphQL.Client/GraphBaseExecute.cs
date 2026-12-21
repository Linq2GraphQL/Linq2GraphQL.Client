using Linq2GraphQL.Client.Common;
using Linq2GraphQL.Client.Schema;
using Linq2GraphQL.Client.Visitors;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Text.Json;

namespace Linq2GraphQL.Client;

public abstract class GraphBaseExecute<T, TResult>
{
    protected readonly GraphClient client;
    protected readonly OperationType operationType;
    protected readonly QueryExecutor<T> queryExecutor;
    public readonly QueryNode QueryNode;
    protected readonly Func<T, TResult> mapper;
    protected readonly Expression<Func<T, TResult>> selector;
    private readonly ProjectionMapper<T, TResult> projectionMapper;

    private readonly SemaphoreSlim _lock = new(1, 1);
    private volatile bool intialized;
    private GraphQLSchema schema;
    private string operationName;
    private bool? persistedQuery;

    public GraphBaseExecute(GraphClient client, OperationType operationType, QueryNode queryNode,
        Expression<Func<T, TResult>> selector)
    {
        this.client = client;
        this.operationType = operationType;
        this.QueryNode = queryNode;
        // Identity selector (r => r) is the common case — no mapper; ConvertResult handles a null mapper as identity.
        projectionMapper = selector == null || selector.Body == selector.Parameters[0]
            ? null
            : new ProjectionMapper<T, TResult>(NullPropagatingVisitor.Rewrite(selector));
        this.mapper = projectionMapper == null ? null : projectionMapper.Invoke;
        this.selector = selector;
        queryExecutor = new QueryExecutor<T>(client);
    }

    private async Task InitQueryAsync(CancellationToken cancellationToken)
    {
        // Fast path: initialization is one-shot; skip the semaphore once done.
        if (intialized)
        {
            return;
        }

        // Outside the try: a cancelled wait never acquired the lock, so it must not release it.
        await _lock.WaitAsync(cancellationToken);
        try
        {
            if (!intialized)
            {
                // A cancelled schema fetch throws before intialized is set, so the next caller retries.
                schema = await client.GetSchemaForSafeModeAsync(cancellationToken);
                QueryNode.SetAllUniqueVariableNames();
                QueryNode.AddPrimitiveChildren(true, schema);
                intialized = true;
            }

        }
        finally
        {
            _lock.Release();
        }
    }

    public GraphQLSchema Schema => schema;

    internal GraphClient Client => client;

    internal OperationType OperationType => operationType;

    /// <summary>The name set with <c>WithOperationName</c>, or null to let the client name the operation.</summary>
    internal string OperationName => operationName;

    /// <summary>Sets the name this operation is sent with, in place of the one the client would give it.</summary>
    protected void SetOperationName(string name)
    {
        operationName = OperationNameRules.Validate(name, nameof(name));
    }

    /// <summary>The choice set with <c>WithPersistedQuery</c>, or null to follow the client's setting.</summary>
    internal bool? PersistedQuery => persistedQuery;

    /// <summary>Sends this operation as an automatic persisted query, or not, whatever the client's setting.</summary>
    protected void SetPersistedQuery(bool use)
    {
        persistedQuery = use;
    }

    /// <summary>The one-time setup a request needs, done for a batch that renders the query itself.</summary>
    internal Task InitializeAsync(CancellationToken cancellationToken)
    {
        return InitQueryAsync(cancellationToken);
    }

    public Task<string> GetRequestAsJsonAsync()
    {
        return GetRequestAsJsonAsync(CancellationToken.None);
    }

    /// <summary>
    /// Like <see cref="GetRequestAsJsonAsync()"/>, but the one-time safe-mode setup (waiting for
    /// initialization and the schema query) stops when <paramref name="cancellationToken"/> is cancelled.
    /// </summary>
    public async Task<string> GetRequestAsJsonAsync(CancellationToken cancellationToken)
    {
        var request = await GetRequestAsync(cancellationToken);


        var result = request.Query;

        result += Environment.NewLine;
        result += Environment.NewLine;
        result += JsonSerializer.Serialize(request.Variables, client.SerializerOptions);

        return result;
    }


    /// <summary>
    /// The request this query would send, built without contacting the server: safe mode's schema check is
    /// skipped, so automatically included fields are not validated against the live schema. Use it to show or
    /// log a query; <see cref="GetRequestAsync(CancellationToken)"/> builds the request the query actually sends.
    /// </summary>
    public GraphQLRequest GetRequest()
    {
        QueryNode node;
        _lock.Wait();
        try
        {
            // The query itself is left for GetRequestAsync to set up, so its safe-mode check still runs.
            node = intialized ? QueryNode : QueryNode.Clone();
        }
        finally
        {
            _lock.Release();
        }

        if (node != QueryNode)
        {
            node.SetAllUniqueVariableNames();
            node.AddPrimitiveChildren(true, null);
        }

        return CreateRequest(node);
    }

    public Task<GraphQLRequest> GetRequestAsync()
    {
        return GetRequestAsync(CancellationToken.None);
    }

    /// <summary>
    /// Builds the request this query sends. The first call does one-time setup: with
    /// <see cref="GraphClientOptions.UseSafeMode"/> on, that includes the schema query (unless the schema is
    /// already cached). Cancelling <paramref name="cancellationToken"/> stops waiting for that setup and cancels
    /// this caller's schema query; nothing is cached, so a later call starts the setup again.
    /// </summary>
    public async Task<GraphQLRequest> GetRequestAsync(CancellationToken cancellationToken)
    {
        await InitQueryAsync(cancellationToken);
        return CreateRequest(QueryNode);
    }

    private GraphQLRequest CreateRequest(QueryNode node)
    {
        var args = node.GetAllActiveArguments();

        var name = client.GetOperationName(operationType, [node.Name], false, operationName);

        return new GraphQLRequest
        {
            Query = Utilities.GetOperationText(operationType, name, args, node.GetQueryString()),
            OperationName = name,
            Variables = args.ToDictionary(x => x.VariableName, e => e.Value),
            UsePersistedQuery = persistedQuery
        };
    }

    /// <summary>The length of the last response this query read, which tells the projection how large the result is.</summary>
    internal long LastResponseLength { get; set; }

    public TResult ConvertResult(T result)
    {
        if (Equals(result, default(T)))
        {
            return default;
        }

        if (mapper == null)
        {
            return (TResult)(object)result;
        }
        else
        {
            return projectionMapper.Invoke(result, LastResponseLength);
        }
    }

    public GraphResult<TResult> ConvertResultFull(GraphResult<T> result)
    {
        return new GraphResult<TResult>
        {
            Data = ConvertResult(result.Data),
            Errors = result.Errors,
            Extensions = result.Extensions,
            Request = result.Request
        };
    }
}
