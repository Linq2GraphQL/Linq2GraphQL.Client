using Linq2GraphQL.Client.Common;
using System.Linq.Expressions;

namespace Linq2GraphQL.Client;

public class GraphCursorQueryExecute<T, TResult> : GraphQueryExecute<T, TResult> where T : ICursorPaging
{
    public GraphCursorQueryExecute(GraphClient client, OperationType operationType, QueryNode queryNode,
        Expression<Func<T, TResult>> selector) : base(client, operationType, queryNode, selector) { }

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

    public async Task<T> ExecuteBaseAsync(CancellationToken cancellationToken = default)
    {
        var result = await queryExecutor.ExecuteRequestAsync(QueryNode.Name, await GetRequestAsync(cancellationToken),
            cancellationToken);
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
        var result = await queryExecutor.ExecuteRawAsync(QueryNode.Name, request, cancellationToken);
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