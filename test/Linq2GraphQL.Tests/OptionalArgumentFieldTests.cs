using Shouldly;
using Linq2GraphQL.TestClient;

namespace Linq2GraphQL.Tests;

/// <summary>
/// Order.lines has only optional arguments (filtering adds "where"). It must stay selectable as a property, as it
/// was before the argument existed, and also be callable as a method with arguments.
/// </summary>
public class OptionalArgumentFieldTests : IClassFixture<SampleClientFixture>
{
    private readonly SampleClient sampleClient;

    public OptionalArgumentFieldTests(SampleClientFixture fixture)
    {
        sampleClient = fixture.sampleClient;
    }

    private static OrderLineFilterInput LineNumberAbove(int value) =>
        new() { LineNumber = new IntOperationFilterInput { Gt = value } };

    [Fact]
    public async Task Property_IsSelectedWithoutArguments()
    {
        var query = sampleClient.Query.Orders()
            .Include(e => e.Nodes.Select(o => o.Lines))
            .Select(e => e.Nodes);

        var request = await query.GetRequestAsync();
        var result = await query.ExecuteAsync();

        request.Query.ShouldContain("lines");
        request.Query.ShouldNotContain("lines_");
        result.ShouldAllBe(o => o.Lines != null && o.Lines.Count > 0);
    }

    [Fact]
    public async Task Method_WithArguments_IsAliasedAndFiltered()
    {
        var where = LineNumberAbove(1);
        var query = sampleClient.Query.Orders()
            .Include(e => e.Nodes.Select(o => o.Lines(where)))
            .Select(e => e.Nodes);

        var request = await query.GetRequestAsync();
        var result = await query.ExecuteAsync();

        request.Query.ShouldContain("lines_");
        foreach (var order in result)
        {
            order.Lines(where).ShouldAllBe(l => l.LineNumber > 1);
            // The property falls back to the first argument set's result.
            order.Lines.Select(l => l.LineNumber).ShouldBe(order.Lines(where).Select(l => l.LineNumber));
        }
    }

    [Fact]
    public async Task Method_WithoutArguments_ReadsThePropertysValue()
    {
        var query = sampleClient.Query.Orders()
            .Select(e => e.Nodes.Select(o => o.Lines()));

        var request = await query.GetRequestAsync();
        var result = await query.ExecuteAsync();

        request.Query.ShouldNotContain("lines_");
        result.ShouldAllBe(lines => lines != null && lines.Count > 0);
    }

    [Fact]
    public async Task PropertyAndMethod_InOneProjection()
    {
        var where = LineNumberAbove(2);
        var query = sampleClient.Query.Orders()
            .Select(e => e.Nodes.Select(o => new { All = o.Lines, Filtered = o.Lines(where) }));

        var result = await query.ExecuteAsync();

        var order = result.Single(o => o.All.Count == 3);
        order.Filtered.Select(l => l.LineNumber).ShouldBe(new[] { 3 });
    }

    [Fact]
    public void Property_IsSettable()
    {
        var lines = new List<OrderLine> { new() { LineNumber = 7 } };
        var order = new Order { Lines = lines };

        order.Lines.ShouldBeSameAs(lines);
        order.Lines().ShouldBeSameAs(lines);
    }

    [Fact]
    public void RequiredArgumentProperty_IsSettable()
    {
        var related = new List<Customer>();
        var customer = new Customer { RelatedCustomers = related };

        customer.RelatedCustomers.ShouldBeSameAs(related);
    }
}
