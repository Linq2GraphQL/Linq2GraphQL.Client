using BenchmarkDotNet.Attributes;
using Linq2GraphQL.Client;
using Linq2GraphQL.TestClient;

namespace Linq2GraphQL.Benchmarks;

/// <summary>
/// Steady state: Read deserializes a response body only; Execute builds the query, sends it to a canned handler
/// and reads the response. ExecuteProjection maps the result with a small projection, ExecuteRichProjection with one
/// that builds an object and a list for each customer.
/// </summary>
public class ResponseBenchmarks
{
    private SampleClient client;
    private string body;

    [Params(1, 100, 1000)]
    public int Customers { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        body = Fixture.CustomersResponse(Customers);
        client = Fixture.CreateClient(body);
    }

    [Benchmark]
    public List<Customer> Read() =>
        new QueryExecutor<List<Customer>>(client.GraphClient).ProcessResponse(body, "customers", null);

    [Benchmark]
    public Task<List<Customer>> Execute() => QueryShapes.CustomersWithOrderLines(client).ExecuteAsync();

    [Benchmark]
    public Task<List<string>> ExecuteProjection() => client.Query.Customers()
        .Select(customers => customers.Select(c => c.CustomerName).ToList())
        .ExecuteAsync();

    [Benchmark]
    public Task<List<LambdaBenchmarks.CustomerOrders>> ExecuteRichProjection() =>
        client.Query.Customers().Select(LambdaBenchmarks.Selector).ExecuteAsync();
}
