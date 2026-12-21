using System.Runtime.Serialization;
using System.Text.Json.Serialization;

namespace Linq2GraphQL.Generator;

public class RootSchema
{
    public Data Data { get; set; }
}

public class Data
{
    [JsonPropertyName("__schema")] public Schema Schema { get; set; }
}

public class GraphqlSchemaType
{
    public string Name { get; set; }
}

public class GraphqlType : BaseType
{
    public List<EnumValue> EnumValues { get; set; }
    public List<Field> Fields { get; set; }
    public List<Field> InputFields { get; set; }

    public List<Field> AllFields => Fields ?? InputFields ?? new();

    /// <summary>
    /// An input object marked <c>@oneOf</c>: exactly one of its fields is set, and that field is not null.
    /// Introspection gives null for types other than input objects.
    /// </summary>
    [JsonIgnore]
    public bool IsOneOf { get; set; }

    [JsonPropertyName("isOneOf")]
    public bool? IsOneOfValue
    {
        get => IsOneOf ? true : null;
        set => IsOneOf = value == true;
    }

    public List<GraphqlType> Interfaces { get; set; }

    /// <summary>
    /// The member types of a union, or the implementing types of an interface.
    /// </summary>
    public List<GraphqlType> PossibleTypes { get; set; }

    public bool HasInterfaces => (Interfaces != null && Interfaces.Any());

    public string GetInterfacesString(string baseClass = null)
    {
        var interfaces = "";

        if (!string.IsNullOrWhiteSpace(baseClass))
        {
            interfaces += baseClass;
        }

        if (HasInterfaces)
        {
            if (!string.IsNullOrWhiteSpace(interfaces))
            {
                interfaces += ", ";
            }

            interfaces += string.Join(", ", Interfaces.Select(e => e.Name.ToPascalCase()));
        }

        if (ContainPageInfo())
        {
            if (!string.IsNullOrWhiteSpace(interfaces))
            {
                interfaces += ", ";
            }

            interfaces += "Linq2GraphQL.Client.Common.ICursorPaging";
        }


        if (!string.IsNullOrWhiteSpace(interfaces))
        {
            interfaces = ": " + interfaces;
        }

        return interfaces;
    }

    public bool IsPageInfo()
    {
        if (CSharpName != "PageInfo")
        {
            return false;
        }

        if (InputFields != null && InputFields.Any())
        {
            return false;
        }

        //TODO Fix this
        foreach (var field in Fields)
        {
        }

        return true;
    }

    public bool ContainPageInfo()
    {
        return Fields?.Any(e => e.GraphqlType.IsPageInfo()) == true;
    }
}

[JsonConverter(typeof(JsonStringEnumMemberConverter))]
public enum TypeKind
{
    NotSet,
    List,
    [EnumMember(Value = "NON_NULL")] NonNull,
    Scalar,
    Object,
    Interface,
    Union,
    Enum,
    [EnumMember(Value = "INPUT_OBJECT")] InputObject
}

public class EnumValue
{
    public string Name { get; set; }
    public string Description { get; set; }

    public bool IsDeprecated { get; set; }
    public string DeprecationReason { get; set; }

    public string SafeDeprecationReason => Helpers.SafeDeprecationReason(DeprecationReason);

    public string DescriptionAttribute => Helpers.DescriptionAttribute(Description);

    public bool HasDescriptionAttribute => DescriptionAttribute != "";

    public string GetCSharpName()
    {
        var names = Name.ToLower()
            .Split('_', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var newName = string.Join("", names.Select(e => e.ToPascalCase()));
        return newName;
    }
}

public class BaseField
{
    public string Name { get; set; }

    public string SafeName => Helpers.SafeVariableName(Name);


    public string Description { get; set; }

    /// <summary>
    /// The default value of an argument or input field, as a GraphQL literal. Null for output fields.
    /// </summary>
    public string DefaultValue { get; set; }

    public bool IsDeprecated { get; set; }
    public string DeprecationReason { get; set; }

    public string SafeDeprecationReason => Helpers.SafeDeprecationReason(DeprecationReason);

    public string SummaryDeprecationReason => Helpers.SummarySafe(DeprecationReason);

    public bool HasDescription => !string.IsNullOrEmpty(Description);

    public string SummaryDescription => Helpers.SummarySafe(Description);

    public string DescriptionAttribute => Helpers.DescriptionAttribute(Description);

    public bool HasDescriptionAttribute => DescriptionAttribute != "";

    public string CSharpName => Name?.ToPascalCase();

    public GraphqlType GraphqlType { get; set; }


    public BaseType Type { get; set; }

    private CoreType coreType;
    private GeneratorSettings coreTypeSettings;

    public CoreType CoreType
    {
        get
        {
            // GetCoreType depends on the run's settings (type mapping, nullable), so a schema generated from
            // more than once must not keep the first run's result.
            if (coreType == null || coreTypeSettings != GeneratorSettings.Current)
            {
                coreType = Type.GetCoreType();
                coreTypeSettings = GeneratorSettings.Current;
            }

            return coreType;
        }
    }
}

public class Field : BaseField
{
    public List<Arg> Args { get; set; }
    public bool IsMethod => Args != null && Args.Any();

    /// <summary>
    /// A field whose every argument may be left out (each generated parameter defaults to null). Selecting it
    /// without arguments is a valid query, so it keeps a queryable property next to its method: adding optional
    /// arguments to a field on the server then does not change how existing client code selects it.
    /// </summary>
    public bool AllArgsOptional => IsMethod && Args.All(e => !e.CoreType.OuterNoneNull);

    public bool SupportCursorPaging()
    {
        if (!GraphqlType.ContainPageInfo())
        {
            return false;
        }

        if (Args?.FirstOrDefault(e => e.Name == "after" && e.CoreType.CSharpTypeName == "string") == null)
        {
            return false;
        }

        if (Args?.FirstOrDefault(e => e.Name == "before" && e.CoreType.CSharpTypeName == "string") == null)
        {
            return false;
        }

        return true;
    }

    public string GetArgNames()
    {
        if (Args == null) return null;
        return string.Join(", ", Args.Select(e => e.Name));
    }

    /// <summary>
    /// A C# condition that holds when the method was called with every argument left out.
    /// </summary>
    public string GetArgsAllNullCondition()
    {
        return string.Join(" && ", Args.Select(e => $"{e.Name} == null"));
    }

    public string GetArgString(bool addTypeAttribute)
    {
        var result = "";

        if (!IsMethod)
        {
            return result;
        }

        foreach (var arg in Args.OrderByDescending(x => x.CoreType.OuterNoneNull))
        {
            var coreType = arg.CoreType;
            if (result != "")
            {
                result += ", ";
            }

            if (arg.HasDescriptionAttribute)
            {
                result += arg.DescriptionAttribute + " ";
            }

            if (addTypeAttribute)
            {
                result +=
                    $"[GraphQLArgument(\"{arg.Name}\", \"{arg.CoreType.GraphQLTypeDefinition}\")] {arg.CoreType.CSharpTypeDefinition} {arg.Name.ToCamelCase()}";
            }
            else
            {
                result += $"{arg.CoreType.CSharpTypeDefinition} {arg.Name.ToCamelCase()}";
            }

            if (!arg.CoreType.OuterNoneNull)
            {
                result += " = null";
            }
        }

        return result;
    }
}

public class Arg : BaseField
{
}

public class BaseType
{
    public string Name { get; set; }
    public string CSharpVariableName => Helpers.SafeVariableName(Name);
    public TypeKind Kind { get; set; }
    public string Description { get; set; }

    public bool HasDescription => !string.IsNullOrEmpty(Description);

    public string SummaryDescription => Helpers.SummarySafe(Description);

    public string DescriptionAttribute => Helpers.DescriptionAttribute(Description);

    public bool HasDescriptionAttribute => DescriptionAttribute != "";

    public string CSharpName => Name?.ToPascalCase();
    public string FileName => CSharpName + ".cs";

    public BaseType OfType { get; set; }


    public List<BaseType> GetAllTypes()
    {
        var result = new List<BaseType> { this };

        if (OfType != null)
        {
            result.AddRange(OfType.GetAllTypes());
        }

        return result;
    }

    public BaseType GetBaseBaseType()
    {
        if (OfType == null) return this;
        return OfType.GetBaseBaseType();
    }


    public CoreType GetCoreType()
    {
        var result = new CoreType();

        bool currentNoneNull = false;

        foreach (var type in GetAllTypes())
        {
            switch (type.Kind)
            {
                case TypeKind.NonNull:
                    currentNoneNull = true;
                    break;
                case TypeKind.List:
                    result.Lists.Add(new CoreTypeList { NoneNull = currentNoneNull });
                    currentNoneNull = false;
                    break;
                default:

                    result.NoneNull = currentNoneNull;
                    result.BaseType = type;
                    currentNoneNull = false;
                    break;
            }
        }

        result.Lists.Reverse();

        if (Helpers.EffectiveTypeMapping.TryGetValue(result.BaseType.Name, out var typeMapping))
        {
            result.CSharpTypeName = typeMapping.Name;
            result.CSharpType = typeMapping.type;
        }
        else
        {
            result.CSharpTypeName = result.BaseType.Name.ToPascalCase();
        }

        result.OuterNoneNull = result.Lists.LastOrDefault()?.NoneNull ?? result.NoneNull;

        result.SetCSharpTypeDefinition();
        result.SetGraphQLTypeDefinition();

        return result;
    }
}

public class CoreTypeList
{
    public bool NoneNull { get; set; }
}

public class CoreType
{
    public BaseType BaseType { get; set; }
    public bool NoneNull { get; set; }
    public bool OuterNoneNull { get; set; }
    public string CSharpTypeName { get; set; }
    public Type CSharpType { get; set; }
    public List<CoreTypeList> Lists { get; set; } = [];
    public bool IsInList => Lists.Count != 0;

    public bool IsEnum => BaseType.Kind == TypeKind.Enum;

    public string CSharpTypeDefinition { get; set; }

    public string CSharpTypeDefinitionNeverNull
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(CSharpTypeDefinition) && CSharpTypeDefinition.EndsWith('?'))
            {
                return CSharpTypeDefinition.RemoveFromEnd("?");
            }

            return CSharpTypeDefinition;
        }
    }

    public string GraphQLTypeDefinition { get; set; }

    public void SetGraphQLTypeDefinition()
    {
        var result = BaseType.Name;

        if (NoneNull)
        {
            result += "!";
        }

        foreach (var list in Lists)
        {
            result = $"[{result}]";
            if (list.NoneNull)
            {
                result += "!";
            }
        }

        GraphQLTypeDefinition = result;
    }

    private bool UseSharpNoneNull()
    {
        if (GeneratorSettings.Current.Nullable || NoneNull)
        {
            return NoneNull;
        }

        //If Nullable
        // GraphFile is a class, like string: a ? on it would only warn in a client without nullable annotations.
        if (BaseType.Kind == TypeKind.Enum || (CSharpType != null && CSharpTypeName != "string" &&
                                                CSharpType != typeof(Linq2GraphQL.Client.GraphFile)))
        {
            return NoneNull;

            //            return NoneNull && !(BaseType.Kind == TypeKind.Enum || (CSharpType != null && CSharpTypeName != "string"));
        }

        return true;
    }


    public void SetCSharpTypeDefinition()
    {
        var result = CSharpTypeName;

        if (!UseSharpNoneNull())
        {
            result += "?";
        }

        foreach (var list in Lists)
        {
            result = $"List<{result}>";
            if (!list.NoneNull && GeneratorSettings.Current.Nullable)
            {
                result += "?";
            }
        }

        CSharpTypeDefinition = result;
    }
}