using System.Text.RegularExpressions;

namespace Linq2GraphQL.Generator;

/// <summary>
/// The usings an SDK-style project with <c>ImplicitUsings</c> enabled gets for free. Generated files (the client
/// and, in standalone mode, the runtime copy) must compile in a project that has them disabled, so every file
/// gets the ones it does not already have written out.
/// </summary>
internal static class ImplicitUsings
{
    private static readonly string[] Namespaces =
    [
        "System", "System.Collections.Generic", "System.IO", "System.Linq", "System.Net.Http", "System.Threading",
        "System.Threading.Tasks"
    ];

    /// <summary>
    /// The <c>using</c> lines (LF-terminated) for the implicit usings <paramref name="source"/> lacks.
    /// </summary>
    public static string Missing(string source)
    {
        var missing = Namespaces
            .Where(e => !Regex.IsMatch(source, $@"^\s*using {Regex.Escape(e)};", RegexOptions.Multiline))
            .Select(e => $"using {e};\n");

        return string.Concat(missing);
    }
}
