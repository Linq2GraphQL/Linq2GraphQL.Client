namespace Linq2GraphQL.Generator.Templates.Interface;

public partial class InterfaceTemplate
{
    private readonly GraphqlType classType;
    private readonly string namespaceName;
    private readonly List<string> implementedBy;
    private readonly bool jsonContext;

    public InterfaceTemplate(GraphqlType classType, string namespaceName, List<string> implementedBy,
        bool jsonContext = false)
    {
        this.classType = classType;
        this.namespaceName = namespaceName;
        this.implementedBy = implementedBy;
        this.jsonContext = jsonContext;
    }

    /// <summary>
    /// With a JSON context the converter reads with the client's options; without one it keeps the
    /// overload that older runtimes have.
    /// </summary>
    private string DeserializeParameters => jsonContext ? "string typeName, JsonObject json, JsonSerializerOptions options" : "string typeName, JsonObject json";

    private string DeserializeArguments => jsonContext ? "options" : "";

    public string GetInterfaceConverterName()
    {
        return classType.CSharpName + "Converter";
    }

    public string GetInterfaceConcreteName()
    {
        return classType.CSharpName + "__Concrete";
    }
   
}