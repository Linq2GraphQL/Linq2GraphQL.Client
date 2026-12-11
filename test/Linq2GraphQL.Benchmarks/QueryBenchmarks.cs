using BenchmarkDotNet.Attributes;
using Linq2GraphQL.Client;
using Linq2GraphQL.TestClient;

namespace Linq2GraphQL.Benchmarks;

/// <summary>
/// Building a query: Build parses the Include and Select lambdas into the query tree (and compiles a projection);
/// BuildAndRender also writes the query text. No request is sent.
/// </summary>
public class QueryBenchmarks
{
    private SampleClient client;
    private QueryShapes.Shape shape;

    public static IEnumerable<string> Shapes => QueryShapes.All.Keys;

    [ParamsSource(nameof(Shapes))]
    public string Shape { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        client = Fixture.CreateClient();
        shape = QueryShapes.All[Shape];
    }

    [Benchmark]
    public object Build() => shape.Build(client);

    [Benchmark]
    public Task<GraphQLRequest> BuildAndRender() => shape.Render(client);
}
