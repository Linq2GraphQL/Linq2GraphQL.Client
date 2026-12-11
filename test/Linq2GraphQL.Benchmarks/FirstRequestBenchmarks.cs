using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Engines;
using BenchmarkDotNet.Jobs;
using Linq2GraphQL.Client;
using Linq2GraphQL.TestClient;

namespace Linq2GraphQL.Benchmarks;

/// <summary>
/// The first request of an app: every measurement is one call in a new process, so it includes JIT and the
/// JSON metadata that later requests reuse.
/// </summary>
[Config(typeof(ColdStartConfig))]
public class FirstRequestBenchmarks
{
    private SampleClient client;

    [GlobalSetup]
    public void Setup() => client = Fixture.CreateClient(Fixture.CustomersResponse(10));

    [Benchmark]
    public Task<GraphQLRequest> FirstRequestText() => QueryShapes.CustomersWithOrderLines(client).GetRequestAsync();

    [Benchmark]
    public Task<List<Customer>> FirstExecute() => QueryShapes.CustomersWithOrderLines(client).ExecuteAsync();

    private sealed class ColdStartConfig : ManualConfig
    {
        public ColdStartConfig() => AddJob(Job.Default
            .WithStrategy(RunStrategy.ColdStart)
            .WithLaunchCount(15)
            .WithWarmupCount(0)
            .WithIterationCount(1)
            .WithInvocationCount(1)
            .WithUnrollFactor(1));
    }
}
