using System.Buffers;
using System.Text.Json;

namespace Linq2GraphQL.Client.Common;

/// <summary>
///     The single parser for the GraphQL response envelope (<c>data</c> / <c>errors</c> /
///     <c>extensions</c>). Reads directly from UTF-8 bytes: only the requested field under
///     "data" is deserialized; sibling root fields are skipped without materializing a typed
///     value. No JsonDocument and no UTF-16 round trip. Every response path (typed queries,
///     raw GraphClient.ExecuteAsync, the public ProcessResponse overloads, subscription
///     payloads and batches) goes through here, so they cannot drift apart.
/// </summary>
internal static class GraphEnvelopeReader
{
    /// <summary>
    ///     Reads the envelope and deserializes only <c>data.{name}</c> as <typeparamref name="T"/>.
    ///     An empty body yields a result with no data and no errors.
    /// </summary>
    internal static GraphResult<T> Read<T>(ReadOnlySpan<byte> utf8, string name, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(name);
        return ReadCore<T>(utf8, name, options, out _);
    }

    /// <summary>
    ///     Reads the envelope and returns the whole <c>data</c> value as a standalone
    ///     <see cref="JsonElement"/> (for queries written as GraphQL text). A JSON <c>null</c>
    ///     data is returned as a <see cref="JsonValueKind.Null"/> element and a missing one as
    ///     <c>default</c>. <paramref name="isEnvelope"/> reports whether the body carried a
    ///     <c>data</c> or <c>errors</c> member, i.e. whether it is a GraphQL response at all.
    /// </summary>
    internal static GraphResult<JsonElement> ReadDocument(ReadOnlySpan<byte> utf8, JsonSerializerOptions options,
        out bool isEnvelope)
    {
        return ReadCore<JsonElement>(utf8, null, options, out isEnvelope);
    }

    /// <summary>
    ///     Reads the body of a non-success response. Servers answer a request they reject (a validation error,
    ///     for example) with an error status and a regular GraphQL body: that body is a result. A null
    ///     <paramref name="name"/> reads the whole <c>data</c> value.
    /// </summary>
    /// <returns>The result, or null when the body is not a GraphQL response.</returns>
    internal static GraphResult<T> TryReadRejected<T>(ReadOnlySpan<byte> utf8, string name,
        JsonSerializerOptions options)
    {
        try
        {
            var result = ReadCore<T>(utf8, name, options, out var isEnvelope);
            return isEnvelope ? result : null;
        }
        catch (JsonException exception) when (exception is not GraphDataReadException)
        {
            return null;
        }
    }

    /// <summary>
    ///     Reads the envelope of a batch response: each root field under <c>data</c> whose name is a key of
    ///     <paramref name="slots"/> is handed to that slot; other fields are skipped.
    /// </summary>
    internal static BatchEnvelope ReadBatch(ReadOnlySpan<byte> utf8, IReadOnlyDictionary<string, IGraphBatchSlot> slots,
        JsonSerializerOptions options)
    {
        var sink = new BatchDataSink(slots);
        var (errors, extensions) = ReadEnvelope(utf8, ref sink, options, out var isEnvelope);
        return new BatchEnvelope(isEnvelope, sink.HasData, errors ?? [], extensions);
    }

    /// <summary>
    ///     Reads only the <c>errors</c> of a response and whether it carried data, skipping the data itself. Used to
    ///     tell a persisted query the server does not know from a result.
    /// </summary>
    /// <returns>The errors (null when there are none), or null errors when the body is not a GraphQL response.</returns>
    internal static (List<GraphQueryError> Errors, bool HasData) TryReadErrors(ReadOnlySpan<byte> utf8,
        JsonSerializerOptions options)
    {
        try
        {
            var sink = new SkipDataSink();
            var (errors, _) = ReadEnvelope(utf8, ref sink, options, out _);
            return (errors, sink.HasData);
        }
        catch (JsonException)
        {
            return (null, false);
        }
    }

    /// <param name="utf8">The response body.</param>
    /// <param name="name">Root field to read, or <c>null</c> to read the whole <c>data</c> value.</param>
    /// <param name="options">Options for deserializing the data.</param>
    /// <param name="isEnvelope">Set when the body carried <c>data</c> or <c>errors</c>.</param>
    private static GraphResult<T> ReadCore<T>(ReadOnlySpan<byte> utf8, string name, JsonSerializerOptions options,
        out bool isEnvelope)
    {
        var sink = new SingleDataSink<T>(name);
        var (errors, extensions) = ReadEnvelope(utf8, ref sink, options, out isEnvelope);
        return new GraphResult<T>
        {
            Data = sink.Data, Errors = errors, Extensions = extensions, ResponseLength = utf8.Length
        };
    }

    private static (List<GraphQueryError> Errors, Dictionary<string, object> Extensions) ReadEnvelope<TSink>(
        ReadOnlySpan<byte> utf8, ref TSink sink, JsonSerializerOptions options, out bool isEnvelope)
        where TSink : struct, IDataSink
    {
        isEnvelope = false;

        if (utf8.Length == 0)
        {
            return (null, null);
        }

        var reader = new Utf8JsonReader(utf8, isFinalBlock: true, state: default);

        if (reader.Read() && reader.TokenType == JsonTokenType.StartObject)
        {
            List<GraphQueryError> errors = null;
            Dictionary<string, object> extensions = null;

            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject)
                {
                    break;
                }

                var propertyName = reader.GetString();
                reader.Read();

                switch (propertyName)
                {
                    case "data":
                        isEnvelope = true;
                        sink.ReadData(ref reader, options);
                        break;
                    case "errors":
                        isEnvelope = true;
                        errors = JsonSerializer.Deserialize<List<GraphQueryError>>(ref reader, options);
                        break;
                    case "extensions":
                        extensions =
                            JsonSerializer.Deserialize<Dictionary<string, object>>(ref reader, options);
                        break;
                    default:
                        reader.Skip();
                        break;
                }
            }

            return (errors, extensions);
        }

        throw new JsonException("GraphQL response envelope must be a JSON object.");
    }

    private static TData ReadData<TData>(ref Utf8JsonReader reader, string name, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            return default;
        }

        if (reader.TokenType != JsonTokenType.StartObject)
        {
            throw new JsonException("The 'data' property must be a JSON object or null.");
        }

        TData result = default;
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject)
            {
                break;
            }

            var fieldName = reader.GetString();
            reader.Read();

            if (fieldName == name)
            {
                if (reader.TokenType == JsonTokenType.Null)
                {
                    result = default;
                }
                else
                {
                    result = DeserializeField<TData>(ref reader, name, options);
                }
            }
            else
            {
                // Multi-root query: never materialize fields we were not asked for.
                reader.Skip();
            }
        }

        return result;
    }

    /// <summary>
    ///     Deserializes the value of the root field <paramref name="name" />. A value that does not fit
    ///     <typeparamref name="TData" /> throws a <see cref="JsonException" /> that names the field, the type and
    ///     the path of the value in the response.
    /// </summary>
    internal static TData DeserializeField<TData>(ref Utf8JsonReader reader, string name,
        JsonSerializerOptions options)
    {
        try
        {
            return JsonSerializer.Deserialize<TData>(ref reader, options);
        }
        catch (JsonException exception) when (exception is not GraphDataReadException)
        {
            throw GraphDataReadException.Create(exception, name, typeof(TData));
        }
    }

    private interface IDataSink
    {
        void ReadData(ref Utf8JsonReader reader, JsonSerializerOptions options);
    }

    private struct SingleDataSink<T>(string name) : IDataSink
    {
        public T Data { get; private set; }

        public void ReadData(ref Utf8JsonReader reader, JsonSerializerOptions options)
        {
            Data = name == null
                ? JsonSerializer.Deserialize<T>(ref reader, options)
                : ReadData<T>(ref reader, name, options);
        }
    }

    private struct SkipDataSink : IDataSink
    {
        public bool HasData { get; private set; }

        public void ReadData(ref Utf8JsonReader reader, JsonSerializerOptions options)
        {
            HasData = reader.TokenType != JsonTokenType.Null;
            reader.Skip();
        }
    }

    private struct BatchDataSink(IReadOnlyDictionary<string, IGraphBatchSlot> slots) : IDataSink
    {
        public bool HasData { get; private set; }

        public void ReadData(ref Utf8JsonReader reader, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Null)
            {
                return;
            }

            if (reader.TokenType != JsonTokenType.StartObject)
            {
                throw new JsonException("The 'data' property must be a JSON object or null.");
            }

            HasData = true;
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject)
                {
                    break;
                }

                var fieldName = reader.GetString();
                reader.Read();

                if (fieldName != null && slots.TryGetValue(fieldName, out var slot))
                {
                    slot.ReadData(ref reader, options);
                }
                else
                {
                    reader.Skip();
                }
            }
        }
    }
}

/// <summary>A root field of a batch response, deserialized by the item that asked for it.</summary>
internal interface IGraphBatchSlot
{
    /// <summary>Reads the field's value; the reader is on its first token, which may be <c>null</c>.</summary>
    void ReadData(ref Utf8JsonReader reader, JsonSerializerOptions options);
}

/// <param name="IsEnvelope">The body carried <c>data</c> or <c>errors</c>: it is a GraphQL response.</param>
/// <param name="HasData"><c>data</c> was an object, so the operation executed (fully or in part).</param>
/// <param name="Errors">The response's <c>errors</c>, empty when it had none.</param>
/// <param name="Extensions">The response's <c>extensions</c>, or <c>null</c>.</param>
internal sealed record BatchEnvelope(
    bool IsEnvelope,
    bool HasData,
    List<GraphQueryError> Errors,
    Dictionary<string, object> Extensions);

/// <summary>
///     A value in the response's <c>data</c> that does not fit the type it is read as. Its message names the field,
///     the type and the path of the value, so the parsers that tell a GraphQL response from another body let it
///     through instead of reading it as "not a GraphQL response".
/// </summary>
internal sealed class GraphDataReadException : JsonException
{
    private GraphDataReadException(string message, string path, Exception inner)
        : base(message, path, null, null, inner)
    {
    }

    internal static GraphDataReadException Create(JsonException inner, string field, Type type)
    {
        // System.Text.Json reports paths from the value it read; the response's path starts at data.{field}.
        var relative = inner.Path is { Length: > 1 } innerPath && innerPath[0] == '$' ? innerPath[1..] : "";
        var path = field == null ? "$.data" + relative : $"$.data.{field}{relative}";

        // Its own messages end in " Path: ... | LineNumber: ...", which the message below replaces.
        var reason = inner.Message;
        var pathStart = reason.IndexOf(" Path: ", StringComparison.Ordinal);
        if (pathStart > 0)
        {
            reason = reason[..pathStart];
        }

        return new GraphDataReadException(
            $"Could not read the response at {path} as {GraphErrorMessages.TypeName(type)}: {reason}", path, inner);
    }
}
