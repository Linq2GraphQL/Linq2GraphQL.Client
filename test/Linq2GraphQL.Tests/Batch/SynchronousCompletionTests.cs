using System.Collections.Concurrent;
using System.Net;
using Linq2GraphQL.Client;
using Linq2GraphQL.TestClient;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Linq2GraphQL.Tests.Batch;

/// <summary>
/// How a batch runs its requests: an app that prerenders on the host can answer the same requests in the browser
/// from a recording, with a handler that returns a completed task, and the query or batch must then complete
/// synchronously so the first render has its data. The requests still run concurrently, within the limit, and off
/// the caller's synchronization context.
/// </summary>
public sealed class SynchronousCompletionTests : IDisposable
{
    private static readonly string[] Names = ["a", "b", "c", "d", "e", "f"];

    private readonly WebApplicationFactory<Program> application = new();
    private readonly List<IDisposable> disposables = [];

    public void Dispose()
    {
        for (var i = disposables.Count - 1; i >= 0; i--)
        {
            disposables[i].Dispose();
        }

        application.Dispose();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Query_WithSafeMode_CompletesSynchronously(bool schemaCached)
    {
        var handler = Track(new ReplayHandler { InnerHandler = application.Server.CreateHandler() });
        var recordingClient = CreateClient(handler, useSafeMode: true);
        await recordingClient.Query.Hello("Jocke").Select().ExecuteAsync();
        handler.Replay = true;

        var client = schemaCached ? recordingClient : CreateClient(handler, useSafeMode: true);
        var task = client.Query.Hello("Jocke").Select().ExecuteAsync();

        Assert.True(task.IsCompletedSuccessfully);
        Assert.Equal("Hello, Jocke!", await task);
    }

    [Theory]
    [InlineData(GraphBatchMode.SingleRequest)]
    [InlineData(GraphBatchMode.Parallel)]
    public async Task Batch_CompletesSynchronously(GraphBatchMode mode)
    {
        var handler = Track(new ReplayHandler { InnerHandler = application.Server.CreateHandler() });
        var client = CreateClient(handler, useSafeMode: true);
        await ExecuteHellosAsync(client, mode, new ConcurrentDictionary<string, string>());
        handler.Replay = true;

        var results = new ConcurrentDictionary<string, string>();
        var task = ExecuteHellosAsync(client, mode, results);

        Assert.True(task.IsCompletedSuccessfully);
        AssertAllAnswered(results);
    }

    [Theory]
    [InlineData(GraphBatchMode.SingleRequest)]
    [InlineData(GraphBatchMode.Parallel)]
    public async Task Batch_KeepsAtMostMaxDegreeOfParallelismInFlight(GraphBatchMode mode)
    {
        var handler = Track(new SlowHandler { InnerHandler = application.Server.CreateHandler() });
        var results = new ConcurrentDictionary<string, string>();

        await ExecuteHellosAsync(CreateClient(handler, useSafeMode: false), mode, results);

        AssertAllAnswered(results);
        Assert.Equal(mode == GraphBatchMode.SingleRequest ? Names.Length / 2 : Names.Length, handler.Requests);
        Assert.Equal(2, handler.MaxInFlight);
    }

    [Fact]
    public async Task Batch_SendsOffTheCallersContext_AndAnswersOnIt()
    {
        var handler = Track(new SlowHandler { InnerHandler = application.Server.CreateHandler() });
        var client = CreateClient(handler, useSafeMode: false);
        var callerContext = new MarkedContext();
        var callbackContexts = new ConcurrentQueue<SynchronizationContext?>();

        Task task;
        var testContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(callerContext);
        try
        {
            var batch = client.CreateBatch(o => o.Mode = GraphBatchMode.Parallel);
            foreach (var name in Names)
            {
                batch.Query(c => c.Query.Hello(name).Select()
                    .OnResult(_ => callbackContexts.Enqueue(SynchronizationContext.Current)));
            }

            task = batch.ExecuteAsync();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(testContext);
        }

        await task;

        Assert.Equal(Names.Length, handler.Requests);
        Assert.DoesNotContain(handler.Contexts, context => context == callerContext);
        Assert.All(callbackContexts, context => Assert.Same(callerContext, context));
        Assert.Equal(Names.Length, callbackContexts.Count);
    }

    private static Task ExecuteHellosAsync(SampleClient client, GraphBatchMode mode,
        IDictionary<string, string> results)
    {
        var batch = client.CreateBatch(o =>
        {
            o.Mode = mode;
            o.MaxDegreeOfParallelism = 2;
            o.MaxItemsPerRequest = 2;
        });
        foreach (var name in Names)
        {
            batch.Query(c => c.Query.Hello(name).Select().OnResult(r => results[name] = r));
        }

        return batch.ExecuteAsync();
    }

    private static void AssertAllAnswered(IDictionary<string, string> results)
    {
        Assert.Equal(Names.Select(n => $"Hello, {n}!"), Names.Select(n => results[n]));
    }

    private SampleClient CreateClient(HttpMessageHandler handler, bool useSafeMode)
    {
        var httpClient = Track(new HttpClient(handler, false) { BaseAddress = new Uri("https://localhost/graphql/") });
        var provider = Track(new ServiceCollection().AddMemoryCache().BuildServiceProvider());
        return new SampleClient(httpClient, Options.Create(new GraphClientOptions { UseSafeMode = useSafeMode }),
            provider);
    }

    private T Track<T>(T disposable) where T : IDisposable
    {
        disposables.Add(disposable);
        return disposable;
    }

    /// <summary>Records each answer, then answers the same request again with a completed task.</summary>
    private sealed class ReplayHandler : DelegatingHandler
    {
        private readonly ConcurrentDictionary<string, (HttpStatusCode Status, byte[] Body)> recorded = new();

        public bool Replay { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var key = request.Content!.ReadAsStringAsync(cancellationToken).GetAwaiter().GetResult();
            if (!Replay)
            {
                return RecordAsync(request, key, cancellationToken);
            }

            var (status, body) = recorded[key];
            return Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new ByteArrayContent(body), RequestMessage = request
            });
        }

        private async Task<HttpResponseMessage> RecordAsync(HttpRequestMessage request, string key,
            CancellationToken cancellationToken)
        {
            using var response = await base.SendAsync(request, cancellationToken);
            var body = await response.Content.ReadAsByteArrayAsync(cancellationToken);
            recorded[key] = (response.StatusCode, body);
            return new HttpResponseMessage(response.StatusCode)
            {
                Content = new ByteArrayContent(body), RequestMessage = request
            };
        }
    }

    /// <summary>Holds every request for a while, and records how many were in flight and on which context.</summary>
    private sealed class SlowHandler : DelegatingHandler
    {
        private int inFlight;
        private int maxInFlight;
        private int requests;

        public int MaxInFlight => Volatile.Read(ref maxInFlight);
        public int Requests => Volatile.Read(ref requests);
        public ConcurrentQueue<SynchronizationContext?> Contexts { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Contexts.Enqueue(SynchronizationContext.Current);
            Interlocked.Increment(ref requests);
            var now = Interlocked.Increment(ref inFlight);
            InterlockedMax(ref maxInFlight, now);
            try
            {
                await Task.Delay(200, cancellationToken);
                return await base.SendAsync(request, cancellationToken);
            }
            finally
            {
                Interlocked.Decrement(ref inFlight);
            }
        }

        private static void InterlockedMax(ref int target, int value)
        {
            var current = Volatile.Read(ref target);
            while (value > current)
            {
                var seen = Interlocked.CompareExchange(ref target, value, current);
                if (seen == current)
                {
                    return;
                }

                current = seen;
            }
        }
    }

    /// <summary>A context like a UI thread's: it runs posted work with itself as the current context.</summary>
    private sealed class MarkedContext : SynchronizationContext
    {
        public override void Post(SendOrPostCallback callback, object? state)
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                SetSynchronizationContext(this);
                try
                {
                    callback(state);
                }
                finally
                {
                    SetSynchronizationContext(null);
                }
            });
        }
    }
}
