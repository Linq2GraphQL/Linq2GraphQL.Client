namespace Linq2GraphQL.Client;

/// <summary>How the client names the operations it sends (see <see cref="GraphClientOptions.OperationNames" />).</summary>
public enum OperationNaming
{
    /// <summary>
    ///     Each operation is named after its root field in PascalCase: a query of <c>orders</c> is sent as
    ///     <c>query Orders(...)</c>, a merged batch as <c>Batch</c> followed by its root fields. The default.
    /// </summary>
    RootField = 0,

    /// <summary>Operations are sent without a name, as before operation names were added.</summary>
    None
}

/// <summary>What <see cref="GraphClientOptions.OperationNameProvider" /> gets to name an operation by.</summary>
public sealed class OperationNameContext
{
    internal OperationNameContext(OperationType operationType, IReadOnlyList<string> rootFields, bool isBatch)
    {
        OperationType = operationType;
        RootFields = rootFields;
        IsBatch = isBatch;
    }

    /// <summary>Query, mutation or subscription.</summary>
    public OperationType OperationType { get; }

    /// <summary>The GraphQL names of the operation's root fields, in the order they are requested.</summary>
    public IReadOnlyList<string> RootFields { get; }

    /// <summary>The operation is several queries merged into one request by a batch.</summary>
    public bool IsBatch { get; }
}

internal static class OperationNameRules
{
    /// <summary>The longest name <see cref="OperationNaming.RootField" /> gives a merged batch.</summary>
    internal const int MaxBatchNameLength = 64;

    internal const string IntrospectionQuery = "IntrospectionQuery";

    /// <summary>The name <see cref="OperationNaming.RootField" /> gives an operation with these root fields.</summary>
    internal static string FromRootFields(IReadOnlyList<string> rootFields, bool isBatch)
    {
        var name = string.Concat(rootFields.Select(PascalCase));
        if (!isBatch)
        {
            return name;
        }

        name = "Batch" + name;
        return name.Length <= MaxBatchNameLength ? name : name[..MaxBatchNameLength];
    }

    /// <summary>Throws unless <paramref name="name" /> is a GraphQL name: <c>[_A-Za-z][_0-9A-Za-z]*</c>.</summary>
    internal static string Validate(string name, string parameterName)
    {
        if (!IsValid(name))
        {
            throw new ArgumentException(
                $"'{name}' is not a valid GraphQL operation name. A name starts with a letter or an underscore, "
                + "followed by letters, digits and underscores.", parameterName);
        }

        return name;
    }

    private static bool IsValid(string name)
    {
        if (string.IsNullOrEmpty(name) || char.IsAsciiDigit(name[0]))
        {
            return false;
        }

        foreach (var character in name)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character != '_')
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    ///     Whether GraphQL text holds only queries: its first definition is a query (<c>query</c> or a shorthand
    ///     <c>{</c>) and no <c>mutation</c> or <c>subscription</c> keyword appears in it. Conservative: text it is
    ///     unsure of counts as not a plain query.
    /// </summary>
    internal static bool IsPlainQuery(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        var span = SkipIgnored(text.AsSpan());
        var startsAsQuery = span.StartsWith("{") ||
                            (span.StartsWith("query") && (span.Length == 5 || !IsNameCharacter(span[5])));
        return startsAsQuery && !ContainsKeyword(text, "mutation") && !ContainsKeyword(text, "subscription");
    }

    /// <summary>
    ///     The name of the first operation in GraphQL text (<c>query Customers(...)</c> gives <c>Customers</c>), or null
    ///     when it is anonymous or the text does not start with an operation. For messages only: it does not parse.
    /// </summary>
    internal static string FromText(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        var span = SkipIgnored(text.AsSpan());
        foreach (var keyword in (ReadOnlySpan<string>)["query", "mutation", "subscription"])
        {
            if (!span.StartsWith(keyword) || (span.Length > keyword.Length && IsNameCharacter(span[keyword.Length])))
            {
                continue;
            }

            span = SkipIgnored(span[keyword.Length..]);
            var length = 0;
            while (length < span.Length && IsNameCharacter(span[length]))
            {
                length++;
            }

            return length == 0 ? null : span[..length].ToString();
        }

        return null;
    }

    /// <summary>Skips white space and <c>#</c> comments.</summary>
    private static ReadOnlySpan<char> SkipIgnored(ReadOnlySpan<char> span)
    {
        while (true)
        {
            span = span.TrimStart();
            if (span.Length > 0 && span[0] == '#')
            {
                var lineEnd = span.IndexOfAny('\n', '\r');
                span = lineEnd < 0 ? ReadOnlySpan<char>.Empty : span[lineEnd..];
                continue;
            }

            return span;
        }
    }

    private static bool ContainsKeyword(string text, string keyword)
    {
        var index = 0;
        while ((index = text.IndexOf(keyword, index, StringComparison.Ordinal)) >= 0)
        {
            var before = index == 0 || !IsNameCharacter(text[index - 1]);
            var end = index + keyword.Length;
            var after = end == text.Length || !IsNameCharacter(text[end]);
            if (before && after)
            {
                return true;
            }

            index = end;
        }

        return false;
    }

    private static bool IsNameCharacter(char character)
    {
        return char.IsAsciiLetterOrDigit(character) || character == '_';
    }

    private static string PascalCase(string fieldName)
    {
        return fieldName.Length == 0 || !char.IsAsciiLetterLower(fieldName[0])
            ? fieldName
            : char.ToUpperInvariant(fieldName[0]) + fieldName[1..];
    }
}
