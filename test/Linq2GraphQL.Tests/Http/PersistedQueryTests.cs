using System.Net;
using System.Security.Cryptography;
using System.Text;
using Linq2GraphQL.Client;
using Linq2GraphQL.TestClient;

namespace Linq2GraphQL.Tests.Http;

public class PersistedQueryTests : IDisposable
{
    private static readonly GraphClientOptions Automatic = new() { PersistedQueries = PersistedQueryMode.Automatic };

    private readonly HttpTestServer server = new();

    public void Dispose()
    {
        server.Dispose();
    }

    private static string Sha256Hex(string text)
    {
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    [Fact]
    public async Task FirstCall_SendsTheHash_ThenTheQueryWithIt()
    {
        var result = await server.CreateClient(Automatic).Query.Hello("Jocke").Select().ExecuteAsync();

        Assert.Equal("Hello, Jocke!", result);
        var requests = server.Recorder.Requests;
        Assert.Equal(2, requests.Count);

        Assert.Null(requests[0].Query);
        Assert.NotNull(requests[0].PersistedQueryHash);
        Assert.Equal("Hello", requests[0].OperationName);

        Assert.NotNull(requests[1].Query);
        Assert.Equal(Sha256Hex(requests[1].Query!), requests[1].PersistedQueryHash);
        Assert.Equal(requests[0].PersistedQueryHash, requests[1].PersistedQueryHash);
    }

    [Fact]
    public async Task SecondCall_SendsOnlyTheHash()
    {
        var client = server.CreateClient(Automatic);
        await client.Query.Hello("Jocke").Select().ExecuteAsync();

        var result = await client.Query.Hello("Kalle").Select().ExecuteAsync();

        Assert.Equal("Hello, Kalle!", result);
        var last = server.Recorder.Requests[^1];
        Assert.Equal(3, server.Recorder.Requests.Count);
        Assert.Null(last.Query);
        Assert.NotNull(last.PersistedQueryHash);
    }

    [Fact]
    public async Task NestedFieldArguments_DoNotChangeTheHash()
    {
        var client = server.CreateClient(Automatic);
        var first = await client.Query.Orders(1)
            .Select(e => e.Nodes.Select(n => n.OrderHello("Jocke", 1)))
            .ExecuteAsync();

        var second = await client.Query.Orders(1)
            .Select(e => e.Nodes.Select(n => n.OrderHello("Kalle", 2)))
            .ExecuteAsync();

        Assert.Equal("Hello, Jocke [1]", first.Single());
        Assert.Equal("Hello, Kalle [2]", second.Single());
        var requests = server.Recorder.Requests;
        Assert.Equal(3, requests.Count);
        Assert.Null(requests[2].Query);
        Assert.Equal(requests[0].PersistedQueryHash, requests[2].PersistedQueryHash);
    }

    [Fact]
    public async Task Off_SendsTheQueryWithoutAHash()
    {
        await server.CreateClient().Query.Hello().Select().ExecuteAsync();

        var request = Assert.Single(server.Recorder.Requests);
        Assert.NotNull(request.Query);
        Assert.Null(request.PersistedQueryHash);
    }

    [Fact]
    public async Task Mutation_UsesPersistedQueries()
    {
        var client = server.CreateClient(Automatic);

        Assert.Equal("New Name is: A", await client.Mutation.SetName("A").Select().ExecuteAsync());
        Assert.Equal("New Name is: B", await client.Mutation.SetName("B").Select().ExecuteAsync());

        Assert.Equal(3, server.Recorder.Requests.Count);
        Assert.Null(server.Recorder.Requests[^1].Query);
    }

    [Fact]
    public async Task ExecuteAsyncWithText_UsesPersistedQueries()
    {
        var client = server.CreateClient(Automatic);

        await client.GraphClient.ExecuteAsync("{ hello }");
        var result = await client.GraphClient.ExecuteAsync("{ hello }");

        Assert.Equal("Hello, World!", result.Data.GetProperty("hello").GetString());
        Assert.Equal(3, server.Recorder.Requests.Count);
    }

    [Fact]
    public async Task Batch_UsesPersistedQueries()
    {
        var client = server.CreateClient(Automatic);
        string? first = null;
        string? second = null;

        await client.CreateBatch()
            .Query(c => c.Query.Hello("A").Select().OnResult(r => first = r))
            .Query(c => c.Query.Hello("B").Select().OnResult(r => second = r))
            .ExecuteAsync();

        Assert.Equal("Hello, A!", first);
        Assert.Equal("Hello, B!", second);
        Assert.Equal(2, server.Recorder.Requests.Count);
        Assert.Null(server.Recorder.Requests[0].Query);
        Assert.NotNull(server.Recorder.Requests[1].Query);
    }

    [Fact]
    public async Task ErrorsOtherThanNotFound_AreReturnedWithoutRetrying()
    {
        var client = server.CreateClient(Automatic);
        await client.Query.RaiseError("first").Select().ExecuteWithResultAsync();

        var result = await client.Query.RaiseError("boom").Select().ExecuteWithResultAsync();

        Assert.True(result.HasErrors);
        Assert.Equal(3, server.Recorder.Requests.Count);
    }

    [Fact]
    public async Task ServerWithoutSupport_GetsTheFullQuery_AndIsRemembered()
    {
        var calls = new List<string>();
        var stub = new StubHttpHandler(request =>
        {
            var body = request.Content!.ReadAsStringAsync().Result;
            calls.Add(body);
            return body.Contains("\"query\"")
                ? (HttpStatusCode.OK, """{"data":{"hello":"Hello, World!"}}""")
                : (HttpStatusCode.OK,
                    """{"errors":[{"message":"PersistedQueryNotSupported","extensions":{"code":"PERSISTED_QUERY_NOT_SUPPORTED"}}]}""");
        });
        // Its own address: the client remembers per base address that the server has no support.
        var client = server.CreateClient(stub, Automatic, new Uri($"https://{Guid.NewGuid():N}.local/graphql/"));

        Assert.Equal("Hello, World!", await client.Query.Hello().Select().ExecuteAsync());
        Assert.Equal("Hello, World!", await client.Query.Hello().Select().ExecuteAsync());

        Assert.Equal(3, calls.Count);
        Assert.DoesNotContain("persistedQuery", calls[1]);
        Assert.DoesNotContain("persistedQuery", calls[2]);
    }

    [Fact]
    public async Task NotFoundCode_TriggersTheRetry()
    {
        var calls = 0;
        var stub = new StubHttpHandler(request =>
        {
            calls++;
            return request.Content!.ReadAsStringAsync().Result.Contains("\"query\"")
                ? (HttpStatusCode.OK, """{"data":{"hello":"Hi"}}""")
                : (HttpStatusCode.OK,
                    """{"errors":[{"message":"not here","extensions":{"code":"PERSISTED_QUERY_NOT_FOUND"}}]}""");
        });
        var client = server.CreateClient(stub, Automatic, new Uri($"https://{Guid.NewGuid():N}.local/graphql/"));

        Assert.Equal("Hi", await client.Query.Hello().Select().ExecuteAsync());
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task EveryAttempt_RunsTheRequestHooks()
    {
        var hookCalls = 0;
        var client = server.CreateClient(new GraphClientOptions
        {
            PersistedQueries = PersistedQueryMode.Automatic,
            ConfigureRequest = (_, _) =>
            {
                hookCalls++;
                return ValueTask.CompletedTask;
            }
        });

        await client.Query.Hello().Select().ExecuteAsync();

        Assert.Equal(2, hookCalls);
    }

    [Fact]
    public async Task WithPersistedQueryFalse_SendsTheText_OnAnAutomaticClient()
    {
        var client = server.CreateClient(Automatic);

        await client.Query.Hello("A").Select().WithPersistedQuery(false).ExecuteAsync();
        var result = await client.Query.Hello("B").Select().WithPersistedQuery(false).ExecuteAsync();

        Assert.Equal("Hello, B!", result);
        Assert.Equal(2, server.Recorder.Requests.Count);
        Assert.All(server.Recorder.Requests, request =>
        {
            Assert.NotNull(request.Query);
            Assert.Null(request.PersistedQueryHash);
        });
    }

    [Fact]
    public async Task WithPersistedQuery_SendsTheHash_OnAClientThatHasItOff()
    {
        var client = server.CreateClient();

        await client.Query.Hello("A").Select().WithPersistedQuery().ExecuteAsync();
        await client.Query.Hello("B").Select().WithPersistedQuery().ExecuteAsync();
        await client.Query.Hello("C").Select().ExecuteAsync();

        var requests = server.Recorder.Requests;
        Assert.Equal(4, requests.Count);
        Assert.Null(requests[0].Query);
        Assert.NotNull(requests[1].Query);
        Assert.Null(requests[2].Query);
        Assert.NotNull(requests[2].PersistedQueryHash);
        Assert.NotNull(requests[3].Query);
        Assert.Null(requests[3].PersistedQueryHash);
    }

    [Fact]
    public async Task WithPersistedQuery_OnACursorQuery_KeepsTheCursorType()
    {
        var pager = server.CreateClient(Automatic).Query.Orders(first: 2).Include(e => e.Nodes).Select()
            .WithPersistedQuery(false).AsPager();

        await pager.NextPageAsync();

        var request = Assert.Single(server.Recorder.Requests);
        Assert.Null(request.PersistedQueryHash);
    }

    [Fact]
    public async Task ExecuteAsyncWithText_UsePersistedQueryOverridesTheClient()
    {
        var off = server.CreateClient(Automatic);
        await off.GraphClient.ExecuteAsync("{ hello }", null, null, usePersistedQuery: false);

        var request = Assert.Single(server.Recorder.Requests);
        Assert.NotNull(request.Query);
        Assert.Null(request.PersistedQueryHash);

        // Other text than above: Hot Chocolate caches every document it runs by its hash, so it knows "{ hello }".
        var on = server.CreateClient();
        await on.GraphClient.ExecuteAsync($"{{ hello(name: \"{Guid.NewGuid():N}\") }}", null, null,
            usePersistedQuery: true);

        Assert.Equal(3, server.Recorder.Requests.Count);
        Assert.Null(server.Recorder.Requests[1].Query);
        Assert.NotNull(server.Recorder.Requests[1].PersistedQueryHash);
    }

    [Fact]
    public async Task Batch_AnItemThatTurnsItOff_TurnsItOffForTheRequest()
    {
        var client = server.CreateClient(Automatic);

        await client.CreateBatch()
            .Query(c => c.Query.Hello("A").Select().WithPersistedQuery(false).OnResult(_ => { }))
            .Query(c => c.Query.Hello("B").Select().WithPersistedQuery().OnResult(_ => { }))
            .ExecuteAsync();

        var request = Assert.Single(server.Recorder.Requests);
        Assert.NotNull(request.Query);
        Assert.Null(request.PersistedQueryHash);
    }

    [Fact]
    public async Task Batch_AnItemThatTurnsItOn_TurnsItOnForTheRequest()
    {
        var client = server.CreateClient();

        await client.CreateBatch()
            .Query(c => c.Query.Hello("A").Select().OnResult(_ => { }))
            .Query(c => c.Query.Hello("B").Select().WithPersistedQuery().OnResult(_ => { }))
            .ExecuteAsync();

        Assert.Equal(2, server.Recorder.Requests.Count);
        Assert.Null(server.Recorder.Requests[0].Query);
        Assert.NotNull(server.Recorder.Requests[0].PersistedQueryHash);
    }
}
