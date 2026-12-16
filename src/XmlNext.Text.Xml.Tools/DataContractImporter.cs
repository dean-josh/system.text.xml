using System.CodeDom;
using System.Globalization;
using System.Runtime.Serialization;
using System.Xml;
using System.Xml.Schema;

namespace XmlNext.Text.Xml.Tools;

/// <summary>
/// Maps a compiled <see cref="XmlSchemaSet"/> to <c>[DataContract]</c> types (<see cref="XmlCodeGeneratorOptions.DataContract"/>),
/// with .NET's own <see cref="XsdDataContractImporter"/> (the importer of dotnet-svcutil and WCF): it decides whether the
/// schemas are data contracts and what their types are, and its CodeDOM output is written as dotnet-xmlgen's models.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Collections are <c>List&lt;T&gt;</c> and <c>Dictionary&lt;TKey, TValue&gt;</c> members where the schema's names
/// are the default ones, else <c>[CollectionDataContract]</c> classes that derive from them.</item>
/// <item>Members are auto-properties; reference types are nullable (data contracts write them as <c>nillable</c>).</item>
/// <item><c>IExtensibleDataObject</c> (<c>ExtensionData</c>) is left out: XmlNext.Text.Xml does not keep unknown members.</item>
/// <item>Schemas that are not data contracts, and data contracts that XmlNext.Text.Xml cannot read (<c>ISerializable</c>,
/// <c>IXmlSerializable</c>), give null: the caller generates XmlSerializer-style types instead, with a warning.</item>
/// </list>
/// </remarks>
internal static class DataContractImporter
{
    private static readonly HashSet<string> s_keptAttributes = new(StringComparer.Ordinal)
    {
        "DataContract", "DataMember", "CollectionDataContract", "EnumMember", "KnownType", "Flags",
    };

    private static readonly Dictionary<string, string> s_keywords = new(StringComparer.Ordinal)
    {
        ["System.String"] = "string", ["System.Object"] = "object", ["System.Boolean"] = "bool", ["System.Char"] = "char",
        ["System.SByte"] = "sbyte", ["System.Byte"] = "byte", ["System.Int16"] = "short", ["System.UInt16"] = "ushort",
        ["System.Int32"] = "int", ["System.UInt32"] = "uint", ["System.Int64"] = "long", ["System.UInt64"] = "ulong",
        ["System.Single"] = "float", ["System.Double"] = "double", ["System.Decimal"] = "decimal",
    };

    private static readonly HashSet<string> s_valueTypes = new(StringComparer.Ordinal)
    {
        "bool", "char", "sbyte", "byte", "short", "ushort", "int", "uint", "long", "ulong", "float", "double", "decimal",
        "System.DateTime", "System.DateTimeOffset", "System.TimeSpan", "System.Guid",
    };

    /// <summary>
    /// Type names the data contract code uses unqualified (System's, the attributes'), besides
    /// <see cref="Naming.ReservedTypeNames"/>: a generated type must not hide them.
    /// </summary>
    private static readonly string[] s_reservedTypeNames =
    [
        "Guid", "Uri", "Char", "Byte", "Int32", "Int64", "Decimal", "Double", "Single", "Boolean", "Flags", "FlagsAttribute",
        "DataContract", "DataContractAttribute", "DataMember", "DataMemberAttribute", "CollectionDataContract",
        "CollectionDataContractAttribute", "EnumMember", "EnumMemberAttribute", "KnownType", "KnownTypeAttribute",
    ];

    /// <summary>The data contract types of the schemas, or null (with a warning) when the schemas are not data contracts.</summary>
    public static DataContractTypes? TryImport(XmlSchemaSet schemas, XmlCodeGeneratorOptions options, List<string> warnings)
    {
        // The importer works on the set itself (a copy loses schemas that share a location, such as a WSDL's inline ones),
        // and adds the serialization schema to it: the schemas it added are removed afterwards, so the rest of the
        // generation sees the set as it was.
        XmlSchemaSet set = schemas;
        var before = new HashSet<XmlSchema>(set.Schemas().Cast<XmlSchema>(), ReferenceEqualityComparer.Instance);

        var importer = new XsdDataContractImporter(new CodeCompileUnit());
        var importOptions = new ImportOptions
        {
            GenerateInternal = options.Internal,
            GenerateSerializable = false,
            ImportXmlType = false,
            EnableDataBinding = false,
        };
        importOptions.Namespaces.Add("*", options.Namespace);
        Type? collection = options.CollectionType switch
        {
            XmlCollectionType.Array => null, // arrays: no referenced collection type
            XmlCollectionType.Collection => typeof(System.Collections.ObjectModel.Collection<>),
            XmlCollectionType.ObservableCollection => typeof(System.Collections.ObjectModel.ObservableCollection<>),
            _ => typeof(List<>),
        };
        if (collection is not null)
        {
            importOptions.ReferencedCollectionTypes.Add(collection);
        }

        importOptions.ReferencedCollectionTypes.Add(typeof(Dictionary<,>));
        importOptions.ReferencedTypes.Add(typeof(DateTimeOffset)); // not a generated copy of System's data contract
        importer.Options = importOptions;
        try
        {
            importer.Import(set);
        }
        catch (Exception ex) when (ex is InvalidDataContractException or ArgumentException)
        {
            warnings.Add(Fallback(ex.Message));
            return null;
        }
        finally
        {
            RemoveAddedSchemas(set, before);
        }

        // [assembly: ContractNamespace] the importer may add: generated files carry no assembly attributes, so each
        // contract gets its namespace explicitly.
        var contractNamespaces = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (CodeAttributeDeclaration attribute in importer.CodeCompileUnit.AssemblyCustomAttributes)
        {
            if (ShortName(attribute.Name) == "ContractNamespace" && attribute.Arguments.Count > 0 &&
                attribute.Arguments[0].Value is CodePrimitiveExpression { Value: string xmlNamespace })
            {
                contractNamespaces[StringArgument(attribute, "ClrNamespace") ?? string.Empty] = xmlNamespace;
            }
        }

        var declarations = new List<(CodeTypeDeclaration Declaration, string Name, string DefaultContractName)>();
        var defaultNamespaces = new Dictionary<CodeTypeDeclaration, string>(ReferenceEqualityComparer.Instance);
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        var taken = new HashSet<string>(Naming.ReservedTypeNames.Concat(s_reservedTypeNames), StringComparer.Ordinal);
        foreach (CodeNamespace ns in importer.CodeCompileUnit.Namespaces)
        {
            int first = declarations.Count;
            foreach (CodeTypeDeclaration declaration in ns.Types)
            {
                Collect(declaration, ns.Name, string.Empty, string.Empty, string.Empty, declarations, names, taken);
            }

            string defaultNamespace = contractNamespaces.TryGetValue(ns.Name, out string? mapped) ? mapped : "http://schemas.datacontract.org/2004/07/" + ns.Name;
            for (int i = first; i < declarations.Count; i++)
            {
                defaultNamespaces[declarations[i].Declaration] = defaultNamespace;
            }
        }

        var map = new TypeMap(names);
        var models = new Dictionary<CodeTypeDeclaration, TypeModel>(ReferenceEqualityComparer.Instance);
        foreach ((CodeTypeDeclaration declaration, string name, _) in declarations)
        {
            if (Unsupported(declaration) is { } reason)
            {
                warnings.Add(Fallback($"{declaration.Name} {reason}"));
                return null;
            }

            var model = new TypeModel(name, declaration.IsEnum);
            models[declaration] = model;
            if (declaration.IsEnum)
            {
                map.Enums.Add(name);
            }
        }

        var result = new List<TypeModel>();
        var contracts = new Dictionary<XmlQualifiedName, TypeModel>();
        foreach ((CodeTypeDeclaration declaration, string name, string defaultContractName) in declarations)
        {
            TypeModel model = models[declaration];
            XmlQualifiedName? contract = ContractName(declaration, defaultContractName, defaultNamespaces[declaration]);
            if (contract is not null)
            {
                model.XmlNamespace = contract.Namespace;
                model.CSharpNamespace = options.CSharpNamespaceFor(contract.Namespace);
                contracts.TryAdd(contract, model);
            }

            XmlSchemaType? schemaType = contract is null ? null : set.GlobalTypes[contract] as XmlSchemaType;
            model.Documentation = XsdImporter.Documentation(schemaType);
            if (declaration.IsStruct)
            {
                warnings.Add($"{name} is a value type in the schema (ser:IsValueType); it was generated as a class.");
            }

            // The contract's name and namespace are explicit: they stay what they are when the type is renamed (here, for a
            // reserved name or a nested type; or later in the code), and the generated files carry no [assembly: ContractNamespace].
            foreach (CodeAttributeDeclaration attribute in declaration.CustomAttributes)
            {
                bool isContract = contract is not null && ShortName(attribute.Name) is "DataContract" or "CollectionDataContract";
                if (Attribute(attribute, map, isContract ? [("Name", contract!.Name), ("Namespace", contract.Namespace)] : []) is { } text)
                {
                    model.Attributes.Add(text);
                }
            }

            foreach (CodeTypeReference baseType in declaration.BaseTypes)
            {
                string baseName = baseType.BaseType;
                if (baseName is "System.Object" or "System.Enum" or "System.Int32" or "System.Runtime.Serialization.IExtensibleDataObject")
                {
                    continue;
                }

                string written = map.TypeName(baseType);
                if (models.Values.FirstOrDefault(m => m.Name == written && !m.IsEnum) is { } baseModel)
                {
                    model.Base = baseModel;
                }
                else
                {
                    model.BaseTypeName = written;
                }
            }

            if (declaration.IsEnum)
            {
                AddEnumValues(model, declaration, schemaType, map);
            }
            else
            {
                AddMembers(model, declaration, schemaType as XmlSchemaComplexType, map);
            }

            result.Add(model);
        }

        if (result.Count == 0)
        {
            warnings.Add(Fallback("they have no data contract types"));
            return null;
        }

        return new DataContractTypes(set, importer, map, options, taken, result, contracts);
    }

    private static void RemoveAddedSchemas(XmlSchemaSet set, HashSet<XmlSchema> before)
    {
        var added = set.Schemas().Cast<XmlSchema>().Where(s => !before.Contains(s)).ToList();
        foreach (XmlSchema schema in added)
        {
            set.Remove(schema);
        }

        if (added.Count > 0 || !set.IsCompiled)
        {
            set.Compile();
        }
    }

    private static string Fallback(string reason) =>
        $"The schemas are not data contracts that XmlNext.Text.Xml can read ({reason.TrimEnd('.')}); XmlSerializer-style types were generated instead." +
        (Environment.Version.Major < 11 && reason.Contains("dictionary", StringComparison.OrdinalIgnoreCase)
            ? " .NET 10's data contract importer rejects dictionary schemas that .NET 11's accepts: run dotnet-xmlgen on .NET 11."
            : string.Empty);

    /// <summary>Why XmlNext.Text.Xml cannot use the type, or null.</summary>
    private static string? Unsupported(CodeTypeDeclaration declaration)
    {
        foreach (CodeTypeReference baseType in declaration.BaseTypes)
        {
            switch (baseType.BaseType)
            {
                case "System.Runtime.Serialization.ISerializable":
                    return "is ISerializable";
                case "System.Xml.Serialization.IXmlSerializable":
                    return "is IXmlSerializable";
            }
        }

        return null;
    }

    /// <summary>
    /// Adds a declaration and its nested ones (written as top-level types: <c>OuterInner</c>). The default contract name
    /// is the one the CLR name gives (<c>Outer.Inner</c> for a nested type); a type whose written name differs gets it
    /// as its explicit name.
    /// </summary>
    private static void Collect(
        CodeTypeDeclaration declaration, string ns, string outerFullName, string outerName, string outerContractName,
        List<(CodeTypeDeclaration, string, string)> declarations, Dictionary<string, string> names, HashSet<string> taken)
    {
        string fullName = outerFullName.Length == 0 ? (ns.Length == 0 ? declaration.Name : ns + "." + declaration.Name) : outerFullName + "." + declaration.Name;
        string contractName = outerContractName.Length == 0 ? declaration.Name : outerContractName + "." + declaration.Name;
        string name = Naming.Unique(Naming.Escape(outerName.TrimStart('@') + declaration.Name), taken);
        names[fullName] = name;
        if (outerFullName.Length > 0)
        {
            names[outerFullName + "+" + declaration.Name] = name;
        }

        declarations.Add((declaration, name, contractName));
        foreach (CodeTypeMember member in declaration.Members)
        {
            if (member is CodeTypeDeclaration nested)
            {
                Collect(nested, ns, fullName, name, contractName, declarations, names, taken);
            }
        }
    }

    /// <summary>The data contract name of a type, from its <c>[DataContract]</c> or <c>[CollectionDataContract]</c>.</summary>
    private static XmlQualifiedName? ContractName(CodeTypeDeclaration declaration, string defaultName, string defaultNamespace)
    {
        foreach (CodeAttributeDeclaration attribute in declaration.CustomAttributes)
        {
            string name = ShortName(attribute.Name);
            if (name is "DataContract" or "CollectionDataContract")
            {
                return new XmlQualifiedName(StringArgument(attribute, "Name") ?? defaultName, StringArgument(attribute, "Namespace") ?? defaultNamespace);
            }
        }

        return null;
    }

    private static void AddMembers(TypeModel model, CodeTypeDeclaration declaration, XmlSchemaComplexType? schemaType, TypeMap map)
    {
        foreach (CodeTypeMember member in declaration.Members)
        {
            CodeTypeReference? type = member switch
            {
                CodeMemberProperty codeProperty => codeProperty.Type,
                CodeMemberField field when (field.Attributes & MemberAttributes.AccessMask) == MemberAttributes.Public => field.Type,
                _ => null,
            };

            CodeAttributeDeclaration? dataMember = member.CustomAttributes.Cast<CodeAttributeDeclaration>().FirstOrDefault(a => ShortName(a.Name) == "DataMember");
            if (type is null || dataMember is null || type.BaseType == "System.Runtime.Serialization.ExtensionDataObject")
            {
                continue;
            }

            string written = map.TypeName(type);
            if (!map.IsValueType(type))
            {
                written += "?";
            }

            // The member name is explicit, so renaming the property keeps the mapping.
            string memberName = StringArgument(dataMember, "Name") ?? member.Name;
            var property = new PropertyModel(Naming.Escape(member.Name), written);
            foreach (CodeAttributeDeclaration attribute in member.CustomAttributes)
            {
                if (Attribute(attribute, map, ReferenceEquals(attribute, dataMember) ? [("Name", memberName)] : []) is { } text)
                {
                    property.Attributes.Add(text);
                }
            }

            property.Documentation = XsdImporter.Documentation(FindElement(schemaType?.ContentTypeParticle, memberName));
            model.MemberNames.Add(property.Name);
            model.Properties.Add(property);
        }
    }

    private static XmlSchemaElement? FindElement(XmlSchemaParticle? particle, string name)
    {
        switch (particle)
        {
            case XmlSchemaElement element when element.QualifiedName.Name == name:
                return element;
            case XmlSchemaGroupBase group:
                foreach (XmlSchemaObject item in group.Items)
                {
                    if (FindElement(item as XmlSchemaParticle, name) is { } found)
                    {
                        return found;
                    }
                }

                break;
        }

        return null;
    }

    private static void AddEnumValues(TypeModel model, CodeTypeDeclaration declaration, XmlSchemaType? schemaType, TypeMap map)
    {
        var facets = new Dictionary<string, XmlSchemaEnumerationFacet>(StringComparer.Ordinal);
        bool isList = false;
        if (schemaType is XmlSchemaSimpleType { Content: XmlSchemaSimpleTypeRestriction restriction })
        {
            foreach (XmlSchemaObject facet in restriction.Facets)
            {
                if (facet is XmlSchemaEnumerationFacet { Value: { } value } enumeration)
                {
                    facets.TryAdd(value, enumeration);
                }
            }
        }
        else if (schemaType is XmlSchemaSimpleType { Content: XmlSchemaSimpleTypeList { ItemType: XmlSchemaSimpleType { Content: XmlSchemaSimpleTypeRestriction items } } })
        {
            // [Flags] enums: a list of an enumeration.
            isList = true;
            foreach (XmlSchemaObject facet in items.Facets)
            {
                if (facet is XmlSchemaEnumerationFacet { Value: { } value } enumeration)
                {
                    facets.TryAdd(value, enumeration);
                }
            }
        }

        // The .NET importer does not mark the enums of lists [Flags] (DataContractSerializer writes and reads them as lists).
        if (isList && !model.Attributes.Contains("Flags"))
        {
            model.Attributes.Insert(0, "Flags");
        }

        foreach (CodeTypeMember member in declaration.Members)
        {
            if (member is not CodeMemberField field)
            {
                continue;
            }

            var value = new EnumValueModel(Naming.Escape(field.Name), null)
            {
                Value = field.InitExpression switch
                {
                    CodePrimitiveExpression { Value: { } number } => Convert.ToString(number, CultureInfo.InvariantCulture),
                    CodeSnippetExpression snippet => snippet.Value, // ulong values
                    _ => null,
                },
            };

            // The XML value is explicit, so renaming the C# value keeps it.
            string xmlValue = field.Name;
            foreach (CodeAttributeDeclaration attribute in field.CustomAttributes)
            {
                bool isEnumMember = ShortName(attribute.Name) == "EnumMember";
                if (isEnumMember && StringArgument(attribute, "Value") is { } explicitValue)
                {
                    xmlValue = explicitValue;
                }

                if (Attribute(attribute, map, isEnumMember ? [("Value", xmlValue)] : []) is { } text)
                {
                    value.Attributes.Add(text);
                }
            }

            value.Documentation = facets.TryGetValue(xmlValue, out XmlSchemaEnumerationFacet? documented) ? XsdImporter.Documentation(documented) : null;
            model.Values.Add(value);
        }
    }

    /// <summary>
    /// An attribute as written (without brackets), or null for the CodeDOM attributes dotnet-xmlgen leaves out; the
    /// <paramref name="required"/> named string arguments it does not have come first.
    /// </summary>
    private static string? Attribute(CodeAttributeDeclaration attribute, TypeMap map, (string Name, string Value)[] required)
    {
        string name = ShortName(attribute.Name);
        if (!s_keptAttributes.Contains(name))
        {
            return null;
        }

        var arguments = new List<string>();
        foreach ((string argumentName, string value) in required)
        {
            if (StringArgument(attribute, argumentName) is null)
            {
                arguments.Add($"{argumentName} = {Naming.Literal(value)}");
            }
        }

        foreach (CodeAttributeArgument argument in attribute.Arguments)
        {
            string value = Expression(argument.Value, map);
            arguments.Add(string.IsNullOrEmpty(argument.Name) ? value : $"{argument.Name} = {value}");
        }

        return arguments.Count == 0 ? name : $"{name}({string.Join(", ", arguments)})";
    }

    private static string Expression(CodeExpression expression, TypeMap map) => expression switch
    {
        CodePrimitiveExpression { Value: null } => "null",
        CodePrimitiveExpression { Value: string text } => Naming.Literal(text),
        CodePrimitiveExpression { Value: bool flag } => flag ? "true" : "false",
        CodePrimitiveExpression { Value: { } number } => Convert.ToString(number, CultureInfo.InvariantCulture)!,
        CodeTypeOfExpression typeOf => $"typeof({map.TypeName(typeOf.Type)})",
        _ => throw new XmlCodeGenerationException($"Unexpected attribute argument {expression.GetType().Name} from the data contract importer."),
    };

    private static string? StringArgument(CodeAttributeDeclaration attribute, string name)
    {
        foreach (CodeAttributeArgument argument in attribute.Arguments)
        {
            if (argument.Name == name && argument.Value is CodePrimitiveExpression { Value: string value })
            {
                return value;
            }
        }

        return null;
    }

    /// <summary><c>System.Runtime.Serialization.DataContractAttribute</c> → <c>DataContract</c>.</summary>
    private static string ShortName(string name)
    {
        name = name.Substring(name.LastIndexOf('.') + 1);
        return name.EndsWith("Attribute", StringComparison.Ordinal) && name.Length > "Attribute".Length ? name.Substring(0, name.Length - "Attribute".Length) : name;
    }

    /// <summary>Writes CodeDOM type references as C# (generated types by their names, others in full).</summary>
    internal sealed class TypeMap(Dictionary<string, string> names)
    {
        public HashSet<string> Enums { get; } = new(StringComparer.Ordinal);

        public bool IsValueType(CodeTypeReference type) =>
            type.ArrayRank == 0 && (type.BaseType == "System.Nullable`1" || s_valueTypes.Contains(Keyword(type.BaseType)) ||
                (names.TryGetValue(type.BaseType, out string? name) && Enums.Contains(name)));

        public string TypeName(CodeTypeReference type)
        {
            if (type.ArrayRank > 0 && type.ArrayElementType is { } element)
            {
                return TypeName(element) + "[" + new string(',', type.ArrayRank - 1) + "]";
            }

            string baseType = type.BaseType;
            if (baseType == "System.Nullable`1" && type.TypeArguments.Count == 1)
            {
                return TypeName(type.TypeArguments[0]) + "?";
            }

            if (names.TryGetValue(baseType, out string? generated))
            {
                return generated;
            }

            string keyword = Keyword(baseType);
            if (keyword != baseType)
            {
                return keyword;
            }

            int tick = baseType.IndexOf('`');
            string plain = (tick < 0 ? baseType : baseType.Substring(0, tick)).Replace('+', '.');
            string written = plain.StartsWith("System.Collections.Generic.", StringComparison.Ordinal) && plain.IndexOf('.', "System.Collections.Generic.".Length) < 0
                ? plain.Substring("System.Collections.Generic.".Length)
                : plain.StartsWith("System.", StringComparison.Ordinal) && plain.IndexOf('.', "System.".Length) < 0
                    ? plain.Substring("System.".Length)
                    : "global::" + plain;
            if (type.TypeArguments.Count > 0)
            {
                written += "<" + string.Join(", ", type.TypeArguments.Cast<CodeTypeReference>().Select(TypeName)) + ">";
            }

            return written;
        }

        private static string Keyword(string baseType) => s_keywords.TryGetValue(baseType, out string? keyword) ? keyword : baseType;
    }
}

/// <summary>
/// The data contract types of a schema set, and the lookups the WSDL import needs (<see cref="IWsdlTypeSource"/>): the .NET
/// type of a global type or element as the data contract importer maps it.
/// </summary>
internal sealed class DataContractTypes : IWsdlTypeSource
{
    private readonly XmlSchemaSet _set;
    private readonly XsdDataContractImporter _importer;
    private readonly DataContractImporter.TypeMap _map;
    private readonly List<TypeModel> _types;
    private readonly Dictionary<XmlQualifiedName, TypeModel> _contracts;
    private readonly List<TypeModel> _extra = [];
    private readonly HashSet<TypeModel> _removed = new(ReferenceEqualityComparer.Instance);

    internal DataContractTypes(XmlSchemaSet set, XsdDataContractImporter importer, DataContractImporter.TypeMap map, XmlCodeGeneratorOptions options,
        HashSet<string> typeNames, List<TypeModel> types, Dictionary<XmlQualifiedName, TypeModel> contracts)
    {
        _set = set;
        _importer = importer;
        _map = map;
        Options = options;
        TypeNames = typeNames;
        _types = types;
        _contracts = contracts;
    }

    public XmlCodeGeneratorOptions Options { get; }

    public HashSet<string> TypeNames { get; }

    /// <summary>The schema set the types were imported from (with the serialization schema).</summary>
    public XmlSchemaSet Schemas => _set;

    public void AddType(TypeModel model) => _extra.Add(model);

    public TypeRef? GlobalType(XmlQualifiedName name) => Reference(() => _importer.GetCodeTypeReference(name));

    public TypeRef? GlobalElementType(XmlQualifiedName name, out XmlSchemaElement? element)
    {
        element = _set.GlobalElements[name] as XmlSchemaElement;
        return element is null ? null : ElementType(element);
    }

    /// <summary>The .NET type of an element with a named type, or a global element (null for a local anonymous type).</summary>
    public TypeRef? ElementType(XmlSchemaElement element)
    {
        // A local anonymous type has no contract of its own; an anonymous global element named like a global type gets a
        // renamed contract (Name1), which its name does not find.
        if (element.SchemaTypeName.IsEmpty && (element.Parent is not XmlSchema || _set.GlobalTypes.Contains(element.QualifiedName)))
        {
            return null;
        }

        XmlQualifiedName typeName = element.SchemaTypeName.IsEmpty ? element.QualifiedName : element.SchemaTypeName;
        return Reference(() => _importer.GetCodeTypeReference(typeName, element));
    }

    /// <summary>
    /// Leaves out the types of operations' wrapper elements, whose children became parameters, unless a type the WSDL import
    /// added (a message contract of another operation, a fault) still uses them.
    /// </summary>
    public void RemoveUnusedContracts(IEnumerable<XmlQualifiedName> names)
    {
        foreach (XmlQualifiedName name in names)
        {
            if (!_contracts.TryGetValue(name, out TypeModel? model))
            {
                continue;
            }

            var reference = new System.Text.RegularExpressions.Regex($@"(?<![\w""]){System.Text.RegularExpressions.Regex.Escape(model.Name)}(?![\w""])");
            bool used = _extra.Any(t =>
                t.Properties.Any(p => reference.IsMatch(p.Type)) ||
                t.Methods.Any(m => reference.IsMatch(m.ReturnType) || m.Parameters.Any(reference.IsMatch) || m.Attributes.Any(a => a.Contains($"typeof({model.Name})", StringComparison.Ordinal))));
            if (!used)
            {
                _removed.Add(model);
            }
        }
    }

    /// <summary>The generated types: the data contracts, then the types the WSDL import added.</summary>
    public List<TypeModel> Complete() => [.. _types.Where(t => !_removed.Contains(t)), .. _extra];

    private TypeRef? Reference(Func<CodeTypeReference> get)
    {
        try
        {
            CodeTypeReference type = get();
            return new TypeRef(_map.TypeName(type), _map.IsValueType(type));
        }
        catch (Exception ex) when (ex is InvalidDataContractException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }
}
