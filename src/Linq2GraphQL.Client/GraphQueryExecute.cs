using Linq2GraphQL.Client.Common;
using System.Linq.Expressions;

namespace Linq2GraphQL.Client;

public class GraphCursorQueryExecute<T, TResult> : GraphQueryExecute<T, TResult> where T : ICursorPaging
{
    public GraphCursorQueryExecute(GraphClient client, OperationType operationType, QueryNode queryNode,
        Expression<Func<T, TResult>> selector) : base(client, operationType, queryNode, selector) { }

    /// <inheritdoc cref="GraphQueryExecute{T,TResult}.WithOperationName"/>
    public new GraphCursorQueryExecute<T, TResult> WithOperationName(string name)
    {
        SetOperationName(name);
        return this;
    }

    /// <inheritdoc cref="GraphQueryExecute{T,TResult}.WithPersistedQuery"/>
    public new GraphCursorQueryExecute<T, TResult> WithPersistedQuery(bool use = true)
    {
        SetPersistedQuery(use);
        return this;
    }

    public GraphCursorPager<T, TResult> AsPager()
    {
        return new GraphCursorPager<T, TResult>(this);
    }
}

public class GraphQueryExecute<T, TResult> : GraphBaseExecute<T, TResult>
{
    public GraphQueryExecute(GraphClient client, OperationType operationType, QueryNode queryNode,
        Expression<Func<T, TResult>> selector) : base(client, operationType, queryNode, selector) { }

    public T BaseResult { get; set; }

    /// <summary>
    /// Sends this operation with <paramref name="name"/> as its name, in place of the one the client gives it
    /// (see <see cref="GraphClientOptions.OperationNames"/>). Server logs and tracing tools group requests by it.
    /// In a merged batch the batch's name is used.
    /// </summary>
    /// <exception cref="ArgumentException">The name does not match <c>[_A-Za-z][_0-9A-Za-z]*</c>.</exception>
    public GraphQueryExecute<T, TResult> WithOperationName(string name)
    {
        SetOperationName(name);
        return this;
    }

    /// <summary>
    /// Sends this operation as an automatic persisted query (<paramref name="use"/> true) or always with its full
    /// text (false), in place of <see cref="GraphClientOptions.PersistedQueries"/>. Turn it off for a query that runs
    /// once or whose text changes from call to call, so it does not cost a second request and fill the server's
    /// cache; turn it on for a large query on a client that leaves persisted queries off. Requests that upload
    /// files always send their text. In a merged batch, an item that turns it off turns it off for the whole
    /// request, and otherwise an item that turns it on turns it on.
    /// </summary>
    /// <param name="use">Whether to send the operation as a persisted query.</param>
    public GraphQueryExecute<T, TResult> WithPersistedQuery(bool use = true)
    {
        SetPersistedQuery(use);
        return this;
    }

    public async Task<T> ExecuteBaseAsync(CancellationToken cancellationToken = default)
    {
        var result = await queryExecutor.ExecuteRequestAsync(QueryNode.Name, await GetRequestAsync(cancellationToken),
            cancellationToken, operationType);
        LastResponseLength = result.ResponseLength;
        BaseResult = result.Data;
        return BaseResult;
    }

    public async Task<GraphResult<T>> ExecuteBaseWithResultAsync(CancellationToken cancellationToken = default)
    {
        return await ExecuteBaseWithResultAsync(await GetRequestAsync(cancellationToken), cancellationToken);
    }

    internal async Task<GraphResult<T>> ExecuteBaseWithResultAsync(GraphQLRequest request,
        CancellationToken cancellationToken)
    {
        var result = await queryExecutor.ExecuteRawAsync(QueryNode.Name, request, cancellationToken, operationType);
        LastResponseLength = result.ResponseLength;
        BaseResult = result.Data;
        return result;
    }

    public async Task<TResult> ExecuteAsync(CancellationToken cancellationToken = default)
    {
        return ConvertResult(await ExecuteBaseAsync(cancellationToken));
    }

    public async Task<GraphResult<TResult>> ExecuteWithResultAsync(CancellationToken cancellationToken = default)
    {
        return ConvertResultFull(await ExecuteBaseWithResultAsync(cancellationToken));
    }

    /// <summary>
    /// Makes this query an item of a batch (see <see cref="GraphBatch"/>). Once the batch has executed,
    /// <paramref name="onResult"/> receives the result; it is not called when no response arrived for the item.
    /// </summary>
    public GraphBatchItem OnResult(Action<TResult> onResult)
    {
        ArgumentNullException.ThrowIfNull(onResult);
        return new QueryBatchItem<T, TResult>(this, result =>
        {
            onResult(result);
            return Task.CompletedTask;
        });
    }

    /// <inheritdoc cref="OnResult"/>
    public GraphBatchItem OnResultAsync(Func<TResult, Task> onResult)
    {
        ArgumentNullException.ThrowIfNull(onResult);
        return new QueryBatchItem<T, TResult>(this, onResult);
    }
}