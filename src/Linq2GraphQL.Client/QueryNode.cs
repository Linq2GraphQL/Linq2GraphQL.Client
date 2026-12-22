using System.Reflection;
using System.Text;
using Linq2GraphQL.Client.Schema;

namespace Linq2GraphQL.Client;

public class QueryNode
{
    private readonly bool mustHaveChildren;
    private readonly Type underlyingMemberType;
    private string argumentHashCodeId;

    public QueryNode(MemberInfo member, string name = null, List<ArgumentValue> arguments = null,
        bool? interfaceProperty = null, bool topLevel = false)
    {
        var memberAttribute = member.GetGraphQLMember();

        Name = name ?? memberAttribute?.GraphQLName ?? member.Name.ToCamelCase();
        Member = member;
        Arguments = arguments ?? new List<ArgumentValue>();
        underlyingMemberType = member.GetUnderlyingType();
        mustHaveChildren = MustHaveChildren(underlyingMemberType);
        InterfaceProperty =  memberAttribute?.InterfaceProperty == true;

        if (!topLevel)
        {
            SetArgumentHashCodeId();
        }
    }

    public bool InterfaceProperty { get; internal set; }
    public string Name { get; internal set; }
    /// <summary>
    ///     The response key this node is selected under, or null when it is selected under its name. A field
    ///     with arguments gets <see cref="Utilities.StableArgumentsSuffix"/>, which leaves the query text the
    ///     same whatever the argument values are, so the document's hash (persisted queries) stays the same
    ///     too. Only when siblings select the same field with other arguments does each get the suffix
    ///     derived from its values, which <see cref="Common.GraphQLTypeBase.GetMethodValue{T}"/> recomputes.
    /// </summary>
    public string Alias
    {
        get
        {
            if (argumentHashCodeId == null)
            {
                return null;
            }

            var sharesField = Parent != null && Parent.ChildNodes.Any(e =>
                !ReferenceEquals(e, this) && e.Name == Name && e.argumentHashCodeId != null);
            return Name + (sharesField ? argumentHashCodeId : Utilities.StableArgumentsSuffix);
        }
    }

    public MemberInfo Member { get; internal set; }
    public List<QueryNode> ChildNodes { get; internal set; } = new();
    public List<ArgumentValue> Arguments { get; internal set; } = new();
    public bool IncludePrimitive { get; internal set; }

    public QueryNode Parent { get; private set; }

    public int Level => Parent?.Level + 1 ?? 1;
    public int Leaf { get; internal set; } = 1;


    internal void IncludePrimitiveIfNoChildPrimitive()
    {
        if (!ChildNodes.Any(e => e.underlyingMemberType.IsValueTypeOrString()))
        {
            IncludePrimitive = true;
        }
    }

    private void SetArgumentHashCodeId()
    {
        argumentHashCodeId = Utilities.GetArgumentsId(Arguments?.Select(e => e.Value));
    }


    private static bool MustHaveChildren(Type type)
    {
        return !type.IsValueTypeOrString() &&
               !type.IsListOfPrimitiveTypeOrString();
    }


    public void AddChildNode(MemberInfo member, string name = null)
    {
        AddChildNode(new(member, name));
    }

    public QueryNode AddChildNode(QueryNode childNode)
    {
        var currentNode = ChildNodes.FirstOrDefault(e =>
            e.Name == childNode.Name && e.argumentHashCodeId == childNode.argumentHashCodeId);
        if (currentNode == null)
        {
            childNode.Parent = this;
            childNode.Leaf = ChildNodes.Count + 1;
            ChildNodes.Add(childNode);
            return childNode;
        }

        if (childNode.IncludePrimitive)
        {
            currentNode.IncludePrimitive = true;
        }

        foreach (var child in childNode.ChildNodes)
        {
            currentNode.AddChildNode(child);
        }

        return currentNode;
    }

    /// <summary>A deep copy of a node that is not set up yet, with copies of its arguments.</summary>
    internal QueryNode Clone()
    {
        var arguments = Arguments.Select(e => new ArgumentValue(e.GraphName, e.GraphType, e.Value)).ToList();
        var copy = new QueryNode(Member, Name, arguments, topLevel: Parent == null)
        {
            InterfaceProperty = InterfaceProperty,
            IncludePrimitive = IncludePrimitive
        };

        foreach (var child in ChildNodes)
        {
            copy.AddChildNode(child.Clone());
        }

        return copy;
    }

    public void SetArgumentValue(string graphName, object value)
    {
        var argument = Arguments.FirstOrDefault(e => e.GraphName == graphName);
        if (argument != null)
        {
            argument.Value = value;
        }
    }

    public void AddPrimitiveChildren(bool recursive, GraphQLSchema schema)
    {
        if (recursive)
        {
            foreach (var child in ChildNodes.Where(e => e.mustHaveChildren))
            {
                child.AddPrimitiveChildren(recursive, schema);
            }
        }

        if (mustHaveChildren && (!ChildNodes.Any() || IncludePrimitive))
        {
            var typeOrListType = underlyingMemberType.GetTypeOrListType();
            foreach (var (propertyInfo, memberAttribute) in typeOrListType.GetPrimitiveFields())
            {
                if (schema != null)
                {
                    if (schema.TypePropertyExists(typeOrListType.Name, memberAttribute.GraphQLName))
                    {
                        AddChildNode(propertyInfo, memberAttribute.GraphQLName);
                    }
                }
                else
                {
                    AddChildNode(propertyInfo);
                }
            }
        }
    }

    internal void SetAllUniqueVariableNames()
    {
        SetAllUniqueVariableNames(new HashSet<string>());
    }

    /// <summary>
    ///     Level and leaf alone repeat in sibling subtrees, so a name already in <paramref name="usedNames"/>
    ///     gets a counter.
    /// </summary>
    private void SetAllUniqueVariableNames(HashSet<string> usedNames)
    {
        foreach (var argument in Arguments)
        {
            var name = $"{argument.VariableName}_{Level}_{Leaf}";
            var candidate = name;
            for (var counter = 2; !usedNames.Add(candidate); counter++)
            {
                candidate = $"{name}_{counter}";
            }

            argument.VariableName = candidate;
        }

        foreach (var child in ChildNodes)
        {
            child.SetAllUniqueVariableNames(usedNames);
        }
    }

    public List<ArgumentValue> GetActiveArguments()
    {
        return Arguments.Where(e => e.Value != null).ToList();
    }

    public List<ArgumentValue> GetAllActiveArguments()
    {
        var allArguments = GetActiveArguments();
        foreach (var childNode in ChildNodes)
        {
            allArguments.AddRange(childNode.GetAllActiveArguments());
        }

        return allArguments;
    }

    /// <param name="indent">Put in front of every line this node renders.</param>
    /// <param name="variablePrefix">Put in front of every variable name, so several queries can share one document.</param>
    /// <param name="alias">The alias of this node, in place of <see cref="Alias"/>.</param>
    internal string GetQueryString(string indent = "", string variablePrefix = "", string alias = null)
    {
        var builder = new StringBuilder(256);
        AppendQuery(builder, indent, variablePrefix, alias);
        return builder.ToString();
    }

    private void AppendQuery(StringBuilder builder, string indent, string variablePrefix, string alias)
    {
        alias ??= Alias;
        var listOfPrimitives = Member.GetUnderlyingType().IsListOfPrimitiveTypeOrString();

        if (listOfPrimitives)
        {
            builder.Append(indent);
        }

        if (InterfaceProperty)
        {
            builder.Append("... on ").Append(Name);
        }
        else if (!string.IsNullOrWhiteSpace(alias))
        {
            builder.Append(alias).Append(':').Append(Name);
        }
        else
        {
            builder.Append(Name);
        }

        AppendArguments(builder, variablePrefix);
        builder.Append(Environment.NewLine);

        if (listOfPrimitives)
        {
            return;
        }

        builder.Append(indent).Append('{').Append(Environment.NewLine);

        var childIndent = "  " + indent;
        foreach (var childNode in ChildNodes)
        {
            childNode.AppendQuery(builder, childIndent, variablePrefix, null);
        }

        builder.Append(indent).Append('}').Append(Environment.NewLine);
    }

    private void AppendArguments(StringBuilder builder, string variablePrefix)
    {
        var opened = false;
        foreach (var argument in Arguments)
        {
            if (argument.Value == null)
            {
                continue;
            }

            if (!opened)
            {
                builder.Append('(');
                opened = true;
            }

            builder.Append(argument.GraphName).Append(":$").Append(variablePrefix).Append(argument.VariableName)
                .Append(' ');
        }

        if (opened)
        {
            builder.Append(')');
        }
    }
}