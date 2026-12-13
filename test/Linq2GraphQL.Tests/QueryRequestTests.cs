using Linq2GraphQL.TestClient;
using Shouldly;

namespace Linq2GraphQL.Tests;

public class QueryRequestTests : IClassFixture<SampleClientFixture>
{
    private readonly SampleClient sampleClient;

    public QueryRequestTests(SampleClientFixture fixture)
    {
        sampleClient = fixture.sampleClient;
    }

    [Fact]
    public async Task ArgumentsAtTheSameDepthUnderDifferentParents_GetTheirOwnVariables()
    {
        var query = sampleClient.Query.Customers()
            .Select(cs => cs.Select(c => new
            {
                Nested = c.RelatedCustomer(1).RelatedCustomer(2),
                FromList = c.RelatedCustomers(3).Select(e => e.RelatedCustomer(4))
            }));

        var request = await query.GetRequestAsync();

        request.Variables.Values.Cast<int>().Order().ShouldBe([1, 2, 3, 4]);
        foreach (var name in request.Variables.Keys)
        {
            request.Query.ShouldContain("$" + name + ":");
        }

        await query.ExecuteAsync();
    }

    [Fact]
    public async Task GetRequest_LeavesTheSafeModeSetupToTheRequestThatIsSent()
    {
        var query = sampleClient.Query.Customers().Select(cs => cs.Select(c => c.CustomerName));

        var preview = query.GetRequest();
        var sent = await query.GetRequestAsync();

        query.Schema.ShouldNotBeNull();
        sent.Query.ShouldBe(preview.Query);
        query.GetRequest().Query.ShouldBe(sent.Query);
    }
}
