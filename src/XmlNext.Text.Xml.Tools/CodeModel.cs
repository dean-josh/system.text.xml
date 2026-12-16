namespace XmlNext.Text.Xml.Tools;

/// <summary>A generated type: a class (with properties) or an enum (with values).</summary>
internal sealed class TypeModel(string name, bool isEnum)
{
    public string Name { get; set; } = name;

    public bool IsEnum { get; } = isEnum;

    /// <summary>
    /// Whether the type exists in a referenced assembly (<see cref="XmlCodeGeneratorOptions.References"/>): it is used by its
    /// full name (<see cref="Name"/> is <c>global::...</c>) and not generated.
    /// </summary>
    public bool IsExternal { get; init; }

    /// <summary>The C# namespace of the type (<see cref="XmlCodeGeneratorOptions.NamespaceMappings"/>); null for the default one.</summary>
    public string? CSharpNamespace { get; set; }

    public bool IsAbstract { get; set; }

    /// <summary>The XML namespace of the type (the target namespace of its schema), which its members inherit.</summary>
    public string XmlNamespace { get; set; } = string.Empty;

    /// <summary>Whether the class has an <c>[XmlAnyElement]</c> member.</summary>
    public bool HasAnyElement { get; set; }

    /// <summary>The base class (a generated class), or null.</summary>
    public TypeModel? Base { get; set; }

    /// <summary>
    /// The base type as written when it is not a generated class (<c>List&lt;Line&gt;</c> for a collection data contract,
    /// <c>long</c> for an enum's underlying type), or null.
    /// </summary>
    public string? BaseTypeName { get; set; }

    /// <summary>The type-level attributes, without brackets (<c>XmlType("order", Namespace = "urn:x")</c>).</summary>
    public List<string> Attributes { get; } = [];

    public List<PropertyModel> Properties { get; } = [];

    public List<EnumValueModel> Values { get; } = [];

    /// <summary>Derived classes (written as <c>[XmlInclude]</c>).</summary>
    public List<TypeModel> Derived { get; } = [];

    public string? Documentation { get; set; }

    /// <summary>The root element (<c>[XmlRoot]</c>), when the type is the type of exactly one global element.</summary>
    public string? RootAttribute { get; set; }

    /// <summary>Whether the type is listed in the generated context.</summary>
    public bool IsRoot => RootAttribute is not null;

    /// <summary>The member names in this class and its bases (properties must not repeat them or the class name).</summary>
    public HashSet<string> MemberNames { get; } = new(StringComparer.Ordinal);

    public bool Filled { get; set; }

    /// <summary>Whether the type is an interface (a service contract): <see cref="Methods"/>, no properties.</summary>
    public bool IsInterface { get; init; }

    /// <summary>Whether the type is a static class of <see cref="Constants"/>.</summary>
    public bool IsStatic { get; init; }

    /// <summary>Whether the type uses XmlNext.Text.Xml.Soap (service and message contracts).</summary>
    public bool UsesSoap { get; init; }

    public List<MethodModel> Methods { get; } = [];

    public List<ConstantModel> Constants { get; } = [];
}

/// <summary>A method of a generated interface.</summary>
internal sealed class MethodModel(string returnType, string name)
{
    public string ReturnType { get; } = returnType;

    public string Name { get; } = name;

    public List<string> Attributes { get; } = [];

    /// <summary>The parameters as written (<c>OrderRequest request</c>).</summary>
    public List<string> Parameters { get; } = [];

    public string? Documentation { get; set; }
}

/// <summary>A string constant of a generated static class.</summary>
internal sealed class ConstantModel(string name, string value)
{
    public string Name { get; } = name;

    public string Value { get; } = value;

    public string? Documentation { get; set; }
}

/// <summary>A property of a generated class.</summary>
internal sealed class PropertyModel(string name, string type)
{
    public string Name { get; } = name;

    /// <summary>The C# type as written (<c>int?</c>, <c>List&lt;Line&gt;</c>).</summary>
    public string Type { get; } = type;

    /// <summary>The attributes, without brackets.</summary>
    public List<string> Attributes { get; } = [];

    /// <summary>The initializer expression (<c>[]</c>, <c>string.Empty</c>, <c>5</c>), or null.</summary>
    public string? Initializer { get; set; }

    public string? Documentation { get; set; }
}

/// <summary>A member of a generated enum.</summary>
internal sealed class EnumValueModel(string name, string? xmlName)
{
    public string Name { get; } = name;

    /// <summary>The XML value when it differs from <see cref="Name"/> (written as <c>[XmlEnum]</c>).</summary>
    public string? XmlName { get; } = xmlName;

    /// <summary>The attributes, without brackets (data contracts' <c>[EnumMember]</c>), written instead of <c>[XmlEnum]</c>.</summary>
    public List<string> Attributes { get; } = [];

    /// <summary>The value expression (<c>4</c> in a <c>[Flags]</c> enum), or null.</summary>
    public string? Value { get; set; }

    public string? Documentation { get; set; }
}
