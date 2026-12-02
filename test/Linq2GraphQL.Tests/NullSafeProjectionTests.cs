using Linq2GraphQL.TestClient;
using Shouldly;

namespace Linq2GraphQL.Tests;

public class NullSafeProjectionTests : IClassFixture<SampleClientFixture>
{
    private readonly SampleClient sampleClient;

    public NullSafeProjectionTests(SampleClientFixture fixture)
    {
        sampleClient = fixture.sampleClient;
    }

    [Fact]
    public void NullListInProjection_GivesNull()
    {
        var result = sampleClient.Query.Customers()
            .Select(cs => cs.Select(c => new { c.CustomerName, OrderIds = c.Orders.Select(o => o.OrderId).ToList() }))
            .ConvertResult([new Customer { CustomerName = "A", Orders = null }])
            .Single();

        result.CustomerName.ShouldBe("A");
        result.OrderIds.ShouldBeNull();
    }

    [Fact]
    public void NullObjectInProjection_GivesDefaultOfEachMember()
    {
        var result = sampleClient.Query.Customers()
            .Select(cs => cs.Select(c => new { c.Address.Street, c.Address.CreatedDate }))
            .ConvertResult([new Customer { Address = null }])
            .Single();

        result.Street.ShouldBeNull();
        result.CreatedDate.ShouldBe(default);
    }

    [Fact]
    public void NullElementAndNullStringInProjection_GiveNull()
    {
        var result = sampleClient.Query.Customers()
            .Select(cs => cs.Select(c => c.CustomerName.ToUpper()).ToList())
            .ConvertResult([null, new Customer { CustomerName = null }, new Customer { CustomerName = "b" }]);

        result[0].ShouldBeNull();
        result[1].ShouldBeNull();
        result[2].ShouldBe("B");
    }

    [Fact]
    public void NullObjectBeforeMethodField_GivesNull()
    {
        var result = sampleClient.Query.Customers()
            .Select(cs => cs.Select(c => c.Address.Name + c.RelatedCustomer(1).CustomerName))
            .ConvertResult([null]);

        result.ShouldBe([""]);
    }

    [Fact]
    public async Task NullSafeProjection_RequestsOnlyTheFieldsItReads()
    {
        var request = await sampleClient.Query.Customers()
            .Select(cs => cs.Select(c => new { c.CustomerName, OrderIds = c.Orders.Select(o => o.OrderId).ToList() }))
            .GetRequestAsync();

        request.Query.ShouldNotContain("customerId");
        request.Query.ShouldContain("orderId");
        request.Query.ShouldNotContain("orderDate");
    }
}
