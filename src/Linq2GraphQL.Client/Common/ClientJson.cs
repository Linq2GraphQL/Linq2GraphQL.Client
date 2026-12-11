using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Linq2GraphQL.Client.Common;

/// <summary>
///     Shared, frozen JsonSerializerOptions for GraphClient instances.
///     System.Text.Json caches type metadata per options instance, so a single shared
///     instance avoids rebuilding converters and property metadata on every request.
///     Values are identical to the historical per-client configuration.
/// </summary>
internal static class ClientJson
{
    internal static readonly JsonSerializerOptions Default = Create(null);

    private static readonly ConditionalWeakTable<IJsonTypeInfoResolver, JsonSerializerOptions> ByResolver = new();

    /// <summary>
    ///     The options for a client whose types are described by <paramref name="typeInfoResolver"/> (a generated
    ///     JsonSerializerContext), one instance per resolver instance. Types it does not know use reflection.
    /// </summary>
    internal static JsonSerializerOptions For(IJsonTypeInfoResolver typeInfoResolver)
    {
        return typeInfoResolver == null ? Default : ByResolver.GetValue(typeInfoResolver, Create);
    }

    private static JsonSerializerOptions Create(IJsonTypeInfoResolver typeInfoResolver)
    {
        var options = new JsonSerializerOptions
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        };
        if (typeInfoResolver != null)
        {
            options.TypeInfoResolver = JsonTypeInfoResolver.Combine(typeInfoResolver, new DefaultJsonTypeInfoResolver());
        }

        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }
}
