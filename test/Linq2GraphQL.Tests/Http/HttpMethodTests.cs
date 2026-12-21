using System.Net.Http.Headers;
using Linq2GraphQL.Client;

namespace Linq2GraphQL.Tests.Http;

public class HttpMethodTests : IDisposable
{
    private readonly HttpTestServer server = new();

    public void Dispose()
    {
        server.Dispose();
    }

    [Fact]
    public async Task EveryRequest_AcceptsTheGraphQLResponseMediaType()
    {
        await server.CreateClient().Query.Hello().Select().ExecuteAsync();

        Assert.Equal("application/graphql-response+json, application/json; q=0.9",
            Assert.Single(server.Recorder.Requests).Accept);
    }

    [Fact]
    public async Task ConfigureRequest_CanReplaceTheAcceptHeader()
    {
        var client = server.CreateClient(new GraphClientOptions
        {
            ConfigureRequest = (request, _) =>
            {
                request.Headers.Accept.Clear();
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                return ValueTask.CompletedTask;
            }
        });

        await client.Query.Hello().Select().ExecuteAsync();

        Assert.Equal("application/json", Assert.Single(server.Recorder.Requests).Accept);
    }

    [Fact]
    public async Task ValidationError_UnderTheNewMediaType_IsAGraphQLError()
    {
        var result = await server.CreateClient().GraphClient.ExecuteAsync("{ noSuchField }");

        Assert.True(result.HasErrors);
        Assert.Contains("noSuchField", result.Errors![0].Message);
    }

    [Fact]
    public async Task Post_IsTheDefault()
    {
        await server.CreateClient().Query.Hello().Select().ExecuteAsync();

        Assert.Equal("POST", Assert.Single(server.Recorder.Requests).Method);
    }

    [Fact]
    public async Task Get_SendsQueriesInTheUrl()
    {
        var client = server.CreateClient(new GraphClientOptions { QueryHttpMethod = GraphHttpMethod.Get });

        var result = await client.Query.Hello("Jocke").Select().ExecuteAsync();

        Assert.Equal("Hello, Jocke!", result);
        var request = Assert.Single(server.Recorder.Requests);
        Assert.Equal("GET", request.Method);
        Assert.Equal("", request.Body);
        Assert.StartsWith("query Hello(", request.Query);
        Assert.Equal("Hello", request.OperationName);
        Assert.Equal("Jocke", request.Json.GetProperty("variables").EnumerateObject().Single().Value.GetString());
    }

    [Fact]
    public async Task Get_KeepsTheBaseAddressQueryString()
    {
        var client = server.CreateClient(new GraphClientOptions { QueryHttpMethod = GraphHttpMethod.Get },
            new Uri("https://localhost:7184/graphql/?tenant=a"));

        await client.Query.Hello().Select().ExecuteAsync();

        Assert.StartsWith("?tenant=a&query=", Assert.Single(server.Recorder.Requests).Uri.Query);
    }

    [Fact]
    public async Task Get_SendsMutationsAsPost()
    {
        var client = server.CreateClient(new GraphClientOptions { QueryHttpMethod = GraphHttpMethod.Get });

        await client.Mutation.SetName("A").Select().ExecuteAsync();

        Assert.Equal("POST", Assert.Single(server.Recorder.Requests).Method);
    }

    [Fact]
    public async Task Get_FallsBackToPost_WhenTheUrlIsTooLong()
    {
        var client = server.CreateClient(new GraphClientOptions
        {
            QueryHttpMethod = GraphHttpMethod.Get, MaxGetUrlLength = 100
        });

        var result = await client.Query.Hello("Jocke").Select().ExecuteAsync();

        Assert.Equal("Hello, Jocke!", result);
        Assert.Equal("POST", Assert.Single(server.Recorder.Requests).Method);
    }

    [Fact]
    public async Task Get_TextQuery_IsSentAsGet()
    {
        var client = server.CreateClient(new GraphClientOptions { QueryHttpMethod = GraphHttpMethod.Get });

        var result = await client.GraphClient.ExecuteAsync("# a comment\n{ hello }");

        Assert.Equal("Hello, World!", result.Data.GetProperty("hello").GetString());
        Assert.Equal("GET", Assert.Single(server.Recorder.Requests).Method);
    }

    [Theory]
    [InlineData("mutation { setName(name: \"A\") }")]
    [InlineData("query A { hello } mutation B { setName(name: \"A\") }")]
    [InlineData("fragment F on Query { hello } query { ...F }")]
    public async Task Get_TextThatIsNotPlainlyAQuery_IsSentAsPost(string text)
    {
        var client = server.CreateClient(new GraphClientOptions { QueryHttpMethod = GraphHttpMethod.Get });

        await client.GraphClient.ExecuteAsync(text, null, text.Contains("mutation B") ? "B" : null);

        Assert.Equal("POST", Assert.Single(server.Recorder.Requests).Method);
    }

    [Fact]
    public async Task GetForPersistedQueries_SendsTheHashAsGet_AndTheTextAsPost()
    {
        var client = server.CreateClient(new GraphClientOptions
        {
            PersistedQueries = PersistedQueryMode.Automatic, QueryHttpMethod = GraphHttpMethod.GetForPersistedQueries
        });

        Assert.Equal("Hello, A!", await client.Query.Hello("A").Select().ExecuteAsync());
        Assert.Equal("Hello, B!", await client.Query.Hello("B").Select().ExecuteAsync());

        var requests = server.Recorder.Requests;
        Assert.Equal(["GET", "POST", "GET"], requests.Select(r => r.Method));
        Assert.Null(requests[0].Query);
        Assert.DoesNotContain("query=", requests[2].Uri.Query);
        Assert.Contains("extensions=", requests[2].Uri.Query);
    }

    [Fact]
    public async Task GetWithPersistedQueries_SendsBothAttemptsAsGet()
    {
        var client = server.CreateClient(new GraphClientOptions
        {
            PersistedQueries = PersistedQueryMode.Automatic, QueryHttpMethod = GraphHttpMethod.Get
        });

        Assert.Equal("Hello, A!", await client.Query.Hello("A").Select().ExecuteAsync());

        Assert.Equal(["GET", "GET"], server.Recorder.Requests.Select(r => r.Method));
    }

    [Fact]
    public async Task Batch_OfQueries_IsSentAsGet()
    {
        var client = server.CreateClient(new GraphClientOptions { QueryHttpMethod = GraphHttpMethod.Get });
        string? first = null;

        await client.CreateBatch()
            .Query(c => c.Query.Hello("A").Select().OnResult(r => first = r))
            .Query(c => c.Query.Hello("B").Select().OnResult(_ => { }))
            .ExecuteAsync();

        Assert.Equal("Hello, A!", first);
        Assert.Equal("GET", Assert.Single(server.Recorder.Requests).Method);
    }
}
