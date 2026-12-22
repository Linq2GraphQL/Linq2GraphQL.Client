using System.Collections;
using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using System.Text;
using Linq2GraphQL.Client.Visitors;

namespace Linq2GraphQL.Client;

public static class Utilities
{
    private const int MaxArgumentDepth = 8;

    /// <summary>The length of an alias suffix: an underscore and 16 hex digits.</summary>
    private const int ArgumentsIdLength = 17;

    /// <summary>
    ///     The alias suffix of a field selected once with arguments. It does not depend on the argument values,
    ///     so neither does the query text.
    /// </summary>
    internal const string StableArgumentsSuffix = "_args";

    /// <summary>Separates one argument from the next so that adjacent values cannot run together.</summary>
    private const char Separator = (char)31;

    /// <summary>
    ///     The GraphQL document for one operation: its keyword, the declarations of <paramref name="arguments"/>
    ///     and <paramref name="selections"/>, the root fields as rendered by <see cref="QueryNode"/>.
    /// </summary>
    internal static string GetOperationText(OperationType operationType, string operationName,
        IReadOnlyList<ArgumentValue> arguments, string selections)
    {
        return GetOperationText(operationType, operationName,
            arguments.Select(argument => (argument.VariableName, argument.GraphType)).ToList(), selections);
    }

    /// <param name="operationType">Gives the operation keyword.</param>
    /// <param name="operationName">The operation's name, or null for an anonymous operation.</param>
    /// <param name="variables">The declared variables: their names as the selections use them, and their GraphQL types.</param>
    /// <param name="selections">The root fields, already rendered.</param>
    internal static string GetOperationText(OperationType operationType, string operationName,
        IReadOnlyList<(string Name, string GraphType)> variables, string selections)
    {
        var keyword = operationType.ToString().ToLower();
        if (operationName != null)
        {
            keyword += " " + operationName;
        }

        return keyword + GetVariableDeclarations(variables) + "{ " + Environment.NewLine +
               selections + Environment.NewLine + "}";
    }

    private static string GetVariableDeclarations(IReadOnlyList<(string Name, string GraphType)> variables)
    {
        if (variables.Count == 0)
        {
            return "";
        }

        var text = new StringBuilder(variables.Count * 32);
        foreach (var (name, graphType) in variables)
        {
            text.Append('$').Append(name).Append(": ").Append(graphType).Append(' ');
        }

        return $"({text})";
    }

    /// <summary>
    ///     Identifies a set of field arguments so that the same field requested with different arguments becomes
    ///     several aliased selections; a field requested once gets <see cref="StableArgumentsSuffix"/> instead.
    ///     The result is derived from the argument values only, because the alias has to be recomputed from the
    ///     same values when the response is read back.
    /// </summary>
    /// <returns>An alias suffix, or null when there are no arguments to distinguish.</returns>
    public static string GetArgumentsId(IEnumerable<object> objects)
    {
        if (objects == null)
        {
            return null;
        }

        var values = objects.Where(o => o != null).ToList();
        if (values.Count == 0)
        {
            return null;
        }

        var builder = new StringBuilder();
        foreach (var value in values)
        {
            AppendValue(builder, value, 0);
            builder.Append(Separator);
        }

        return "_" + Hash(builder).ToString("x16");
    }

    /// <summary>
    ///     True when <paramref name="key"/> is the response key of <paramref name="fieldName"/>: the name itself, or
    ///     the name with the alias suffix <see cref="GetArgumentsId"/> or <see cref="StableArgumentsSuffix"/> gives it.
    /// </summary>
    internal static bool IsResponseKeyOf(string key, string fieldName)
    {
        if (!key.StartsWith(fieldName, StringComparison.Ordinal))
        {
            return false;
        }

        var suffix = key.AsSpan(fieldName.Length);
        return suffix.IsEmpty || suffix.SequenceEqual(StableArgumentsSuffix.AsSpan()) ||
               (suffix.Length == ArgumentsIdLength && suffix[0] == '_' &&
                ulong.TryParse(suffix[1..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out _));
    }

    public static void ParseExpression(Expression body, QueryNode parent)
    {
        QueryExpressionVisitor.Parse(body, parent);
    }

    /// <summary>
    ///     Writes a value in a form that is identical for equal values and stable between processes, which
    ///     <see cref="object.GetHashCode" /> is not for reference types.
    /// </summary>
    private static void AppendValue(StringBuilder builder, object value, int depth)
    {
        switch (value)
        {
            case null:
                builder.Append("null");
                return;

            case string text:
                builder.Append('"').Append(text).Append('"');
                return;

            case bool flag:
                builder.Append(flag ? "true" : "false");
                return;

            case Enum enumValue:
                builder.Append(enumValue.GetType().FullName).Append('.').Append(enumValue.ToString("D"));
                return;

            case DateTime dateTime:
                builder.Append(dateTime.ToString("O", CultureInfo.InvariantCulture));
                return;

            case DateTimeOffset dateTimeOffset:
                builder.Append(dateTimeOffset.ToString("O", CultureInfo.InvariantCulture));
                return;

            case TimeSpan timeSpan:
                builder.Append(timeSpan.ToString("c", CultureInfo.InvariantCulture));
                return;

            case CustomScalar scalar:
                AppendValue(builder, scalar.Value, depth + 1);
                return;

            case IFormattable formattable:
                // Numbers, Guid, DateOnly, TimeOnly.
                builder.Append(formattable.ToString(null, CultureInfo.InvariantCulture));
                return;

            case IEnumerable items:
                AppendItems(builder, items, depth);
                return;

            default:
                AppendProperties(builder, value, depth);
                return;
        }
    }

    private static void AppendItems(StringBuilder builder, IEnumerable items, int depth)
    {
        if (depth >= MaxArgumentDepth)
        {
            builder.Append("[...]");
            return;
        }

        builder.Append('[');
        foreach (var item in items)
        {
            AppendValue(builder, item, depth + 1);
            builder.Append(',');
        }

        builder.Append(']');
    }

    /// <summary>Input objects are compared by their contents, in a fixed property order.</summary>
    private static void AppendProperties(StringBuilder builder, object value, int depth)
    {
        var type = value.GetType();
        builder.Append(type.FullName);

        if (depth >= MaxArgumentDepth)
        {
            builder.Append("{...}");
            return;
        }

        builder.Append('{');

        var properties = type
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(e => e.CanRead && e.GetIndexParameters().Length == 0)
            .OrderBy(e => e.Name, StringComparer.Ordinal);

        foreach (var property in properties)
        {
            builder.Append(property.Name).Append('=');

            object propertyValue;
            try
            {
                propertyValue = property.GetValue(value);
            }
            catch (Exception)
            {
                // A property that throws cannot contribute to the identity of the arguments.
                builder.Append("<unreadable>;");
                continue;
            }

            AppendValue(builder, propertyValue, depth + 1);
            builder.Append(';');
        }

        builder.Append('}');
    }

    /// <summary>FNV-1a, for a 64 bit value that is the same in every process.</summary>
    private static ulong Hash(StringBuilder builder)
    {
        const ulong offsetBasis = 14695981039346656037;
        const ulong prime = 1099511628211;

        var hash = offsetBasis;

        foreach (var chunk in builder.GetChunks())
        {
            foreach (var character in chunk.Span)
            {
                hash = (hash ^ (byte)character) * prime;
                hash = (hash ^ (byte)(character >> 8)) * prime;
            }
        }

        return hash;
    }
}
