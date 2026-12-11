using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Linq2GraphQL.Client.Converters;

public class InterfaceConverter<TImplementation, TInterface> : JsonConverter<TInterface>
    where TImplementation : class, TInterface
{
    public override TInterface Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        return JsonSerializer.Deserialize<TImplementation>(ref reader, options);
    }

    public override void Write(Utf8JsonWriter writer, TInterface value, JsonSerializerOptions options)
    {
    }
}

public abstract class InterfaceJsonConverter<T> : JsonConverter<T>
{
    public override T Read(ref Utf8JsonReader reader,
        Type typeToConvert,
        JsonSerializerOptions options)
    {
        var json = JsonSerializer.Deserialize<JsonObject>(ref reader);
        if (json is null)
        {
            return default;
        }

        if (!json.ContainsKey("__typename"))
        {
            return default;
        }

        var type = json["__typename"]!.ToString();
        return Deserialize(type, json, options);
    }

    /// <summary>
    ///     Used by converters generated before <see cref="Deserialize(string, JsonObject, JsonSerializerOptions)"/>.
    /// </summary>
    public virtual T Deserialize(string typeName, JsonObject json)
    {
        throw new NotSupportedException($"Override {nameof(Deserialize)}(string, JsonObject, JsonSerializerOptions).");
    }

    /// <summary>
    ///     Deserializes <paramref name="json"/> into the type named by <paramref name="typeName"/> with the
    ///     client's <paramref name="options"/>.
    /// </summary>
    public virtual T Deserialize(string typeName, JsonObject json, JsonSerializerOptions options)
    {
        return Deserialize(typeName, json);
    }

    public override void Write(
        Utf8JsonWriter writer,
        T value,
        JsonSerializerOptions options)
    {
        switch (value)
        {
            case null:
                JsonSerializer.Serialize(writer, default!, options);
                break;
            default:
            {
                JsonSerializer.Serialize(writer, value, value.GetType(), options);
                break;
            }
        }
    }
}