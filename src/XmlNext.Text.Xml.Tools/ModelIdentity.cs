using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace XmlNext.Text.Xml.Tools;

/// <summary>
/// What a type or member of a model maps to, read from its attributes: the key that matches existing code with newly
/// generated code whatever the C# names are.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Types: <c>T|ns|name</c> (<c>[XmlType]</c>), <c>R|ns|name</c> (the anonymous type of a root element), <c>S|ns|name</c>
/// (<c>[SoapServiceContract]</c>), <c>CTX</c> (the serializer context), <c>M|service|operation|in/out</c> (a message
/// contract, through the service contract's methods), <c>U|owner|member</c> (an anonymous type, through the member that
/// uses it), <c>DC|ns|name</c> (<c>[DataContract]</c> / <c>[CollectionDataContract]</c>), else <c>N|name</c> for a
/// generated type that maps to nothing else (the endpoints).</item>
/// <item>Members: <c>E|ns|name</c> (element), <c>C|ns|name</c> (a choice, by its first element), <c>A|ns|name</c>
/// (attribute), <c>X</c> (text), <c>AE</c>/<c>AA</c> (wildcards), <c>H|</c>/<c>B|</c> (SOAP header and body),
/// <c>CI|choice</c> (a choice identifier), <c>O|operation|sync/async</c> (a contract method), <c>K|name</c> (a constant),
/// <c>DM|name</c> (a data member), <c>V|value</c> (an enum value, <c>[XmlEnum]</c> or <c>[EnumMember]</c>).</item>
/// </list>
/// </remarks>
internal static class ModelIdentity
{
    public const string ContextKey = "CTX";

    // ------------------------------------------------------------------ attributes

    /// <summary>The name of an attribute without its namespace and "Attribute" suffix.</summary>
    public static string AttributeName(AttributeSyntax attribute)
    {
        string name = attribute.Name switch
        {
            QualifiedNameSyntax qualified => qualified.Right.Identifier.Text,
            AliasQualifiedNameSyntax alias => alias.Name.Identifier.Text,
            SimpleNameSyntax simple => simple.Identifier.Text,
            _ => attribute.Name.ToString(),
        };

        // [XmlAttribute] and [XmlAnyAttribute] are written without the suffix of XmlAttributeAttribute and
        // XmlAnyAttributeAttribute: their names end in "Attribute" themselves.
        if (s_namesEndingInAttribute.Contains(name))
        {
            return name;
        }

        return name.EndsWith("Attribute", StringComparison.Ordinal) && name.Length > "Attribute".Length ? name.Substring(0, name.Length - "Attribute".Length) : name;
    }

    private static readonly HashSet<string> s_namesEndingInAttribute = new(StringComparer.Ordinal) { "XmlAttribute", "XmlAnyAttribute" };

    private static IEnumerable<AttributeSyntax> Attributes(MemberDeclarationSyntax member, string name) =>
        member.AttributeLists.SelectMany(l => l.Attributes).Where(a => AttributeName(a) == name);

    private static AttributeSyntax? Attribute(MemberDeclarationSyntax member, string name) => Attributes(member, name).FirstOrDefault();

    private static bool Has(MemberDeclarationSyntax member, string name) => Attribute(member, name) is not null;

    /// <summary>The value of a string argument: the first positional one (<paramref name="named"/> = null) or a named one.</summary>
    private static string? Argument(AttributeSyntax attribute, string? named)
    {
        if (attribute.ArgumentList is not { } list)
        {
            return null;
        }

        foreach (AttributeArgumentSyntax argument in list.Arguments)
        {
            string? name = argument.NameEquals?.Name.Identifier.Text ?? argument.NameColon?.Name.Identifier.Text;
            if (named is null ? name is null : name == named)
            {
                if (named is null && argument.Expression is TypeOfExpressionSyntax)
                {
                    continue;
                }

                return argument.Expression switch
                {
                    LiteralExpressionSyntax literal when literal.IsKind(SyntaxKind.StringLiteralExpression) => literal.Token.ValueText,
                    LiteralExpressionSyntax literal when literal.IsKind(SyntaxKind.NullLiteralExpression) => null,
                    var expression => expression.ToString(),
                };
            }
        }

        return null;
    }

    /// <summary>The type of a <c>typeof(T)</c> argument (the first), as a simple name.</summary>
    public static string? TypeOfArgument(AttributeSyntax attribute) =>
        attribute.ArgumentList?.Arguments.Select(a => a.Expression).OfType<TypeOfExpressionSyntax>().Select(t => SimpleName(t.Type)).FirstOrDefault();

    private static bool HasTypeOf(AttributeSyntax attribute) =>
        attribute.ArgumentList?.Arguments.Any(a => a.Expression is TypeOfExpressionSyntax) == true;

    private static bool IsTrue(AttributeSyntax attribute, string named) =>
        attribute.ArgumentList?.Arguments.Any(a => a.NameEquals?.Name.Identifier.Text == named && a.Expression.IsKind(SyntaxKind.TrueLiteralExpression)) == true;

    /// <summary>
    /// <c>namespace|name</c> of an attribute's XML name. Without a name the C# name is the XML name (<paramref name="fallback"/>),
    /// as XmlSerializer and WCF take it: xsd.exe and dotnet-svcutil leave the name out when the two are the same.
    /// </summary>
    private static string Qualified(AttributeSyntax attribute, string nameArgument, string? fallback, string namespaceArgument = "Namespace") =>
        (Argument(attribute, namespaceArgument) ?? string.Empty) + "|" + (Argument(attribute, null) ?? Argument(attribute, nameArgument) ?? fallback ?? string.Empty);

    // ------------------------------------------------------------------ type names

    /// <summary>The simple name of a type (<c>global::A.B</c> → B, <c>B?</c> → B).</summary>
    public static string SimpleName(TypeSyntax type) => type switch
    {
        NullableTypeSyntax nullable => SimpleName(nullable.ElementType),
        QualifiedNameSyntax qualified => qualified.Right.Identifier.Text,
        AliasQualifiedNameSyntax alias => alias.Name.Identifier.Text,
        SimpleNameSyntax simple => simple.Identifier.Text,
        _ => type.ToString(),
    };

    /// <summary>The names of the types a type refers to (itself, type arguments and array elements).</summary>
    private static IEnumerable<string> ReferencedNames(TypeSyntax type)
    {
        switch (type)
        {
            case NullableTypeSyntax nullable:
                return ReferencedNames(nullable.ElementType);
            case ArrayTypeSyntax array:
                return ReferencedNames(array.ElementType);
            case GenericNameSyntax generic:
                return generic.TypeArgumentList.Arguments.SelectMany(ReferencedNames);
            case QualifiedNameSyntax qualified:
                return ReferencedNames(qualified.Right);
            case AliasQualifiedNameSyntax alias:
                return ReferencedNames(alias.Name);
            case IdentifierNameSyntax identifier:
                return [identifier.Identifier.Text];
            default:
                return [];
        }
    }

    // ------------------------------------------------------------------ types

    /// <summary>The keys of the types (those that have one); computed the same way for existing and generated code.</summary>
    public static Dictionary<BaseTypeDeclarationSyntax, string> TypeKeys(IReadOnlyList<BaseTypeDeclarationSyntax> types)
    {
        var keys = new Dictionary<BaseTypeDeclarationSyntax, string>();
        var used = new HashSet<string>(StringComparer.Ordinal);
        void Assign(BaseTypeDeclarationSyntax type, string key)
        {
            if (!keys.ContainsKey(type) && used.Add(key))
            {
                keys[type] = key;
            }
        }

        foreach (BaseTypeDeclarationSyntax type in types)
        {
            if (DirectKey(type) is { } key)
            {
                Assign(type, key);
            }
        }

        // By name, the generated declaration first (a type can have hand-written partial declarations too).
        var byName = new Dictionary<string, BaseTypeDeclarationSyntax>(StringComparer.Ordinal);
        foreach (BaseTypeDeclarationSyntax type in types.OrderBy(t => IsGenerated(t) ? 0 : 1))
        {
            byName.TryAdd(type.Identifier.Text, type);
        }

        // Message contracts: the parameter and the return type of a service contract's operations.
        foreach (BaseTypeDeclarationSyntax type in types)
        {
            if (type is not InterfaceDeclarationSyntax contract || !keys.TryGetValue(type, out string? service))
            {
                continue;
            }

            foreach ((string memberKey, MemberDeclarationSyntax member) in MemberKeys(contract))
            {
                if (member is not MethodDeclarationSyntax method || !memberKey.EndsWith("|sync", StringComparison.Ordinal))
                {
                    continue;
                }

                string operation = memberKey.Substring(2, memberKey.Length - 2 - "|sync".Length);
                if (method.ParameterList.Parameters.FirstOrDefault()?.Type is { } request && byName.TryGetValue(SimpleName(request), out var input))
                {
                    Assign(input, $"M|{service}|{operation}|in");
                }

                if (SimpleName(method.ReturnType) is { } response && response != "void" && byName.TryGetValue(response, out var output))
                {
                    Assign(output, $"M|{service}|{operation}|out");
                }
            }
        }

        // Anonymous types (and choice identifier enums): through the members that use them, rounds until nothing changes;
        // of several uses, the lowest key (the same whatever the order of the code).
        while (true)
        {
            var candidates = new Dictionary<BaseTypeDeclarationSyntax, string>();
            foreach (BaseTypeDeclarationSyntax owner in types)
            {
                if (owner is not TypeDeclarationSyntax declaration || !keys.TryGetValue(owner, out string? ownerKey))
                {
                    continue;
                }

                foreach ((string memberKey, MemberDeclarationSyntax member) in MemberKeys(declaration))
                {
                    if (ModelMerger.TypeOf(member) is not { } memberType)
                    {
                        continue;
                    }

                    foreach (string name in ReferencedNames(memberType))
                    {
                        if (byName.TryGetValue(name, out var used_) && !keys.ContainsKey(used_) && IsGenerated(used_))
                        {
                            string key = $"U|{ownerKey}|{memberKey}";
                            if (!candidates.TryGetValue(used_, out string? current) || string.CompareOrdinal(key, current) < 0)
                            {
                                candidates[used_] = key;
                            }
                        }
                    }
                }
            }

            if (candidates.Count == 0)
            {
                break;
            }

            int before = keys.Count;
            foreach ((BaseTypeDeclarationSyntax type, string key) in candidates)
            {
                Assign(type, key);
            }

            if (keys.Count == before)
            {
                break;
            }
        }

        foreach (BaseTypeDeclarationSyntax type in types)
        {
            if (!keys.ContainsKey(type) && IsGenerated(type))
            {
                Assign(type, "N|" + type.Identifier.Text);
            }
        }

        return keys;
    }

    /// <summary>Whether the type has the generator's <c>[GeneratedCode]</c>.</summary>
    public static bool IsGenerated(MemberDeclarationSyntax type) =>
        Attributes(type, "GeneratedCode").Any(a => Argument(a, null) == "dotnet-xmlgen");

    /// <summary>The <c>namespace|name</c> of a service contract interface, or null when the type is not one.</summary>
    public static string? ServiceContractKey(BaseTypeDeclarationSyntax type) =>
        type is InterfaceDeclarationSyntax && DirectKey(type) is { } key && key.StartsWith("S|", StringComparison.Ordinal) ? key.Substring(2) : null;

    private static string? DirectKey(BaseTypeDeclarationSyntax type)
    {
        if (type is ClassDeclarationSyntax { BaseList: { } bases } && bases.Types.Any(b => SimpleName(b.Type) == "XmlSerializerContext"))
        {
            return ContextKey;
        }

        if ((Attribute(type, "SoapServiceContract") ?? Attribute(type, "ServiceContract")) is { } service)
        {
            return "S|" + Qualified(service, "Name", type.Identifier.Text);
        }

        if (Attribute(type, "XmlType") is { } xmlType && !IsTrue(xmlType, "AnonymousType"))
        {
            return "T|" + Qualified(xmlType, "TypeName", type.Identifier.Text);
        }

        if (Attribute(type, "XmlRoot") is { } root && (Attribute(type, "XmlType") is null || IsTrue(Attribute(type, "XmlType")!, "AnonymousType")))
        {
            return "R|" + Qualified(root, "ElementName", type.Identifier.Text);
        }

        if ((Attribute(type, "DataContract") ?? Attribute(type, "CollectionDataContract")) is { } dataContract)
        {
            return "DC|" + Qualified(dataContract, "Name", type.Identifier.Text);
        }

        return null;
    }

    // ------------------------------------------------------------------ members

    /// <summary>The keys of the members of a type that map to XML (or are operations or constants), in order.</summary>
    public static List<(string Key, MemberDeclarationSyntax Member)> MemberKeys(TypeDeclarationSyntax type) => MemberKeys(type.Members);

    public static List<(string Key, MemberDeclarationSyntax Member)> MemberKeys(IReadOnlyList<MemberDeclarationSyntax> members)
    {
        string?[] keys = MemberKeyArray(members);
        var result = new List<(string, MemberDeclarationSyntax)>();
        var used = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < members.Count; i++)
        {
            if (keys[i] is { } key && used.Add(key))
            {
                result.Add((key, members[i]));
            }
        }

        return result;
    }

    /// <summary>The key of each member (null for those that map to nothing).</summary>
    public static string?[] MemberKeyArray(IReadOnlyList<MemberDeclarationSyntax> members)
    {
        var keys = new string?[members.Count];
        var byName = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < members.Count; i++)
        {
            keys[i] = MemberKey(members[i]);
            if (Name(members[i]) is { } name)
            {
                byName.TryAdd(name, i);
            }
        }

        // Choice identifiers: the members [XmlChoiceIdentifier("name")] names.
        for (int i = 0; i < members.Count; i++)
        {
            if (keys[i] is { } choice && Attribute(members[i], "XmlChoiceIdentifier") is { } identifier &&
                Argument(identifier, null) is { } name && byName.TryGetValue(name, out int target) && keys[target] is null)
            {
                keys[target] = "CI|" + choice;
            }
        }

        // XmlSerializer's {Name}Specified members (--wcf): the member they belong to.
        for (int i = 0; i < members.Count; i++)
        {
            if (keys[i] is null && Name(members[i]) is { } name && name.EndsWith("Specified", StringComparison.Ordinal) && Has(members[i], "XmlIgnore") &&
                byName.TryGetValue(name.Substring(0, name.Length - "Specified".Length), out int target) && keys[target] is { } value && !value.StartsWith("SP|", StringComparison.Ordinal))
            {
                keys[i] = "SP|" + value;
            }
        }

        return keys;
    }

    private static string? Name(MemberDeclarationSyntax member) => member switch
    {
        PropertyDeclarationSyntax property => property.Identifier.Text,
        FieldDeclarationSyntax field => field.Declaration.Variables[0].Identifier.Text,
        _ => null,
    };

    private static string? MemberKey(MemberDeclarationSyntax member)
    {
        switch (member)
        {
            case MethodDeclarationSyntax method:
                if ((Attribute(method, "SoapOperationContract") ?? Attribute(method, "OperationContract")) is not { } operation)
                {
                    return null;
                }

                bool isAsync = method.Identifier.Text.EndsWith("Async", StringComparison.Ordinal) && SimpleName(method.ReturnType) == "Task";
                string operationName = Argument(operation, "Name") ??
                    (isAsync ? method.Identifier.Text.Substring(0, method.Identifier.Text.Length - "Async".Length) : method.Identifier.Text);
                return $"O|{operationName}|{(isAsync ? "async" : "sync")}";
            case FieldDeclarationSyntax field when field.Modifiers.Any(SyntaxKind.ConstKeyword):
                return "K|" + field.Declaration.Variables[0].Identifier.Text;
            case PropertyDeclarationSyntax or FieldDeclarationSyntax:
                break;
            default:
                return null;
        }

        if (Attribute(member, "DataMember") is { } dataMember)
        {
            return "DM|" + (Argument(dataMember, "Name") ?? Name(member));
        }

        var elements = Attributes(member, "XmlElement").ToList();
        if (elements.Count > 1 || (elements.Count == 1 && HasTypeOf(elements[0])))
        {
            return "C|" + Qualified(elements[0], "ElementName", Name(member));
        }

        if (elements.Count == 1)
        {
            return "E|" + Qualified(elements[0], "ElementName", Name(member));
        }

        if (Attribute(member, "XmlAttribute") is { } attribute)
        {
            return "A|" + Qualified(attribute, "AttributeName", Name(member));
        }

        if (Has(member, "XmlText"))
        {
            return "X";
        }

        if (Has(member, "XmlAnyElement"))
        {
            return "AE";
        }

        if (Has(member, "XmlAnyAttribute"))
        {
            return "AA";
        }

        if ((Attribute(member, "SoapHeader") ?? Attribute(member, "MessageHeader")) is { } header)
        {
            return "H|" + Qualified(header, "Name", Name(member));
        }

        if ((Attribute(member, "SoapBody") ?? Attribute(member, "MessageBodyMember")) is { } body)
        {
            return "B|" + Qualified(body, "Name", Name(member));
        }

        return null;
    }

    /// <summary>The key of an enum value: the XML value.</summary>
    public static string EnumMemberKey(EnumMemberDeclarationSyntax value) =>
        "V|" + (Attribute(value, "XmlEnum") is { } xmlEnum ? Argument(xmlEnum, null) ?? Argument(xmlEnum, "Name") ?? value.Identifier.Text
            : Attribute(value, "EnumMember") is { } enumMember ? Argument(enumMember, "Value") ?? value.Identifier.Text
            : value.Identifier.Text);
}
