using System.Linq.Expressions;
using System.Text.Json;
using BenchmarkDotNet.Attributes;
using Linq2GraphQL.Client;
using Linq2GraphQL.Client.Visitors;
using Linq2GraphQL.TestClient;

namespace Linq2GraphQL.Benchmarks;

/// <summary>
/// The steps one Select projection goes through, measured on their own: parse into the query tree, null-safe
/// rewrite, compile, and running the mapper on a result of 10 customers, compiled or interpreted.
/// </summary>
public class LambdaBenchmarks
{
    public sealed record CustomerOrders(string Name, List<Guid> Orders);

    internal static readonly Expression<Func<List<Customer>, List<CustomerOrders>>> Selector = customers => customers
        .Select(c => new CustomerOrders(c.CustomerName, c.Orders.Select(o => o.OrderId).ToList()))
        .ToList();

    private List<Customer> result;

    [GlobalSetup]
    public void Setup() => result = Customers(10);

    internal static List<Customer> Customers(int count)
    {
        using var document = JsonDocument.Parse(Fixture.CustomersResponse(count));
        return document.RootElement.GetProperty("data").GetProperty("customers")
            .Deserialize<List<Customer>>(Fixture.CreateClient().GraphClient.SerializerOptions);
    }

    [Benchmark]
    public QueryNode Parse()
    {
        var node = new QueryNode(typeof(List<Customer>), "customers", null, null, true);
        Utilities.ParseExpression(Selector, node);
        return node;
    }

    [Benchmark]
    public Expression RewriteNullSafe() => NullPropagatingVisitor.Rewrite(Selector);

    [Benchmark]
    public Delegate Compile() => NullPropagatingVisitor.Rewrite(Selector).Compile();

    [Benchmark]
    public Delegate CompileInterpreted() => NullPropagatingVisitor.Rewrite(Selector).Compile(preferInterpretation: true);

    [Benchmark]
    public List<CustomerOrders> CompileAndRun() => NullPropagatingVisitor.Rewrite(Selector).Compile()(result);

    [Benchmark]
    public List<CustomerOrders> InterpretAndRun() =>
        NullPropagatingVisitor.Rewrite(Selector).Compile(preferInterpretation: true)(result);
}

/// <summary>
/// Running a projection mapper that is already built, compiled against interpreted, to find where compiling
/// pays off.
/// </summary>
public class MapperRunBenchmarks
{
    private Func<List<Customer>, List<LambdaBenchmarks.CustomerOrders>> compiled;
    private Func<List<Customer>, List<LambdaBenchmarks.CustomerOrders>> interpreted;
    private List<Customer> result;

    [Params(10, 1000)]
    public int Customers { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        result = LambdaBenchmarks.Customers(Customers);
        var selector = NullPropagatingVisitor.Rewrite(LambdaBenchmarks.Selector);
        compiled = selector.Compile();
        interpreted = selector.Compile(preferInterpretation: true);
    }

    [Benchmark(Baseline = true)]
    public List<LambdaBenchmarks.CustomerOrders> Compiled() => compiled(result);

    [Benchmark]
    public List<LambdaBenchmarks.CustomerOrders> Interpreted() => interpreted(result);
}
