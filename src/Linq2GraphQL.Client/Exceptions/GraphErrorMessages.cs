using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Linq2GraphQL.Client;

/// <summary>The texts of the exceptions the client throws for failed requests, built in one place.</summary>
internal static partial class GraphErrorMessages
{
    /// <summary>How many errors a <see cref="GraphQueryExecutionException" /> message lists.</summary>
    private const int MaxListedErrors = 5;

    private const int MaxErrorMessageLength = 1000;

    /// <summary>How much of a response body an exception message shows.</summary>
    private const int MaxBodyExcerptLength = 2048;

    /// <summary>How much of a response body <see cref="GraphQueryRequestException.ResponseBody" /> keeps.</summary>
    internal const int MaxResponseBodyLength = 64 * 1024;

    internal static string ForErrors(IReadOnlyList<GraphQueryError> errors, string operationName)
    {
        var subject = operationName == null ? "The GraphQL operation" : $"Operation '{operationName}'";
        var listed = errors.Where(error => error != null).ToList();

        switch (listed.Count)
        {
            case 0:
                return $"{subject} failed, but the server sent no error details.";
            case 1:
                return $"{subject} failed: {Describe(listed[0])}";
        }

        var builder = new StringBuilder($"{subject} failed with {listed.Count} errors:");
        for (var i = 0; i < Math.Min(listed.Count, MaxListedErrors); i++)
        {
            builder.Append('\n').Append(i + 1).Append(". ").Append(Describe(listed[i]));
        }

        if (listed.Count > MaxListedErrors)
        {
            builder.Append($"\n...and {listed.Count - MaxListedErrors} more: see Errors.");
        }

        return builder.ToString();
    }

    /// <summary><c>message (path: customers[0].orders, code: AUTH_NOT_AUTHORIZED)</c></summary>
    internal static string Describe(GraphQueryError error)
    {
        var message = string.IsNullOrWhiteSpace(error.Message) ? "(no message)" : Truncate(error.Message.Trim(),
            MaxErrorMessageLength);

        var details = new List<string>();
        var path = FormatPath(error.Path);
        if (path != null)
        {
            details.Add("path: " + path);
        }
        else if (error.Locations is { Length: > 0 } locations)
        {
            details.Add($"line {locations[0].Line}, column {locations[0].Column}");
        }

        if (error.Extensions?.TryGetValue("code", out var code) == true && code?.ToString() is { Length: > 0 } text)
        {
            details.Add("code: " + text);
        }

        return details.Count == 0 ? message : $"{message} ({string.Join(", ", details)})";
    }

    /// <summary><c>["customers", 0, "orders"]</c> as <c>customers[0].orders</c>; null for no path.</summary>
    internal static string FormatPath(IReadOnlyList<object> path)
    {
        if (path is not { Count: > 0 })
        {
            return null;
        }

        var builder = new StringBuilder();
        foreach (var segment in path)
        {
            switch (segment)
            {
                case JsonElement { ValueKind: JsonValueKind.Number } number:
                    builder.Append('[').Append(number.GetRawText()).Append(']');
                    break;
                case int or long or short or byte or uint or ulong:
                    builder.Append('[').Append(segment).Append(']');
                    break;
                default:
                    if (builder.Length > 0)
                    {
                        builder.Append('.');
                    }

                    builder.Append(segment);
                    break;
            }
        }

        return builder.ToString();
    }

    /// <summary>
    ///     The exception for a response that is not a GraphQL response: an HTTP error without a GraphQL body or,
    ///     with <paramref name="statusCode" /> a success, a body with neither <c>data</c> nor <c>errors</c>.
    /// </summary>
    internal static GraphQueryRequestException ForResponse(HttpStatusCode statusCode, ReadOnlySpan<byte> body,
        string contentType, Uri requestUri, GraphQLRequest request)
    {
        var text = body.IsEmpty ? "" : Encoding.UTF8.GetString(body);
        var message = ForResponse(statusCode, text, contentType, requestUri);
        return new GraphQueryRequestException(message, request?.Query, request?.Variables, statusCode,
            Truncate(text, MaxResponseBodyLength), requestUri);
    }

    internal static string ForResponse(HttpStatusCode statusCode, string body, string contentType, Uri requestUri)
    {
        var server = requestUri == null ? "The GraphQL server" : $"The GraphQL server at {Address(requestUri)}";
        var status = $"{(int)statusCode} {statusCode}";
        var success = (int)statusCode is >= 200 and <= 299;

        var builder = new StringBuilder(server).Append(" answered ").Append(status);
        string excerpt = null;
        if (string.IsNullOrWhiteSpace(body))
        {
            builder.Append(success
                ? " with an empty body: it is not a GraphQL response."
                : " with an empty body.");
        }
        else if (IsHtml(body, contentType))
        {
            builder.Append(" with an HTML page, not a GraphQL response: the address may be wrong, or a proxy or "
                           + "gateway answered in place of the server.");
            if (HtmlTitle(body) is { } title)
            {
                excerpt = $"Page title: '{title}'.";
            }
        }
        else
        {
            builder.Append(success
                ? ", but the body is not a GraphQL response: it has neither data nor errors."
                : ".");
            excerpt = "Body: " + Truncate(body.Trim(), MaxBodyExcerptLength);
        }

        if (Hint(statusCode) is { } hint)
        {
            builder.Append(' ').Append(hint);
        }

        if (excerpt != null)
        {
            builder.Append(' ').Append(excerpt);
        }

        return builder.ToString();
    }

    private static string Hint(HttpStatusCode statusCode)
    {
        return statusCode switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
                "Check the credentials the HttpClient sends (see GraphClientOptions and the request hooks).",
            HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed =>
                "Check that the HttpClient's BaseAddress is the GraphQL endpoint.",
            HttpStatusCode.TooManyRequests => "The server is rate limiting requests: retry later.",
            HttpStatusCode.RequestEntityTooLarge => "The request is larger than the server accepts.",
            _ => null
        };
    }

    /// <summary>The address without its query string, which holds the query and variables of a GET request.</summary>
    private static string Address(Uri uri)
    {
        return uri.IsAbsoluteUri ? uri.GetLeftPart(UriPartial.Path) : uri.OriginalString.Split('?')[0];
    }

    private static bool IsHtml(string body, string contentType)
    {
        if (contentType != null && contentType.Contains("html", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var start = body.AsSpan().TrimStart();
        return start.StartsWith("<!DOCTYPE html", StringComparison.OrdinalIgnoreCase) ||
               start.StartsWith("<html", StringComparison.OrdinalIgnoreCase);
    }

    private static string HtmlTitle(string body)
    {
        var match = TitlePattern().Match(body);
        if (!match.Success)
        {
            return null;
        }

        var title = WebUtility.HtmlDecode(WhiteSpace().Replace(match.Groups[1].Value, " ").Trim());
        return title.Length == 0 ? null : Truncate(title, 200);
    }

    /// <summary>A type's name as C# writes it: <c>List&lt;Customer&gt;</c>, not <c>List`1</c>.</summary>
    internal static string TypeName(Type type)
    {
        if (Nullable.GetUnderlyingType(type) is { } underlying)
        {
            return TypeName(underlying) + "?";
        }

        if (type.IsArray)
        {
            return TypeName(type.GetElementType()) + "[]";
        }

        if (!type.IsGenericType)
        {
            return type.Name;
        }

        var name = type.Name;
        var tick = name.IndexOf('`');
        return (tick < 0 ? name : name[..tick]) + "<" +
               string.Join(", ", type.GetGenericArguments().Select(TypeName)) + ">";
    }

    internal static string Truncate(string value, int maxLength)
    {
        return value.Length <= maxLength ? value : value[..maxLength] + "...(truncated)";
    }

    [GeneratedRegex(@"<title[^>]*>(.*?)</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex TitlePattern();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhiteSpace();
}
