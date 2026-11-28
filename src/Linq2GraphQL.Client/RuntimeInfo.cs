namespace Linq2GraphQL.Client;

/// <summary>
/// The package's version, sent in the User-Agent header. Like <c>Assembly.cs</c> this file is not part of
/// the standalone runtime copy: <c>ThisAssembly</c> comes from Nerdbank.GitVersioning, which a project with
/// a standalone client does not have. The generator writes a <c>RuntimeInfo</c> of its own next to the
/// copy instead (StandaloneRuntime.InfoFile), with the runtime version in <c>Version</c>.
/// </summary>
internal static class RuntimeInfo
{
    public const string Version = ThisAssembly.AssemblyFileVersion;
}
