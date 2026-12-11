using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Linq2GraphQL.Client;
using Linq2GraphQL.TestClient;
using Microsoft.Extensions.Options;

namespace Linq2GraphQL.Benchmarks;

/// <summary>
/// A client whose every request gets the same canned response, so the benchmarks measure the client and not a
/// server or the network.
/// </summary>
public static class Fixture
{
    public static SampleClient CreateClient(string responseBody = "{}")
    {
        var httpClient = new HttpClient(new CannedHandler(responseBody))
        {
            BaseAddress = new Uri("http://localhost/graphql/")
        };
        return new SampleClient(httpClient, Options.Create(new GraphClientOptions()), null);
    }

    /// <summary>
    /// The response to <see cref="QueryShapes.CustomersWithOrderLines"/>: customers with 3 orders of 2 lines each.
    /// Written by hand, not serialized from the generated types, so building it does not warm up the metadata that
    /// the cold start benchmarks measure.
    /// </summary>
    public static string CustomersResponse(int customers)
    {
        using var buffer = new MemoryStream();
        using (var json = new Utf8JsonWriter(buffer))
        {
            json.WriteStartObject();
            json.WriteStartObject("data");
            json.WriteStartArray("customers");
            for (var c = 0; c < customers; c++)
            {
                json.WriteStartObject();
                json.WriteString("customerId", Guid.Empty);
                json.WriteString("customerName", $"Customer {c}");
                json.WriteString("status", "ACTIVE");
                json.WriteString("created", "2026-01-02T03:04:05+00:00");
                json.WriteStartArray("orders");
                for (var o = 0; o < 3; o++)
                {
                    json.WriteStartObject();
                    json.WriteString("orderId", Guid.Empty);
                    json.WriteString("orderDate", "2026-01-02T03:04:05+00:00");
                    json.WriteString("orderDateTime", "2026-01-02T03:04:05+00:00");
                    json.WriteString("orderDay", "2026-01-02");
                    json.WriteString("entryTime", "03:04:05");
                    json.WriteString("grade", "A");
                    json.WriteStartArray("lines");
                    for (var l = 0; l < 2; l++)
                    {
                        json.WriteStartObject();
                        json.WriteNumber("lineNumber", l);
                        json.WriteNumber("price", 12.5m);
                        json.WriteNumber("quantity", 2.0);
                        json.WriteEndObject();
                    }

                    json.WriteEndArray();
                    json.WriteEndObject();
                }

                json.WriteEndArray();
                json.WriteEndObject();
            }

            json.WriteEndArray();
            json.WriteEndObject();
            json.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private sealed class CannedHandler(string body) : HttpMessageHandler
    {
        private readonly byte[] bytes = Encoding.UTF8.GetBytes(body);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var content = new ByteArrayContent(bytes);
            content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }
    }
}
