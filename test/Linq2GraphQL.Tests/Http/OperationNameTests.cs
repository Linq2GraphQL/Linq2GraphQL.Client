using Linq2GraphQL.Client;
using Linq2GraphQL.TestClient;

namespace Linq2GraphQL.Tests.Http;

public class OperationNameTests : IDisposable
{
    private readonly HttpTestServer server = new();

    public void Dispose()
    {
        server.Dispose();
    }

    [Fact]
    public async Task Query_IsNamedAfterItsRootField()
    {
        var result = await server.CreateClient().Query.Hello("Jocke").Select().ExecuteAsync();

        Assert.Equal("Hello, Jocke!", result);
        var request = Assert.Single(server.Recorder.Requests);
        Assert.StartsWith("query Hello(", request.Query);
        Assert.Equal("Hello", request.OperationName);
    }

    [Fact]
    public async Task Mutation_IsNamedAfterItsRootField()
    {
        var result = await server.CreateClient().Mutation.SetName("Kalle").Select().ExecuteAsync();

        Assert.Equal("New Name is: Kalle", result);
        var request = Assert.Single(server.Recorder.Requests);
        Assert.StartsWith("mutation SetName(", request.Query);
        Assert.Equal("SetName", request.OperationName);
    }

    [Fact]
    public async Task WithOperationName_NamesTheOperation()
    {
        var result = await server.CreateClient().Query.Hello("Jocke").Select().WithOperationName("Greeting")
            .ExecuteAsync();

        Assert.Equal("Hello, Jocke!", result);
        var request = Assert.Single(server.Recorder.Requests);
        Assert.StartsWith("query Greeting(", request.Query);
        Assert.Equal("Greeting", request.OperationName);
    }

    [Fact]
    public async Task WithOperationName_KeepsTheCursorQueryType()
    {
        var pager = server.CreateClient().Query.Orders(first: 2).Include(e => e.Nodes).Select()
            .WithOperationName("FirstOrders").AsPager();

        var page = await pager.NextPageAsync();

        Assert.Equal(2, page.Nodes.Count);
        Assert.All(server.Recorder.Requests, request => Assert.Equal("FirstOrders", request.OperationName));
    }

    [Theory]
    [InlineData("")]
    [InlineData("1Hello")]
    [InlineData("Hello World")]
    [InlineData("Hello-World")]
    [InlineData("Hellö")]
    public void WithOperationName_RejectsANameThatIsNotAGraphQLName(string name)
    {
        var query = server.CreateClient().Query.Hello().Select();

        Assert.Throws<ArgumentException>(() => query.WithOperationName(name));
    }

    [Fact]
    public async Task None_SendsAnonymousOperations()
    {
        var client = server.CreateClient(new GraphClientOptions { OperationNames = OperationNaming.None });

        await client.Query.Hello("Jocke").Select().ExecuteAsync();

        var request = Assert.Single(server.Recorder.Requests);
        Assert.StartsWith("query(", request.Query);
        Assert.False(request.Json.TryGetProperty("operationName", out _));
    }

    [Fact]
    public async Task Provider_NamesOperations()
    {
        OperationNameContext? seen = null;
        var client = server.CreateClient(new GraphClientOptions
        {
            OperationNameProvider = context =>
            {
                seen = context;
                return "Shop_" + context.RootFields[0];
            }
        });

        await client.Query.Hello("Jocke").Select().ExecuteAsync();

        Assert.Equal("Shop_hello", Assert.Single(server.Recorder.Requests).OperationName);
        Assert.Equal(OperationType.Query, seen!.OperationType);
        Assert.False(seen.IsBatch);
    }

    [Fact]
    public async Task Provider_ReturningNull_FallsBackToOperationNames()
    {
        var client = server.CreateClient(new GraphClientOptions { OperationNameProvider = _ => null });

        await client.Query.Hello().Select().ExecuteAsync();

        Assert.Equal("Hello", Assert.Single(server.Recorder.Requests).OperationName);
    }

    [Fact]
    public async Task Provider_ReturningAnInvalidName_Throws()
    {
        var client = server.CreateClient(new GraphClientOptions { OperationNameProvider = _ => "not valid" });

        await Assert.ThrowsAsync<ArgumentException>(() => client.Query.Hello().Select().ExecuteAsync());
    }

    [Fact]
    public async Task WithOperationName_WinsOverTheProvider()
    {
        var client = server.CreateClient(new GraphClientOptions { OperationNameProvider = _ => "FromProvider" });

        await client.Query.Hello().Select().WithOperationName("FromQuery").ExecuteAsync();

        Assert.Equal("FromQuery", Assert.Single(server.Recorder.Requests).OperationName);
    }

    [Fact]
    public async Task SafeModeSchemaQuery_IsNamedIntrospectionQuery()
    {
        var client = server.CreateClient(new GraphClientOptions { UseSafeMode = true },
            new Uri($"https://{Guid.NewGuid():N}.local/graphql/"));

        await client.Query.Hello().Select().ExecuteAsync();

        var schemaRequest = server.Recorder.Requests[0];
        Assert.Equal("IntrospectionQuery", schemaRequest.OperationName);
        Assert.StartsWith("query IntrospectionQuery {", schemaRequest.Query);
    }

    [Fact]
    public async Task Batch_MergedQueriesGetOneName()
    {
        string? hello = null;
        List<Customer>? customers = null;

        await server.CreateClient().CreateBatch()
            .Query(c => c.Query.Hello("Jocke").Select().OnResult(r => hello = r))
            .Query(c => c.Query.Customers().Select().OnResult(r => customers = r))
            .ExecuteAsync();

        Assert.Equal("Hello, Jocke!", hello);
        Assert.NotEmpty(customers!);
        var request = Assert.Single(server.Recorder.Requests);
        Assert.Equal("BatchHelloCustomers", request.OperationName);
        Assert.StartsWith("query BatchHelloCustomers(", request.Query);
    }

    [Fact]
    public async Task Batch_ProviderIsToldItIsABatch()
    {
        OperationNameContext? seen = null;
        var client = server.CreateClient(new GraphClientOptions
        {
            OperationNameProvider = context =>
            {
                seen = context;
                return null;
            }
        });

        await client.CreateBatch()
            .Query(c => c.Query.Hello("A").Select().OnResult(_ => { }))
            .Query(c => c.Query.Hello("B").Select().OnResult(_ => { }))
            .ExecuteAsync();

        Assert.True(seen!.IsBatch);
        Assert.Equal(["hello", "hello"], seen.RootFields);
    }

    [Fact]
    public async Task Batch_NameIsCutTo64Characters()
    {
        var batch = server.CreateClient().CreateBatch();
        for (var i = 0; i < 10; i++)
        {
            batch.Query(c => c.Query.Customers().Select().OnResult(_ => { }));
        }

        await batch.ExecuteAsync();

        var name = Assert.Single(server.Recorder.Requests).OperationName!;
        Assert.Equal(64, name.Length);
        Assert.StartsWith("BatchCustomersCustomers", name);
    }

    [Fact]
    public async Task Batch_SingleQueryKeepsItsOwnName()
    {
        await server.CreateClient().CreateBatch()
            .Query(c => c.Query.Hello("A").Select().WithOperationName("OnlyOne").OnResult(_ => { }))
            .ExecuteAsync();

        Assert.Equal("OnlyOne", Assert.Single(server.Recorder.Requests).OperationName);
    }

    [Fact]
    public async Task ExecuteAsync_SendsTheGivenOperationName()
    {
        var result = await server.CreateClient().GraphClient.ExecuteAsync(
            "query First { hello(name: \"A\") } query Second { hello(name: \"B\") }", null, "Second");

        Assert.Equal("Hello, B!", result.Data.GetProperty("hello").GetString());
        Assert.Equal("Second", Assert.Single(server.Recorder.Requests).OperationName);
    }

    [Fact]
    public async Task ExecuteAsync_WithoutAName_SendsNone()
    {
        await server.CreateClient().GraphClient.ExecuteAsync("{ hello }");

        Assert.False(Assert.Single(server.Recorder.Requests).Json.TryGetProperty("operationName", out _));
    }
}
