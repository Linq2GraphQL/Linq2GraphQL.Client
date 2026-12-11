namespace Linq2GraphQL.Generator.Templates.Class;

public partial class ClassTemplate
{
    private readonly GraphqlType classType;
    private readonly string namespaceName;
    private readonly string jsonContextName;

    public ClassTemplate(GraphqlType classType, string namespaceName, string jsonContextName)
    {
        this.classType = classType;
        this.namespaceName = namespaceName;
        this.jsonContextName = jsonContextName;
    }


    public bool IsInput => classType.Kind == TypeKind.InputObject;


    public string GetFieldCSharpName(Field field)
    {

        if (field.GraphqlType.IsPageInfo())
        {
            return "Linq2GraphQL.Client.Common.PageInfo";
        }
        return field.CoreType.CSharpTypeDefinition;
    }


    public bool NullableEnabled()
    {
        return GeneratorSettings.Current.Nullable;
    }


}