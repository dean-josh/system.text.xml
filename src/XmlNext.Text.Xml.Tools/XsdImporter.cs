using System.Globalization;
using System.Xml;
using System.Xml.Schema;

namespace XmlNext.Text.Xml.Tools;

/// <summary>
/// Maps a compiled <see cref="XmlSchemaSet"/> to generated types, with the XmlNext.Text.Xml conventions: optional values
/// are nullable, repeated elements are <c>List&lt;T&gt;</c>, names are PascalCase with the XML names in the attributes.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Named complex types and anonymous complex types become classes; extension becomes inheritance (with
/// <c>[XmlInclude]</c> on the base), simple content becomes an <c>[XmlText]</c> <c>Value</c>.</item>
/// <item>Simple types with enumerations of a string type become enums; other simple types map to their built-in type
/// (with <c>DataType</c> where the .NET type alone does not say it).</item>
/// <item>A choice becomes one member with an <c>[XmlElement(name, typeof(T))]</c> per option, and a choice identifier
/// enum when two options have the same .NET type.</item>
/// <item>A global element whose type is used by no other global element puts <c>[XmlRoot]</c> on that type.</item>
/// </list>
/// </remarks>
internal sealed class XsdImporter : IWsdlTypeSource
{
    private static readonly XmlQualifiedName s_anyType = new("anyType", XmlSchema.Namespace);

    private readonly XmlSchemaSet _set;
    private readonly XmlCodeGeneratorOptions _options;

    /// <summary>The options (WSDL import reads <see cref="XmlCodeGeneratorOptions.Wcf"/>).</summary>
    public XmlCodeGeneratorOptions Options => _options;
    private readonly List<string> _warnings;

    private readonly Dictionary<XmlQualifiedName, TypeModel> _namedComplex = [];
    private readonly Dictionary<XmlSchemaType, TypeModel> _anonymousComplex = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<XmlQualifiedName, TypeRef> _namedSimple = [];
    private readonly Dictionary<XmlSchemaType, TypeRef> _anonymousSimple = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<TypeModel, XmlSchemaComplexType> _pending = [];
    private readonly Dictionary<TypeModel, List<XmlSchemaElement>> _rootCandidates = [];
    private readonly Dictionary<XmlQualifiedName, XmlSchemaAttributeGroup> _attributeGroups = [];
    private readonly Dictionary<XmlQualifiedName, XmlSchemaGroup> _groups = [];
    private readonly Dictionary<XmlQualifiedName, List<XmlSchemaElement>> _substitutes = new();
    private readonly List<TypeModel> _types = [];
    private readonly List<TypeModel> _extra = [];
    private readonly HashSet<string> _typeNames = new(Naming.ReservedTypeNames, StringComparer.Ordinal);
    private bool _explicitEmptyNamespace;

    private readonly ReferencedTypes _references;

    public XsdImporter(XmlSchemaSet set, XmlCodeGeneratorOptions options, List<string> warnings, ReferencedTypes? references = null)
    {
        _set = set;
        _options = options;
        _warnings = warnings;
        _references = references ?? ReferencedTypes.Empty;
    }

    /// <summary>The generated types, in a stable order: global declarations in schema order, then the types they use.</summary>
    public List<TypeModel> Import()
    {
        ImportDeclarations();
        return Complete();
    }

    /// <summary>The names of the generated types so far (types added by a caller must not repeat them).</summary>
    public HashSet<string> TypeNames => _typeNames;

    /// <summary>Adds a type made by a caller (message contracts, service contracts) after the schema types.</summary>
    public void AddType(TypeModel model) => _extra.Add(model);

    /// <summary>The .NET type of a global element (a WSDL message part <c>element=</c>), or null when it is not declared.</summary>
    public TypeRef? GlobalElementType(XmlQualifiedName name, out XmlSchemaElement? element)
    {
        element = _set.GlobalElements[name] as XmlSchemaElement;
        return element is null ? null : ElementType(element, name);
    }

    /// <summary>The .NET type of a global or built-in type (a WSDL message part <c>type=</c>), or null when it is not declared.</summary>
    public TypeRef? GlobalType(XmlQualifiedName name)
    {
        XmlSchemaType? type = _set.GlobalTypes[name] as XmlSchemaType
            ?? (name.Namespace == XmlSchema.Namespace ? (XmlSchemaType?)XmlSchemaType.GetBuiltInSimpleType(name) ?? XmlSchemaType.GetBuiltInComplexType(name) : null);
        return type switch
        {
            XmlSchemaComplexType complex => IsAnyType(complex) ? TypeRef.Object : TypeRef.Class(GetComplexType(complex, Naming.ToIdentifier(name.Name), null)),
            XmlSchemaSimpleType simple => MapSimple(simple, Naming.ToIdentifier(name.Name), forAttribute: false),
            _ => null,
        };
    }

    /// <summary>Fills the classes (also those the caller's lookups created) and assigns the roots.</summary>
    public List<TypeModel> Complete()
    {
        while (_pending.Count > 0)
        {
            TypeModel next = _types.First(t => _pending.ContainsKey(t));
            Fill(next);
        }

        AssignRoots();
        return [.. _types, .. _extra];
    }

    /// <summary>Creates the types of the global declarations (classes are filled by <see cref="Complete"/>).</summary>
    public void ImportDeclarations()
    {
        List<XmlSchema> schemas = AllSchemas();
        var namespaces = new HashSet<string>(StringComparer.Ordinal);
        foreach (XmlSchema schema in schemas)
        {
            namespaces.Add(schema.TargetNamespace ?? string.Empty);
            foreach (XmlSchemaAttributeGroup group in schema.AttributeGroups.Values)
            {
                _attributeGroups.TryAdd(QualifiedName(group.Name ?? string.Empty, schema), group);
            }

            foreach (XmlSchemaGroup group in schema.Groups.Values)
            {
                _groups.TryAdd(QualifiedName(group.Name ?? string.Empty, schema), group);
            }
        }

        // Without a namespace, a type's members inherit the namespace of the parent element: when the schemas mix
        // namespaces, the types without one say so (Namespace = "").
        _explicitEmptyNamespace = namespaces.Count > 1 && namespaces.Contains(string.Empty);

        // Global elements first (their anonymous types take the element's name), then the named types in schema order.
        var globalElements = new List<XmlSchemaElement>();
        foreach (XmlSchema schema in schemas)
        {
            foreach (XmlSchemaObject item in schema.Items)
            {
                if (item is XmlSchemaElement { Name: not null } element &&
                    _set.GlobalElements[QualifiedName(element.Name, schema)] is XmlSchemaElement compiled && !globalElements.Contains(compiled))
                {
                    globalElements.Add(compiled);
                }
            }
        }

        foreach (XmlSchemaElement element in Leftovers(globalElements, _set.GlobalElements))
        {
            globalElements.Add(element);
        }

        // Substitution groups: head → its direct members (in schema order).
        foreach (XmlSchemaElement element in globalElements)
        {
            if (!element.SubstitutionGroup.IsEmpty)
            {
                if (!_substitutes.TryGetValue(element.SubstitutionGroup, out List<XmlSchemaElement>? members))
                {
                    _substitutes[element.SubstitutionGroup] = members = [];
                }

                members.Add(element);
            }
        }

        foreach (XmlSchemaElement element in globalElements)
        {
            ImportGlobalElement(element);
        }

        var globalTypes = new List<XmlSchemaType>();
        foreach (XmlSchema schema in schemas)
        {
            foreach (XmlSchemaObject item in schema.Items)
            {
                if (item is XmlSchemaType { Name: not null } type &&
                    _set.GlobalTypes[QualifiedName(type.Name, schema)] is XmlSchemaType compiled && !globalTypes.Contains(compiled))
                {
                    globalTypes.Add(compiled);
                }
            }
        }

        foreach (XmlSchemaType type in Leftovers(globalTypes, _set.GlobalTypes))
        {
            globalTypes.Add(type);
        }

        foreach (XmlSchemaType type in globalTypes)
        {
            if (type is XmlSchemaComplexType complex)
            {
                GetComplexType(complex, string.Empty, null);
            }
            else if (type is XmlSchemaSimpleType simple)
            {
                MapSimple(simple, string.Empty, forAttribute: false);
            }
        }

    }

    // ------------------------------------------------------------------ schemas

    private List<XmlSchema> AllSchemas()
    {
        var result = new List<XmlSchema>();
        foreach (XmlSchema schema in _set.Schemas())
        {
            Add(schema);
        }

        return result;

        void Add(XmlSchema schema)
        {
            if (result.Contains(schema))
            {
                return;
            }

            result.Add(schema);
            foreach (XmlSchemaObject external in schema.Includes)
            {
                if (external is XmlSchemaExternal { Schema: { } included })
                {
                    Add(included);
                }
            }
        }
    }

    private static XmlQualifiedName QualifiedName(string name, XmlSchema schema) => new(name, schema.TargetNamespace ?? string.Empty);

    /// <summary>The compiled global declarations not found through the schemas' items, sorted by name (a stable order).</summary>
    private static IEnumerable<T> Leftovers<T>(List<T> seen, XmlSchemaObjectTable table)
        where T : XmlSchemaObject
    {
        var rest = new List<(XmlQualifiedName Name, T Value)>();
        foreach (XmlQualifiedName name in table.Names)
        {
            if (table[name] is T value && !seen.Contains(value) && name.Namespace != XmlSchema.Namespace)
            {
                rest.Add((name, value));
            }
        }

        return rest.OrderBy(r => r.Name.Namespace, StringComparer.Ordinal).ThenBy(r => r.Name.Name, StringComparer.Ordinal).Select(r => r.Value);
    }

    /// <summary>The target namespace of the schema that declares <paramref name="item"/>.</summary>
    private static string? TargetNamespaceOf(XmlSchemaObject item)
    {
        for (XmlSchemaObject? current = item; current is not null; current = current.Parent)
        {
            if (current is XmlSchema schema)
            {
                return schema.TargetNamespace ?? string.Empty;
            }
        }

        return null;
    }

    private static bool IsAnyType(XmlSchemaType? type) => type is null || type.QualifiedName == s_anyType;

    private void Warn(XmlSchemaObject? item, string message)
    {
        string where = item is { SourceUri: { Length: > 0 } uri } ? $"{Path.GetFileName(uri)}({item.LineNumber},{item.LinePosition}): " : string.Empty;
        _warnings.Add(where + message);
    }

    // ------------------------------------------------------------------ global elements and roots

    private void ImportGlobalElement(XmlSchemaElement element)
    {
        XmlSchemaType? type = element.ElementSchemaType;
        if (type is XmlSchemaComplexType complex && !IsAnyType(complex))
        {
            TypeModel model = GetComplexType(complex, Naming.ToIdentifier(element.QualifiedName.Name), element);
            if (!_rootCandidates.TryGetValue(model, out List<XmlSchemaElement>? list))
            {
                _rootCandidates[model] = list = [];
            }

            list.Add(element);
            return;
        }

        // A global element of a simple type (or xs:anyType) has no class of its own: it is used through the members and
        // message parts that refer to it.
        if (type is XmlSchemaSimpleType simple)
        {
            MapSimple(simple, Naming.ToIdentifier(element.QualifiedName.Name), forAttribute: false); // generates its enum, if any
        }
    }

    private void AssignRoots()
    {
        foreach ((TypeModel model, List<XmlSchemaElement> elements) in _rootCandidates)
        {
            XmlSchemaElement? root = elements.Count == 1 ? elements[0] : null;
            if (root is null)
            {
                Warn(elements[0], $"The type '{model.Name}' is the type of {elements.Count} global elements ({string.Join(", ", elements.Select(e => e.QualifiedName.Name))}); no [XmlRoot] is generated for it.");
                continue;
            }

            XmlQualifiedName name = root.QualifiedName;
            model.RootAttribute = name.Namespace.Length > 0 || _explicitEmptyNamespace
                ? $"XmlRoot({Naming.Literal(name.Name)}, Namespace = {Naming.Literal(name.Namespace)})"
                : $"XmlRoot({Naming.Literal(name.Name)})";
        }
    }

    // ------------------------------------------------------------------ complex types

    /// <summary>The class of a complex type, created (and queued for filling) on first use.</summary>
    private TypeModel GetComplexType(XmlSchemaComplexType type, string suggestedName, XmlSchemaElement? element)
    {
        bool anonymous = type.QualifiedName.IsEmpty;
        if (anonymous ? _anonymousComplex.TryGetValue(type, out TypeModel? existing) : _namedComplex.TryGetValue(type.QualifiedName, out existing))
        {
            return existing;
        }

        if (!anonymous && _references.Find(type.QualifiedName) is { IsEnum: false } referenced)
        {
            _namedComplex[type.QualifiedName] = referenced; // a referenced assembly's class: used, not generated
            return referenced;
        }

        string name = anonymous ? (suggestedName.Length > 0 ? suggestedName : "AnonymousType") : Naming.ToIdentifier(type.QualifiedName.Name);
        var model = new TypeModel(Naming.Unique(name, _typeNames), isEnum: false)
        {
            XmlNamespace = anonymous ? TargetNamespaceOf(type) ?? element?.QualifiedName.Namespace ?? string.Empty : type.QualifiedName.Namespace,
            IsAbstract = type.IsAbstract,
            Documentation = Documentation(type) ?? Documentation(element),
        };
        model.CSharpNamespace = _options.CSharpNamespaceFor(model.XmlNamespace);

        string ns = model.XmlNamespace.Length > 0 || _explicitEmptyNamespace ? $", Namespace = {Naming.Literal(model.XmlNamespace)}" : string.Empty;
        model.Attributes.Add(anonymous
            ? $"XmlType(AnonymousType = true{ns})"
            : $"XmlType({Naming.Literal(type.QualifiedName.Name)}{ns})");

        if (anonymous)
        {
            _anonymousComplex[type] = model;
        }
        else
        {
            _namedComplex[type.QualifiedName] = model;
        }

        _types.Add(model);
        _pending[model] = type;
        return model;
    }

    private void Fill(TypeModel model)
    {
        XmlSchemaComplexType type = _pending[model];
        _pending.Remove(model);

        XmlSchemaParticle? particle = null;
        XmlSchemaObjectCollection? attributes = null;
        XmlSchemaComplexType? baseType = null;
        XmlSchemaSimpleType? textType = null;

        switch (type.ContentModel)
        {
            case XmlSchemaSimpleContent { Content: XmlSchemaSimpleContentExtension extension }:
                attributes = extension.Attributes;
                if (type.BaseXmlSchemaType is XmlSchemaComplexType complexBase && !IsAnyType(complexBase))
                {
                    baseType = complexBase;
                }
                else
                {
                    textType = type.BaseXmlSchemaType as XmlSchemaSimpleType;
                }

                break;
            case XmlSchemaSimpleContent { Content: XmlSchemaSimpleContentRestriction restriction }:
                attributes = restriction.Attributes;
                baseType = type.BaseXmlSchemaType as XmlSchemaComplexType;
                break;
            case XmlSchemaComplexContent { Content: XmlSchemaComplexContentExtension extension }:
                baseType = IsAnyType(type.BaseXmlSchemaType) ? null : type.BaseXmlSchemaType as XmlSchemaComplexType;
                particle = extension.Particle;
                attributes = extension.Attributes;
                break;
            case XmlSchemaComplexContent { Content: XmlSchemaComplexContentRestriction restriction }:
                if (IsAnyType(type.BaseXmlSchemaType))
                {
                    particle = restriction.Particle; // a restriction of anyType: a plain content model
                }
                else
                {
                    baseType = type.BaseXmlSchemaType as XmlSchemaComplexType; // the base's members, restricted
                }

                attributes = restriction.Attributes;
                break;
            default:
                particle = type.Particle;
                attributes = type.Attributes;
                break;
        }

        model.MemberNames.Add(model.Name);
        if (baseType is not null)
        {
            TypeModel baseModel = GetComplexType(baseType, string.Empty, null);
            if (_pending.ContainsKey(baseModel))
            {
                Fill(baseModel); // its member names first
            }

            model.Base = baseModel;
            baseModel.Derived.Add(model);
            if (baseModel.IsExternal)
            {
                Warn(type, $"The class '{model.Name}' derives from {baseModel.Name} of a referenced assembly; for xsi:type, that class needs [XmlInclude(typeof({model.Name}))].");
            }
            model.MemberNames.UnionWith(baseModel.MemberNames);
            model.HasAnyElement = baseModel.HasAnyElement;
        }

        // Attributes, in declaration order (attribute groups expanded); those of the base type are inherited.
        if (attributes is not null)
        {
            var declared = new List<XmlSchemaAttribute>();
            CollectAttributes(attributes, declared, []);
            foreach (XmlSchemaAttribute declaration in declared)
            {
                XmlQualifiedName name = declaration.RefName.IsEmpty ? declaration.QualifiedName : declaration.RefName;
                if (baseType is not null && baseType.AttributeUses.Contains(name))
                {
                    continue;
                }

                XmlSchemaAttribute attribute = type.AttributeUses[name] as XmlSchemaAttribute ?? declaration;
                if (attribute.Use == XmlSchemaUse.Prohibited)
                {
                    continue;
                }

                AddAttribute(model, attribute, name);
            }
        }

        if (particle is not null)
        {
            AddParticle(model, particle, repeated: false, optional: false);
        }

        if (textType is not null)
        {
            AddText(model, textType);
        }
        else if (type.IsMixed && baseType is null)
        {
            AddProperty(model, Naming.Unique("Text", model.MemberNames), "string[]?", ["XmlText"], null, null);
        }

        if (type.AttributeWildcard is not null && (baseType is null || baseType.AttributeWildcard is null))
        {
            // System.Xml's XmlAttribute keeps each attribute's namespace (a dictionary would keep only the prefixed name).
            AddProperty(model, Naming.Unique("AnyAttributes", model.MemberNames), "global::System.Xml.XmlAttribute[]?", ["XmlAnyAttribute"], null, null);
        }
    }

    private void CollectAttributes(XmlSchemaObjectCollection items, List<XmlSchemaAttribute> result, HashSet<XmlQualifiedName> visitedGroups)
    {
        foreach (XmlSchemaObject item in items)
        {
            switch (item)
            {
                case XmlSchemaAttribute attribute:
                    result.Add(attribute);
                    break;
                case XmlSchemaAttributeGroupRef groupRef when visitedGroups.Add(groupRef.RefName):
                    if (_attributeGroups.TryGetValue(groupRef.RefName, out XmlSchemaAttributeGroup? group))
                    {
                        CollectAttributes(group.Attributes, result, visitedGroups);
                    }

                    break;
            }
        }
    }

    private static PropertyModel AddProperty(TypeModel model, string name, string type, List<string> attributes, string? initializer, string? documentation)
    {
        var property = new PropertyModel(name, type) { Initializer = initializer, Documentation = documentation };
        property.Attributes.AddRange(attributes);
        model.Properties.Add(property);
        return property;
    }

    // ------------------------------------------------------------------ attributes and text

    private void AddAttribute(TypeModel model, XmlSchemaAttribute attribute, XmlQualifiedName name)
    {
        XmlSchemaSimpleType? schemaType = attribute.AttributeSchemaType
            ?? (_set.GlobalAttributes[name] as XmlSchemaAttribute)?.AttributeSchemaType;
        string propertyName = Naming.Unique(Naming.ToIdentifier(name.Name), model.MemberNames);
        TypeRef type = schemaType is null ? TypeRef.String : MapSimple(schemaType, model.Name + propertyName, forAttribute: true);

        var args = new List<string> { Naming.Literal(name.Name) };
        if (name.Namespace.Length > 0)
        {
            args.Add($"Namespace = {Naming.Literal(name.Namespace)}");
        }

        if (type.DataType is not null)
        {
            args.Add($"DataType = {Naming.Literal(type.DataType)}");
        }

        string declaration = $"XmlAttribute({string.Join(", ", args)})";
        string documentation = Documentation(attribute) ?? string.Empty;
        string? value = attribute.DefaultValue ?? attribute.FixedValue;

        if (type.IsList)
        {
            AddProperty(model, propertyName, type.Name, [declaration], "[]", NullIfEmpty(documentation));
        }
        else if (attribute.Use == XmlSchemaUse.Required)
        {
            AddProperty(model, propertyName, type.Name, [declaration], RequiredInitializer(type), NullIfEmpty(documentation));
        }
        else if (value is not null && TryDefault(type, value, out string? initializer, out string? defaultAttribute))
        {
            AddProperty(model, propertyName, type.Name, [declaration, defaultAttribute!], initializer, NullIfEmpty(documentation));
        }
        else if (_options.Wcf && type.IsValueType)
        {
            AddSpecified(model, propertyName, type.Name, [declaration], NullIfEmpty(documentation));
        }
        else
        {
            AddProperty(model, propertyName, type.Name + "?", [declaration], null, NullIfEmpty(documentation));
        }
    }

    /// <summary>
    /// An optional value-type member as XmlSerializer has them: the value and a <c>{Name}Specified</c> member that says
    /// whether it is there (XmlSerializer cannot write Nullable attributes, and writes null Nullable elements as xsi:nil).
    /// </summary>
    private static void AddSpecified(TypeModel model, string propertyName, string type, List<string> attributes, string? documentation)
    {
        AddProperty(model, propertyName, type, attributes, null, documentation);
        string specified = propertyName + "Specified";
        model.MemberNames.Add(specified);
        AddProperty(model, specified, "bool", ["XmlIgnore"], null, $"Whether <see cref=\"{propertyName}\"/> is present.");
    }

    private void AddText(TypeModel model, XmlSchemaSimpleType textType)
    {
        TypeRef type = MapSimple(textType, model.Name + "Value", forAttribute: false);
        string declaration = type.DataType is null ? "XmlText" : $"XmlText(DataType = {Naming.Literal(type.DataType)})";
        AddProperty(model, Naming.Unique("Value", model.MemberNames), type.Name, [declaration], RequiredInitializer(type), null);
    }

    private static string? NullIfEmpty(string? value) => string.IsNullOrEmpty(value) ? null : value;

    /// <summary>The initializer of a required (non-nullable) member of a reference type.</summary>
    private static string? RequiredInitializer(TypeRef type) => type.IsValueType ? null : type.Name switch
    {
        "string" => "string.Empty",
        "byte[]" => "[]",
        _ when type.IsList => "[]",
        _ => "null!",
    };

    // ------------------------------------------------------------------ elements

    private void AddParticle(TypeModel model, XmlSchemaParticle particle, bool repeated, bool optional)
    {
        switch (particle)
        {
            case XmlSchemaElement element:
                AddElement(model, element, repeated, optional);
                break;
            case XmlSchemaGroupRef groupRef:
                XmlSchemaGroupBase? content = groupRef.Particle ?? (_groups.TryGetValue(groupRef.RefName, out XmlSchemaGroup? group) ? group.Particle : null);
                if (content is not null)
                {
                    AddParticle(model, content, repeated || groupRef.MaxOccurs > 1, optional || groupRef.MinOccurs == 0);
                }

                break;
            case XmlSchemaChoice choice:
                AddChoice(model, choice, repeated || choice.MaxOccurs > 1, optional || choice.MinOccurs == 0);
                break;
            case XmlSchemaGroupBase sequence: // xs:sequence, xs:all
                bool repeatedSequence = repeated || sequence.MaxOccurs > 1;
                if (sequence.MaxOccurs > 1 && sequence.Items.Count > 1)
                {
                    Warn(sequence, $"A repeated sequence in '{model.Name}' becomes one list per element: the order of the elements across repetitions is not kept.");
                }

                foreach (XmlSchemaObject item in sequence.Items)
                {
                    if (item is XmlSchemaParticle child)
                    {
                        AddParticle(model, child, repeatedSequence, optional || sequence.MinOccurs == 0);
                    }
                }

                break;
            case XmlSchemaAny any:
                AddAny(model, any, repeated, optional);
                break;
        }
    }

    /// <summary>The global declaration of an element reference (the reference keeps its occurrence).</summary>
    private XmlSchemaElement Declaration(XmlSchemaElement element) =>
        !element.RefName.IsEmpty && _set.GlobalElements[element.RefName] is XmlSchemaElement global ? global : element;

    private static XmlQualifiedName NameOf(XmlSchemaElement element) => element.QualifiedName.IsEmpty ? element.RefName : element.QualifiedName;

    /// <summary>The .NET type of an element's content.</summary>
    private TypeRef ElementType(XmlSchemaElement declaration, XmlQualifiedName name)
    {
        XmlSchemaType? type = declaration.ElementSchemaType;
        if (type is XmlSchemaComplexType complex)
        {
            return IsAnyType(complex) ? TypeRef.Object : TypeRef.Class(GetComplexType(complex, Naming.ToIdentifier(name.Name), declaration));
        }

        if (type is XmlSchemaSimpleType simple)
        {
            return MapSimple(simple, Naming.ToIdentifier(name.Name), forAttribute: false);
        }

        return TypeRef.Object;
    }

    /// <summary>The arguments of an element's <c>[XmlElement]</c> after its name: namespace or form, data type, nillable.</summary>
    private List<string> ElementArguments(TypeModel owner, XmlQualifiedName name, TypeRef type, bool nillable, out bool namespaceWritten)
    {
        var args = new List<string>();
        namespaceWritten = false;
        if (name.Namespace.Length == 0 && owner.XmlNamespace.Length > 0)
        {
            args.Add("Form = XmlSchemaForm.Unqualified");
        }
        else if (name.Namespace != owner.XmlNamespace)
        {
            args.Add($"Namespace = {Naming.Literal(name.Namespace)}");
            namespaceWritten = true;
        }

        if (type.DataType is not null)
        {
            args.Add($"DataType = {Naming.Literal(type.DataType)}");
        }

        if (nillable)
        {
            args.Add("IsNullable = true");
        }

        return args;
    }

    private void AddElement(TypeModel model, XmlSchemaElement element, bool repeated, bool optional)
    {
        XmlSchemaElement declaration = Declaration(element);
        XmlQualifiedName name = NameOf(element);
        if (!element.RefName.IsEmpty && _substitutes.ContainsKey(declaration.QualifiedName))
        {
            // The head of a substitution group: any element of the group may appear (a choice of them).
            List<XmlSchemaElement> options = Substitutes(declaration);
            bool isRepeatedGroup = repeated || element.MaxOccurs > 1;
            bool isOptionalGroup = optional || element.MinOccurs == 0;
            if (options.Count > 1)
            {
                TypeRef headType = ElementType(declaration, name);
                string? itemType = declaration.ElementSchemaType is XmlSchemaComplexType complex && !IsAnyType(complex) ? headType.Name : null;
                string member = Naming.Unique(Naming.ToIdentifier(name.Name), model.MemberNames);
                AddElementOptions(model, options, isRepeatedGroup, member, itemType, Documentation(element) ?? Documentation(declaration));
                return;
            }

            if (options.Count == 1)
            {
                AddElement(model, options[0], isRepeatedGroup, isOptionalGroup); // one possible element (the others are abstract)
                return;
            }
        }

        if (declaration.IsAbstract)
        {
            Warn(element, $"The element '{name.Name}' is abstract and no element of its substitution group can replace it; its member reads and writes '{name.Name}' itself.");
        }

        bool isRepeated = repeated || element.MaxOccurs > 1;
        bool isOptional = optional || element.MinOccurs == 0;
        // A nillable element that may be absent: null means absent (xsi:nil is still read as null).
        bool nillable = declaration.IsNillable && !isOptional;
        TypeRef type = ElementType(declaration, name);
        if (type.IsList)
        {
            type = TypeRef.String; // an xs:list element's text, as written
            Warn(element, $"The element '{name.Name}' has a list type; it is read and written as a string.");
        }

        string propertyName = Naming.Unique(Naming.ToIdentifier(name.Name), model.MemberNames);
        List<string> args = ElementArguments(model, name, type, nillable, out _);
        args.Insert(0, Naming.Literal(name.Name));
        string declarationAttribute = $"XmlElement({string.Join(", ", args)})";
        string? documentation = Documentation(element) ?? Documentation(declaration);

        if (isRepeated)
        {
            string item = nillable && type.IsValueType ? type.Name + "?" : type.Name;
            AddProperty(model, propertyName, _options.Collection(item), [declarationAttribute], "[]", documentation);
        }
        else if (_options.Wcf && isOptional && !nillable && type.IsValueType)
        {
            AddSpecified(model, propertyName, type.Name, [declarationAttribute], documentation);
        }
        else if (isOptional || nillable || type.Name == "object")
        {
            AddProperty(model, propertyName, type.Name + "?", [declarationAttribute], null, documentation);
        }
        else
        {
            AddProperty(model, propertyName, type.Name, [declarationAttribute], RequiredInitializer(type), documentation);
        }
    }

    private void AddChoice(TypeModel model, XmlSchemaChoice choice, bool repeated, bool optional)
    {
        var options = new List<XmlSchemaElement>();
        if (!FlattenChoice(choice, options, ref repeated))
        {
            Warn(choice, $"A choice in '{model.Name}' contains sequences or wildcards; its parts become separate optional members.");
            foreach (XmlSchemaObject item in choice.Items)
            {
                if (item is XmlSchemaParticle particle)
                {
                    AddParticle(model, particle, repeated, optional: true);
                }
            }

            return;
        }

        if (options.Count == 1)
        {
            AddElement(model, options[0], repeated, optional);
            return;
        }

        AddElementOptions(model, options, repeated, Naming.Unique(repeated ? "Items" : "Item", model.MemberNames), null, Documentation(choice));
    }

    /// <summary>
    /// One member for several possible elements: an <c>[XmlElement(name, typeof(T))]</c> per element, and a choice
    /// identifier enum when two of them have the same .NET type. <paramref name="itemType"/> is the member's (item) type,
    /// else the elements' common type or <c>object</c>.
    /// </summary>
    private void AddElementOptions(TypeModel model, List<XmlSchemaElement> options, bool repeated, string memberName, string? itemType, string? documentation)
    {
        var types = new List<TypeRef>();
        foreach (XmlSchemaElement option in options)
        {
            TypeRef type = ElementType(Declaration(option), NameOf(option));
            types.Add(type.IsList ? TypeRef.String : type);
        }

        bool distinct = types.Select(t => t.Name).Distinct(StringComparer.Ordinal).Count() == types.Count;
        string? common = types.All(t => t.Name == types[0].Name) ? types[0].Name : null;

        var attributes = new List<string>();
        var enumValues = new List<EnumValueModel>();
        var enumNames = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < options.Count; i++)
        {
            XmlQualifiedName name = NameOf(options[i]);
            List<string> args = ElementArguments(model, name, types[i], Declaration(options[i]).IsNillable, out bool namespaceWritten);
            args.Insert(0, $"typeof({types[i].Name})");
            args.Insert(0, Naming.Literal(name.Name));
            attributes.Add($"XmlElement({string.Join(", ", args)})");

            string xmlName = namespaceWritten ? name.Namespace + ":" + name.Name : name.Name;
            string valueName = Naming.Unique(Naming.ToIdentifier(name.Name), enumNames);
            enumValues.Add(new EnumValueModel(valueName, valueName == xmlName ? null : xmlName));
        }

        itemType ??= common ?? "object";
        if (_options.Wcf && !repeated && types.All(t => t.IsValueType) && itemType != "object")
        {
            itemType = "object"; // XmlSerializer: an [XmlElement(typeof(int))] choice on an int? member is not supported
        }

        if (!distinct)
        {
            // Options of the same .NET type: an enum records which element each value is.
            var identifierEnum = new TypeModel(Naming.Unique(model.Name + memberName + "ChoiceType", _typeNames), isEnum: true)
            {
                CSharpNamespace = model.CSharpNamespace,
                Documentation = $"The element names of <see cref=\"{model.Name}.{memberName}\"/>.",
            };
            identifierEnum.Values.AddRange(enumValues);
            _types.Add(identifierEnum);

            string identifierName = Naming.Unique(memberName + "ElementName", model.MemberNames);
            attributes.Add($"XmlChoiceIdentifier({Naming.Literal(identifierName)})");
            // XmlSerializer: the identifier of a repeated choice is an array, as the choice itself.
            string items = _options.Wcf ? $"{itemType}[]" : _options.Collection(itemType!);
            string identifiers = _options.Wcf ? $"{identifierEnum.Name}[]" : _options.Collection(identifierEnum.Name);
            AddProperty(model, memberName, repeated ? items : itemType + "?", attributes, repeated ? "[]" : null, null);
            AddProperty(model, identifierName, repeated ? identifiers : identifierEnum.Name, ["XmlIgnore"], repeated ? "[]" : null,
                $"Which element <see cref=\"{memberName}\"/> is.");
            return;
        }

        AddProperty(model, memberName, repeated ? _options.Collection(itemType!) : itemType + "?", attributes, repeated ? "[]" : null, documentation);
    }

    /// <summary>
    /// The elements that may appear for a global element: itself (unless abstract) and the elements of its substitution
    /// group, transitively, in schema order (a group whose head blocks substitution has none).
    /// </summary>
    private List<XmlSchemaElement> Substitutes(XmlSchemaElement head)
    {
        var result = new List<XmlSchemaElement>();
        var seen = new HashSet<XmlSchemaElement>();
        void Add(XmlSchemaElement element)
        {
            if (!seen.Add(element))
            {
                return;
            }

            if (!element.IsAbstract)
            {
                result.Add(element);
            }

            if ((element.BlockResolved & XmlSchemaDerivationMethod.Substitution) == 0 && _substitutes.TryGetValue(element.QualifiedName, out List<XmlSchemaElement>? members))
            {
                foreach (XmlSchemaElement member in members)
                {
                    Add(member);
                }
            }
        }

        Add(head);
        return result;
    }

    /// <summary>A choice option: a reference to the head of a substitution group stands for the elements of the group.</summary>
    private IEnumerable<XmlSchemaElement> WithSubstitutes(XmlSchemaElement element)
    {
        if (element.RefName.IsEmpty || !_substitutes.ContainsKey(element.RefName))
        {
            return [element];
        }

        List<XmlSchemaElement> options = Substitutes(Declaration(element));
        return options.Count > 0 ? options : [element];
    }

    /// <summary>The element options of a choice (nested choices flattened); false when it has other particles.</summary>
    private bool FlattenChoice(XmlSchemaGroupBase choice, List<XmlSchemaElement> options, ref bool repeated)
    {
        foreach (XmlSchemaObject item in choice.Items)
        {
            switch (item)
            {
                case XmlSchemaElement element:
                    options.AddRange(WithSubstitutes(element));
                    repeated |= element.MaxOccurs > 1;
                    break;
                case XmlSchemaChoice nested:
                    repeated |= nested.MaxOccurs > 1;
                    if (!FlattenChoice(nested, options, ref repeated))
                    {
                        return false;
                    }

                    break;
                case XmlSchemaSequence { Items.Count: 1 } single when single.Items[0] is XmlSchemaElement only:
                    options.AddRange(WithSubstitutes(only));
                    repeated |= single.MaxOccurs > 1 || only.MaxOccurs > 1;
                    break;
                case XmlSchemaGroupRef groupRef:
                    XmlSchemaGroupBase? content = groupRef.Particle ?? (_groups.TryGetValue(groupRef.RefName, out XmlSchemaGroup? group) ? group.Particle : null);
                    if (content is not XmlSchemaChoice nestedChoice)
                    {
                        return false;
                    }

                    repeated |= groupRef.MaxOccurs > 1;
                    if (!FlattenChoice(nestedChoice, options, ref repeated))
                    {
                        return false;
                    }

                    break;
                default:
                    return false;
            }
        }

        return true;
    }

    private void AddAny(TypeModel model, XmlSchemaAny any, bool repeated, bool optional)
    {
        if (model.HasAnyElement)
        {
            Warn(any, $"'{model.Name}' has more than one xs:any; one member captures all unknown elements.");
            return;
        }

        model.HasAnyElement = true;
        string name = Naming.Unique("Any", model.MemberNames);
        if (repeated || any.MaxOccurs > 1)
        {
            AddProperty(model, name, _options.Wcf ? "global::System.Xml.XmlElement[]" : "List<XmlElementNode>", ["XmlAnyElement"], "[]", Documentation(any));
        }
        else
        {
            AddProperty(model, name, _options.Wcf ? "global::System.Xml.XmlElement?" : "XmlElementNode?", ["XmlAnyElement"], null, Documentation(any));
        }
    }

    // ------------------------------------------------------------------ simple types

    private TypeRef MapSimple(XmlSchemaSimpleType type, string suggestedName, bool forAttribute)
    {
        XmlQualifiedName qualifiedName = type.QualifiedName;
        if (qualifiedName.Namespace == XmlSchema.Namespace)
        {
            return BuiltIn(qualifiedName.Name, type);
        }

        bool anonymous = qualifiedName.IsEmpty;
        if (anonymous ? _anonymousSimple.TryGetValue(type, out TypeRef? known) : _namedSimple.TryGetValue(qualifiedName, out known))
        {
            return !forAttribute && known.IsList ? TypeRef.String : known;
        }

        string name = anonymous ? (suggestedName.Length > 0 ? suggestedName : "AnonymousSimpleType") : Naming.ToIdentifier(qualifiedName.Name);
        TypeRef result;
        switch (type.Content)
        {
            case XmlSchemaSimpleTypeRestriction restriction:
                TypeRef baseType = type.BaseXmlSchemaType is XmlSchemaSimpleType simpleBase
                    ? MapSimple(simpleBase, name, forAttribute: true)
                    : TypeRef.String;
                var enumerations = restriction.Facets.OfType<XmlSchemaEnumerationFacet>().ToList();
                result = enumerations.Count > 0 && baseType.Name == "string" && baseType.Enum is null && !baseType.IsList
                    ? CreateEnum(type, name, enumerations)
                    : baseType;
                break;
            case XmlSchemaSimpleTypeList list:
                XmlSchemaSimpleType? itemType = list.BaseItemType ?? list.ItemType;
                TypeRef item = itemType is null ? TypeRef.String : MapSimple(itemType, name + "Item", forAttribute: false);
                if (item.DataType is not null)
                {
                    Warn(type, $"The list type '{name}' has items of XML Schema type '{item.DataType}'; it is read and written as a string.");
                    result = TypeRef.String;
                }
                else
                {
                    result = new TypeRef(_options.Wcf ? $"{item.Name}[]" : $"List<{item.Name}>", IsValueType: false) { IsList = true };
                }

                break;
            default: // xs:union
                result = TypeRef.String;
                break;
        }

        if (anonymous)
        {
            _anonymousSimple[type] = result;
        }
        else
        {
            _namedSimple[qualifiedName] = result;
        }

        return !forAttribute && result.IsList ? TypeRef.String : result;
    }

    private TypeRef CreateEnum(XmlSchemaSimpleType type, string name, List<XmlSchemaEnumerationFacet> facets)
    {
        if (!type.QualifiedName.IsEmpty && _references.Find(type.QualifiedName) is { IsEnum: true } existing)
        {
            return new TypeRef(existing.Name, IsValueType: true) { Enum = existing }; // a referenced assembly's enum
        }

        var model = new TypeModel(Naming.Unique(name, _typeNames), isEnum: true)
        {
            Documentation = Documentation(type),
            CSharpNamespace = _options.CSharpNamespaceFor(type.QualifiedName.IsEmpty ? TargetNamespaceOf(type) : type.QualifiedName.Namespace),
        };
        if (!type.QualifiedName.IsEmpty)
        {
            string ns = type.QualifiedName.Namespace.Length > 0 ? $", Namespace = {Naming.Literal(type.QualifiedName.Namespace)}" : string.Empty;
            model.Attributes.Add($"XmlType({Naming.Literal(type.QualifiedName.Name)}{ns})");
        }

        var names = new HashSet<string>(StringComparer.Ordinal);
        var values = new HashSet<string>(StringComparer.Ordinal);
        foreach (XmlSchemaEnumerationFacet facet in facets)
        {
            string value = facet.Value ?? string.Empty;
            if (!values.Add(value))
            {
                continue;
            }

            string member = Naming.Unique(Naming.ToIdentifier(value), names);
            model.Values.Add(new EnumValueModel(member, member == value ? null : value) { Documentation = Documentation(facet) });
        }

        _types.Add(model);
        return new TypeRef(model.Name, IsValueType: true) { Enum = model };
    }

    private TypeRef BuiltIn(string name, XmlSchemaSimpleType type)
    {
        switch (name)
        {
            case "string":
            case "anySimpleType":
            case "anyAtomicType":
                return TypeRef.String;
            case "normalizedString":
            case "token":
            case "language":
            case "Name":
            case "NCName":
            case "NMTOKEN":
            case "NMTOKENS":
            case "ID":
            case "IDREF":
            case "IDREFS":
            case "ENTITY":
            case "ENTITIES":
            case "NOTATION":
            case "anyURI":
            case "gYearMonth":
            case "gYear":
            case "gMonthDay":
            case "gDay":
            case "gMonth":
                return new TypeRef("string", IsValueType: false, name);
            case "boolean":
                return new TypeRef("bool", IsValueType: true);
            case "float":
                return new TypeRef("float", IsValueType: true);
            case "double":
                return new TypeRef("double", IsValueType: true);
            case "decimal":
                return new TypeRef("decimal", IsValueType: true);
            case "duration":
                return new TypeRef("TimeSpan", IsValueType: true, _options.Wcf ? null : "duration"); // XmlSerializer: DataType "duration" is for strings
            case "dateTime":
            case "dateTimeStamp":
                return _options.UseDateTimeOffset ? new TypeRef("DateTimeOffset", IsValueType: true) : new TypeRef("DateTime", IsValueType: true);
            case "time":
                return new TypeRef("DateTime", IsValueType: true, "time");
            case "date":
                return _options.UseDateOnly && !_options.Wcf ? new TypeRef("DateOnly", IsValueType: true, "date") : new TypeRef("DateTime", IsValueType: true, "date");
            case "hexBinary":
                return new TypeRef("byte[]", IsValueType: false, "hexBinary");
            case "base64Binary":
                return new TypeRef("byte[]", IsValueType: false);
            case "QName":
                return new TypeRef("global::System.Xml.XmlQualifiedName", IsValueType: false);
            case "integer":
            case "nonPositiveInteger":
            case "negativeInteger":
            case "nonNegativeInteger":
            case "positiveInteger":
                return _options.IntegerType switch
                {
                    // XmlSerializer allows DataType "integer" (and its subtypes) on strings only.
                    XmlIntegerMapping.Decimal => new TypeRef("decimal", IsValueType: true, _options.Wcf ? null : name),
                    XmlIntegerMapping.BigInteger => new TypeRef("global::System.Numerics.BigInteger", IsValueType: true, name),
                    XmlIntegerMapping.String => new TypeRef("string", IsValueType: false, name),
                    _ => new TypeRef("long", IsValueType: true, _options.Wcf ? null : name),
                };
            case "long":
                return new TypeRef("long", IsValueType: true);
            case "int":
                return new TypeRef("int", IsValueType: true);
            case "short":
                return new TypeRef("short", IsValueType: true);
            case "byte":
                return new TypeRef("sbyte", IsValueType: true);
            case "unsignedLong":
                return new TypeRef("ulong", IsValueType: true);
            case "unsignedInt":
                return new TypeRef("uint", IsValueType: true);
            case "unsignedShort":
                return new TypeRef("ushort", IsValueType: true);
            case "unsignedByte":
                return new TypeRef("byte", IsValueType: true);
            default:
                Warn(type, $"The XML Schema type '{name}' is read and written as a string.");
                return TypeRef.String;
        }
    }

    /// <summary>The initializer and <c>[DefaultValue]</c> of an optional value with a default (or fixed) value.</summary>
    private static bool TryDefault(TypeRef type, string lexical, out string? initializer, out string? attribute)
    {
        initializer = attribute = null;
        string text = lexical.Trim();
        CultureInfo invariant = CultureInfo.InvariantCulture;
        if (type.Enum is { } enumModel)
        {
            EnumValueModel? value = enumModel.Values.FirstOrDefault(v => (v.XmlName ?? v.Name) == text);
            if (value is null)
            {
                return false;
            }

            initializer = $"{enumModel.Name}.{value.Name}";
            attribute = $"DefaultValue({initializer})";
            return true;
        }

        switch (type.Name)
        {
            case "string" when type.DataType is null or "token" or "normalizedString" or "anyURI" or "NCName" or "Name" or "NMTOKEN" or "language":
                initializer = Naming.Literal(lexical);
                attribute = $"DefaultValue({initializer})";
                return true;
            case "bool":
                if (text is "true" or "1" or "false" or "0")
                {
                    initializer = text is "true" or "1" ? "true" : "false";
                    attribute = $"DefaultValue({initializer})";
                    return true;
                }

                return false;
            case "int" when int.TryParse(text, NumberStyles.AllowLeadingSign, invariant, out int i):
                initializer = i.ToString(invariant);
                attribute = $"DefaultValue({initializer})";
                return true;
            case "long" when long.TryParse(text, NumberStyles.AllowLeadingSign, invariant, out long l):
                initializer = l.ToString(invariant) + "L";
                attribute = $"DefaultValue({initializer})";
                return true;
            case "short" when short.TryParse(text, NumberStyles.AllowLeadingSign, invariant, out short s):
                initializer = $"(short){s.ToString(invariant)}";
                attribute = $"DefaultValue({initializer})";
                return true;
            case "double" when double.TryParse(text, NumberStyles.Float, invariant, out double d) && double.IsFinite(d):
                initializer = d.ToString("R", invariant) + "d";
                attribute = $"DefaultValue({initializer})";
                return true;
            case "float" when float.TryParse(text, NumberStyles.Float, invariant, out float f) && float.IsFinite(f):
                initializer = f.ToString("R", invariant) + "f";
                attribute = $"DefaultValue({initializer})";
                return true;
            case "decimal" when decimal.TryParse(text, NumberStyles.Number, invariant, out decimal m):
                initializer = m.ToString(invariant) + "m";
                attribute = $"DefaultValue(typeof(decimal), {Naming.Literal(m.ToString(invariant))})";
                return true;
            case "byte" when byte.TryParse(text, NumberStyles.None, invariant, out byte b):
                initializer = $"(byte){b.ToString(invariant)}";
                attribute = $"DefaultValue({initializer})";
                return true;
            case "sbyte" when sbyte.TryParse(text, NumberStyles.AllowLeadingSign, invariant, out sbyte sb):
                return Typed("sbyte", $"(sbyte){sb.ToString(invariant)}", sb.ToString(invariant), out initializer, out attribute);
            case "ushort" when ushort.TryParse(text, NumberStyles.None, invariant, out ushort us):
                return Typed("ushort", $"(ushort){us.ToString(invariant)}", us.ToString(invariant), out initializer, out attribute);
            case "uint" when uint.TryParse(text, NumberStyles.None, invariant, out uint ui):
                return Typed("uint", ui.ToString(invariant) + "u", ui.ToString(invariant), out initializer, out attribute);
            case "ulong" when ulong.TryParse(text, NumberStyles.None, invariant, out ulong ul):
                return Typed("ulong", ul.ToString(invariant) + "ul", ul.ToString(invariant), out initializer, out attribute);
            default:
                return false;
        }

        static bool Typed(string typeName, string init, string text, out string? initializer, out string? attribute)
        {
            initializer = init;
            attribute = $"DefaultValue(typeof({typeName}), {Naming.Literal(text)})";
            return true;
        }
    }

    // ------------------------------------------------------------------ documentation

    internal static string? Documentation(XmlSchemaAnnotated? item)
    {
        if (item?.Annotation is not { } annotation)
        {
            return null;
        }

        var builder = new StringBuilder();
        foreach (XmlSchemaObject entry in annotation.Items)
        {
            if (entry is XmlSchemaDocumentation { Markup: { } markup })
            {
                foreach (XmlNode? node in markup)
                {
                    if (node is null)
                    {
                        continue;
                    }

                    if (builder.Length > 0)
                    {
                        builder.Append(' ');
                    }

                    builder.Append(node.InnerText);
                }
            }
        }

        string text = string.Join(" ", builder.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return text.Length == 0 ? null : text;
    }
}

/// <summary>The .NET type of a value: its C# name, and how it maps (data type, list, generated enum).</summary>
internal sealed record TypeRef(string Name, bool IsValueType, string? DataType = null)
{
    public static readonly TypeRef String = new("string", IsValueType: false);
    public static readonly TypeRef Object = new("object", IsValueType: false);

    /// <summary>An <c>xs:list</c> type (a <c>List&lt;T&gt;</c>, for attributes).</summary>
    public bool IsList { get; init; }

    /// <summary>The generated enum, when the type is one.</summary>
    public TypeModel? Enum { get; init; }

    public static TypeRef Class(TypeModel model) => new(model.Name, IsValueType: false);
}
