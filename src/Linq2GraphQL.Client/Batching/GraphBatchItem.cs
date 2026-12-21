using System.Text.Json;
using Linq2GraphQL.Client.Common;

namespace Linq2GraphQL.Client;

/// <summary>
/// A query with a result callback, ready to be added to a batch. Create one with
/// <see cref="GraphQueryExecute{T,TResult}.OnResult"/>. The query itself is not changed, so it can still be
/// executed on its own.
/// </summary>
public abstract class GraphBatchItem : IGraphBatchSlot
{
    private protected GraphBatchItem() { }

    /// <summary>The item's root field alias in a merged request; its variables carry it as a prefix.</summary>
    internal string Alias { get; set; }

    internal bool Responded { get; set; }

    internal abstract GraphClient Client { get; }

    internal abstract OperationType OperationType { get; }

    /// <summary>The GraphQL name of the item's root field.</summary>
    internal abstract string RootField { get; }

    /// <summary>The name set on the query with <c>WithOperationName</c>, or null.</summary>
    internal abstract string OperationName { get; }

    /// <summary>The choice set on the query with <c>WithPersistedQuery</c>, or null.</summary>
    internal abstract bool? PersistedQuery { get; }

    internal abstract Task InitializeAsync(CancellationToken cancellationToken);

    internal abstract string GetSelectionText();

    internal abstract IEnumerable<(string Name, string GraphType, object Value)> GetVariables();

    void IGraphBatchSlot.ReadData(ref Utf8JsonReader reader, JsonSerializerOptions options)
    {
        ReadData(ref reader, options);
    }

    internal abstract void ReadData(ref Utf8JsonReader reader, JsonSerializerOptions options);

    /// <summary>Sends the query as its own request; returns that request and the errors it got back.</summary>
    internal abstract Task<(GraphQLRequest Request, List<GraphQueryError> Errors)> ExecuteStandaloneAsync(
        CancellationToken cancellationToken);

    internal abstract Task CompleteAsync();
}

internal sealed class QueryBatchItem<T, TResult>(GraphQueryExecute<T, TResult> query, Func<TResult, Task> onResult)
    : GraphBatchItem
{
    private T data;

    private string VariablePrefix => Alias + "_";

    internal override GraphClient Client => query.Client;

    internal override OperationType OperationType => query.OperationType;

    internal override string RootField => query.QueryNode.Name;

    internal override string OperationName => query.OperationName;

    internal override bool? PersistedQuery => query.PersistedQuery;

    internal override Task InitializeAsync(CancellationToken cancellationToken)
    {
        return query.InitializeAsync(cancellationToken);
    }

    internal override string GetSelectionText()
    {
        return query.QueryNode.GetQueryString(variablePrefix: VariablePrefix, alias: Alias);
    }

    internal override IEnumerable<(string Name, string GraphType, object Value)> GetVariables()
    {
        return query.QueryNode.GetAllActiveArguments()
            .Select(argument => (VariablePrefix + argument.VariableName, argument.GraphType, argument.Value));
    }

    internal override void ReadData(ref Utf8JsonReader reader, JsonSerializerOptions options)
    {
        var start = reader.TokenStartIndex;
        data = reader.TokenType == JsonTokenType.Null
            ? default
            : Common.GraphEnvelopeReader.DeserializeField<T>(ref reader, Alias, options);
        query.LastResponseLength = reader.BytesConsumed - start;
    }

    internal override async Task<(GraphQLRequest Request, List<GraphQueryError> Errors)> ExecuteStandaloneAsync(
        CancellationToken cancellationToken)
    {
        var request = await query.GetRequestAsync(cancellationToken);
        var result = await query.ExecuteBaseWithResultAsync(request, cancellationToken);
        data = result.Data;
        return (request, result.Errors ?? []);
    }

    internal override Task CompleteAsync()
    {
        query.BaseResult = data;
        return onResult(query.ConvertResult(data));
    }
}
