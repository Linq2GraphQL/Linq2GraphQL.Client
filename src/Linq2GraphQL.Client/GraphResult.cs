namespace Linq2GraphQL.Client;

public class GraphResult<T>
{
    public T Data { get; init; }
    public List<GraphQueryError> Errors { get; init; }
    public Dictionary<string, object> Extensions { get; init; }

    internal long ResponseLength { get; init; }

    /// <summary>The request this is the result of, so <see cref="EnsureNoErrors" /> can name the query.</summary>
    internal GraphQLRequest Request { get; set; }

    public bool HasErrors => Errors is { Count: > 0 };
    public bool HasData => Data is not null;

    public void EnsureNoErrors()
    {
        if (HasErrors)
        {
            throw new GraphQueryExecutionException(Errors, Request?.Query, Request?.Variables);
        }
    }
}