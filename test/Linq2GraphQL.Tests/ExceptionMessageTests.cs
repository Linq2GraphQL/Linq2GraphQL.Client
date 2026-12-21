using System.Net;
using System.Runtime.Serialization;
using System.Text;
using System.Text.Json;
using Linq2GraphQL.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Shouldly;

namespace Linq2GraphQL.Tests;

/// <summary>What the exceptions for failed requests say: enough to act on without a debugger.</summary>
public class ExceptionMessageTests
{
    private const string Query = "query Customers($first: Int) { customers(first: $first) { name } }";

    [Fact]
    public void ExecutionException_OneError_HasOperationPathAndCode()
    {
        var errors = Parse("""
            [{"message":"Not allowed","path":["customers",0,"orders"],"extensions":{"code":"AUTH_NOT_AUTHORIZED"}}]
            """);

        var exception = new GraphQueryExecutionException(errors, Query, null);

        exception.Message.ShouldBe(
            "Operation 'Customers' failed: Not allowed (path: customers[0].orders, code: AUTH_NOT_AUTHORIZED)");
        exception.OperationName.ShouldBe("Customers");
        exception.ErrorCode.ShouldBe(GraphErrorCode.Authorization);
    }

    [Fact]
    public void ExecutionException_ErrorWithoutPath_HasLocation()
    {
        var errors = Parse("""[{"message":"Unknown field","locations":[{"line":1,"column":9}]}]""");

        var exception = new GraphQueryExecutionException(errors, "{ nope }", null);

        exception.Message.ShouldBe("The GraphQL operation failed: Unknown field (line 1, column 9)");
        exception.OperationName.ShouldBeNull();
        exception.ErrorCode.ShouldBe(GraphErrorCode.Unknown);
    }

    [Fact]
    public void ExecutionException_ManyErrors_ListsTheFirstFive()
    {
        var errors = Enumerable.Range(1, 7)
            .Select(i => new GraphQueryError { Message = $"error {i}" })
            .ToList();

        var exception = new GraphQueryExecutionException(errors, Query, null);

        var lines = exception.Message.Split('\n');
        lines[0].ShouldBe("Operation 'Customers' failed with 7 errors:");
        lines[1].ShouldBe("1. error 1");
        lines[5].ShouldBe("5. error 5");
        lines[6].ShouldBe("...and 2 more: see Errors.");
    }

    [Fact]
    public void ExecutionException_ErrorCode_IsTheFirstRecognizedCode()
    {
        var errors = Parse("""
            [{"message":"a","extensions":{"code":"SOMETHING_ELSE"}},{"message":"b","extensions":{"code":"UNAUTHENTICATED"}}]
            """);

        new GraphQueryExecutionException(errors, Query, null).ErrorCode.ShouldBe(GraphErrorCode.Authentication);
    }

    [Fact]
    public void ExecutionException_NoErrors_SaysSo()
    {
        var exception = new GraphQueryExecutionException(new List<GraphQueryError>(), Query, null);

        exception.Message.ShouldBe("Operation 'Customers' failed, but the server sent no error details.");
    }

    [Fact]
    public void GraphQueryError_ToString_DescribesTheError()
    {
        var error = Parse("""[{"message":" boom ","path":["a","b"],"extensions":{"code":"X"}}]""")[0];

        error.ToString().ShouldBe("boom (path: a.b, code: X)");
    }

    [Theory]
    [InlineData("query Customers { a }", "Customers")]
    [InlineData("  # comment\n mutation SetName($n: String) { a }", "SetName")]
    [InlineData("subscription OnChange{ a }", "OnChange")]
    [InlineData("query { a }", null)]
    [InlineData("{ a }", null)]
    [InlineData("queryX { a }", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void OperationName_IsReadFromTheQueryText(string? text, string? expected)
    {
        OperationNameRules.FromText(text).ShouldBe(expected);
    }

    [Fact]
    public async Task EnsureNoErrors_KeepsTheQuery()
    {
        var executor = CreateExecutor(HttpStatusCode.OK, """{"errors":[{"message":"boom"}],"data":null}""");
        var request = new GraphQLRequest { Query = Query };

        var result = await executor.ExecuteRawAsync("customers", request);
        var exception = Should.Throw<GraphQueryExecutionException>(() => result.EnsureNoErrors());

        exception.GraphQLQuery.ShouldBe(Query);
        exception.Message.ShouldBe("Operation 'Customers' failed: boom");
    }

    [Fact]
    public async Task RequestException_HasStatusBodyAndAddress()
    {
        var executor = CreateExecutor(HttpStatusCode.Unauthorized, "Token expired", "text/plain");

        var exception = await Should.ThrowAsync<GraphQueryRequestException>(() =>
            executor.ExecuteRawAsync("customers", new GraphQLRequest { Query = Query }));

        exception.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        exception.ResponseBody.ShouldBe("Token expired");
        exception.RequestUri.ShouldBe(new Uri("https://localhost/graphql/"));
        exception.GraphQLQuery.ShouldBe(Query);
        exception.Message.ShouldBe("The GraphQL server at https://localhost/graphql/ answered 401 Unauthorized. "
                                   + "Check the credentials the HttpClient sends (see GraphClientOptions and the "
                                   + "request hooks). Body: Token expired");
    }

    [Fact]
    public async Task RequestException_HtmlPage_GivesItsTitleNotTheMarkup()
    {
        const string page = "<!DOCTYPE html><html><head><title>502 Bad\n  Gateway &amp; co</title></head>"
                            + "<body><h1>nginx</h1></body></html>";
        var executor = CreateExecutor(HttpStatusCode.BadGateway, page, "text/html");

        var exception = await Should.ThrowAsync<GraphQueryRequestException>(() =>
            executor.ExecuteRawAsync("customers", new GraphQLRequest { Query = Query }));

        exception.Message.ShouldContain("answered 502 BadGateway with an HTML page, not a GraphQL response");
        exception.Message.ShouldContain("Page title: '502 Bad Gateway & co'.");
        exception.Message.ShouldNotContain("<body>");
        exception.ResponseBody.ShouldBe(page);
    }

    [Fact]
    public async Task RequestException_EmptyBody_SaysSo()
    {
        var executor = CreateExecutor(HttpStatusCode.ServiceUnavailable, "");

        var exception = await Should.ThrowAsync<GraphQueryRequestException>(() =>
            executor.ExecuteRawAsync("customers", new GraphQLRequest { Query = Query }));

        exception.Message.ShouldBe(
            "The GraphQL server at https://localhost/graphql/ answered 503 ServiceUnavailable with an empty body.");
    }

    [Fact]
    public async Task UnknownEnumValue_NamesTheValueThePathAndTheFix()
    {
        var executor = CreateExecutor(HttpStatusCode.OK,
            """{"data":{"customers":{"name":"n","status":"ARCHIVED"}}}""");

        var exception = await Should.ThrowAsync<JsonException>(() =>
            executor.ExecuteRawAsync("customers", new GraphQLRequest { Query = Query }));

        exception.Path.ShouldBe("$.data.customers.status");
        exception.Message.ShouldBe("Could not read the response at $.data.customers.status as Customer: "
                                   + "'ARCHIVED' is not a value of enum Status (it has ACTIVE, BLOCKED). If the "
                                   + "server's schema has changed, regenerate the client.");
    }

    [Fact]
    public async Task MismatchedValue_NamesThePathAndTheType()
    {
        var executor = CreateExecutor(HttpStatusCode.OK, """{"data":{"customers":{"name":{"first":"n"}}}}""");

        var exception = await Should.ThrowAsync<JsonException>(() =>
            executor.ExecuteRawAsync("customers", new GraphQLRequest { Query = Query }));

        exception.Path.ShouldBe("$.data.customers.name");
        exception.Message.ShouldStartWith("Could not read the response at $.data.customers.name as Customer: ");
        exception.Message.ShouldNotContain("LineNumber");
    }

    [Fact]
    public void Client_WithoutBaseAddress_SaysWhatToSet()
    {
        var exception = Should.Throw<ArgumentException>(() => new GraphClient(new HttpClient(),
            Options.Create(new GraphClientOptions()), new ServiceCollection().BuildServiceProvider()));

        exception.ParamName.ShouldBe("httpClient");
        exception.Message.ShouldStartWith("The HttpClient has no BaseAddress.");
    }

    [Fact]
    public void Client_WithUnsupportedScheme_SaysWhatIsExpected()
    {
        var exception = Should.Throw<ArgumentException>(() => new GraphClient(
            new HttpClient { BaseAddress = new Uri("ftp://example.com/graphql/") },
            Options.Create(new GraphClientOptions()), new ServiceCollection().BuildServiceProvider()));

        exception.Message.ShouldContain("uses the scheme 'ftp'");
    }

    private static List<GraphQueryError> Parse(string json)
    {
        return JsonSerializer.Deserialize<List<GraphQueryError>>(json)!;
    }

    private static QueryExecutor<Customer> CreateExecutor(HttpStatusCode status, string body,
        string mediaType = "application/json")
    {
        var client = new GraphClient(new HttpClient(new StaticHandler(status, body, mediaType))
            {
                BaseAddress = new Uri("https://localhost/graphql/")
            }, Options.Create(new GraphClientOptions()),
            new ServiceCollection().BuildServiceProvider());
        return new QueryExecutor<Customer>(client);
    }

    private sealed class Customer
    {
        public string name { get; set; } = null!;

        public Status? status { get; set; }
    }

    [System.Text.Json.Serialization.JsonConverter(typeof(JsonStringEnumMemberConverter))]
    private enum Status
    {
        [EnumMember(Value = "ACTIVE")] Active,
        [EnumMember(Value = "BLOCKED")] Blocked
    }

    private sealed class StaticHandler(HttpStatusCode statusCode, string body, string mediaType) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            return Task.FromResult(new HttpResponseMessage(statusCode)
            {
                Content = new StringContent(body, Encoding.UTF8, mediaType), RequestMessage = request
            });
        }
    }
}
