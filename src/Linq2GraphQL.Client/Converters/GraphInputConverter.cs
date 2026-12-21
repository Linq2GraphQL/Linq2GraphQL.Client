using System.Text.Json;
using System.Text.Json.Serialization;

namespace Linq2GraphQL.Client;

public class GraphInputConverter<ToGraphInputBase> : JsonConverter<ToGraphInputBase>
    where ToGraphInputBase : GraphInputBase
{
    public override ToGraphInputBase Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        throw new NotImplementedException();
    }

    private static readonly bool IsOneOf = typeof(ToGraphInputBase).IsDefined(typeof(GraphQLOneOfAttribute), false);

    public override void Write(Utf8JsonWriter writer, ToGraphInputBase value, JsonSerializerOptions options)
    {
        if (IsOneOf && value.IsEmpty)
        {
            throw new InvalidOperationException(
                $"{typeof(ToGraphInputBase).Name} is a @oneOf input with no field set. Set exactly one field.");
        }

        JsonSerializer.Serialize(writer, value.GetValues(), options);
    }
}