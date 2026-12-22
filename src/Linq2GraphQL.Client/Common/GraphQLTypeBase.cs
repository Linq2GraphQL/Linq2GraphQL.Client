using System.Text.Json.Serialization;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Linq2GraphQL.Client.Common
{
    public abstract class GraphQLTypeBase
    {

        public T GetMethodValue<T>(string methodName, params object[] arguments)
        {
            var id = Utilities.GetArgumentsId(arguments);

            // A field selected once with arguments is under the stable alias; the alias derived from the values
            // is used only where the same field was selected more than once.
            JsonElement value = default;
            if (__AdditionalProperties == null ||
                (!__AdditionalProperties.TryGetValue(methodName + id, out value) &&
                 (id == null || !__AdditionalProperties.TryGetValue(methodName + Utilities.StableArgumentsSuffix, out value))))
            {
                return default;
            }

            return value.Deserialize<T>(ClientJson.For(__TypeInfoResolver));
        }

        public T GetFirstMethodValue<T>(string methodName)
        {
            var keyValue = __AdditionalProperties?.FirstOrDefault(e => Utilities.IsResponseKeyOf(e.Key, methodName));
            if (keyValue == null || keyValue.Value.Key == null)
            {
                return default;
            }

            return keyValue.Value.Value.Deserialize<T>(ClientJson.For(__TypeInfoResolver));
        }



        /// <summary>
        ///     The resolver the client of this type was given, so field values read here share the client's
        ///     JSON metadata. Null uses reflection.
        /// </summary>
        protected virtual IJsonTypeInfoResolver __TypeInfoResolver => null;

        /// <summary>
        ///     Unknown properties captured during deserialization. Null until the serializer
        ///     actually meets an unknown property — no dictionary is allocated per object.
        /// </summary>
        [JsonExtensionData]
        public Dictionary<string, JsonElement> __AdditionalProperties { get; set; }
    }
}
