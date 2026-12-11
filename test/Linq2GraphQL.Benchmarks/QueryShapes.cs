using Linq2GraphQL.Client;
using Linq2GraphQL.TestClient;

namespace Linq2GraphQL.Benchmarks;

/// <summary>
/// The queries the benchmarks build, from the simplest to lambdas with projections, captured locals and fields
/// with arguments.
/// </summary>
public static class QueryShapes
{
    public sealed record Shape(Func<SampleClient, object> Build, Func<SampleClient, Task<GraphQLRequest>> Render);

    public static GraphQueryExecute<List<Customer>, List<Customer>> CustomersWithOrderLines(SampleClient client) =>
        client.Query.Customers().Include(customers => customers.Select(c => c.Orders.Select(o => o.Lines))).Select();

    public static readonly Dictionary<string, Shape> All = new()
    {
        ["Select()"] = Of(client => client.Query.Customers().Select()),
        ["Include"] = Of(CustomersWithOrderLines),
        ["Projection"] = Of(client => client.Query.Customers()
            .Select(customers => customers
                .Select(c => new { c.CustomerName, Orders = c.Orders.Select(o => o.OrderId).ToList() })
                .ToList())),
        ["Arguments"] = Of(client =>
        {
            var relationType = 2;
            return client.Query.Customers()
                .Select(customers => customers
                    .Select(c => new { c.CustomerName, Related = c.RelatedCustomer(relationType).CustomerName })
                    .ToList());
        }),
        ["Paging"] = Of(client => client.Query.Orders(first: 10)
            .Select(page => page.Nodes.Select(n => new { n.OrderId, n.Customer.CustomerName }).ToList())),
    };

    private static Shape Of<T, TResult>(Func<SampleClient, GraphQueryExecute<T, TResult>> build) =>
        new(build, client => build(client).GetRequestAsync());
}
