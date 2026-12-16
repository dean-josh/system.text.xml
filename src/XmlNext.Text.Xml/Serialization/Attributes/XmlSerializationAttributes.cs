using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

// The attributes in this file deliberately use the same names, constructors and properties as
// System.Xml.Serialization so existing annotated types work by changing a using directive.
// A few System.Text.Json-style attributes without an XmlSerializer equivalent are kept at the end.
namespace XmlNext.Text.Xml.Serialization;

/// <summary>Indicates whether an element or attribute name is namespace-qualified. Mirrors <c>System.Xml.Schema.XmlSchemaForm</c>.</summary>
public enum XmlSchemaForm
{
    /// <summary>Not specified: elements are qualified (inherit the namespace), attributes are unqualified.</summary>
    None = 0,
    /// <summary>The name is namespace-qualified.</summary>
    Qualified = 1,
    /// <summary>The name is not namespace-qualified.</summary>
    Unqualified = 2,
}

/// <summary>Controls the root element of a document. Mirrors <c>System.Xml.Serialization.XmlRootAttribute</c>.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Enum | AttributeTargets.Interface | AttributeTargets.ReturnValue)]
public class XmlRootAttribute : Attribute
{
    private string? _elementName;

    public XmlRootAttribute()
    {
    }

    public XmlRootAttribute(string elementName) => _elementName = elementName;

    /// <summary>The root element name (default: the type name).</summary>
    public string ElementName
    {
        get => _elementName ?? string.Empty;
        set => _elementName = value;
    }

    /// <summary>The namespace of the root element.</summary>
    public string? Namespace { get; set; }

    /// <summary>The XML Schema data type of the root element (honored for simple types).</summary>
    public string DataType { get; set; } = string.Empty;

    /// <summary>Whether a null root is written with <c>xsi:nil="true"</c>. Default: true.</summary>
    public bool IsNullable { get; set; } = true;
}

/// <summary>Controls the XML type name of a class (used for <c>xsi:type</c> and default item names). Mirrors <c>XmlTypeAttribute</c>.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Enum | AttributeTargets.Interface)]
public class XmlTypeAttribute : Attribute
{
    private string? _typeName;

    public XmlTypeAttribute()
    {
    }

    public XmlTypeAttribute(string typeName) => _typeName = typeName;

    /// <summary>The XML type name (default: the class name).</summary>
    public string TypeName
    {
        get => _typeName ?? string.Empty;
        set => _typeName = value;
    }

    /// <summary>The namespace of the type; also the namespace of its qualified child elements.</summary>
    public string? Namespace { get; set; }

    /// <summary>Schema generation only; accepted for compatibility and ignored.</summary>
    public bool IncludeInSchema { get; set; } = true;

    /// <summary>Schema generation only; accepted for compatibility and ignored.</summary>
    public bool AnonymousType { get; set; }
}

/// <summary>
/// Serializes a member as an XML element. On a collection member it removes the wrapper element (items are written
/// directly inside the parent). Several instances with different <see cref="Type"/>s define a choice: the element name
/// identifies the runtime type. Mirrors <c>XmlElementAttribute</c>.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter | AttributeTargets.ReturnValue, AllowMultiple = true)]
public class XmlElementAttribute : Attribute
{
    private string? _elementName;
    private int _order = -1;

    public XmlElementAttribute()
    {
    }

    public XmlElementAttribute(string? elementName) => _elementName = elementName;

    public XmlElementAttribute(Type? type) => Type = type;

    public XmlElementAttribute(string? elementName, Type? type)
    {
        _elementName = elementName;
        Type = type;
    }

    /// <summary>The element name (default: the member name).</summary>
    public string ElementName
    {
        get => _elementName ?? string.Empty;
        set => _elementName = value;
    }

    /// <summary>The element namespace (default: the namespace of the parent element).</summary>
    public string? Namespace { get; set; }

    /// <summary>The type of value represented by this element (for choices / polymorphism).</summary>
    public Type? Type { get; set; }

    /// <summary>The XML Schema data type, e.g. <c>date</c>, <c>time</c>, <c>hexBinary</c>.</summary>
    public string DataType { get; set; } = string.Empty;

    /// <summary>Whether the element name is namespace-qualified.</summary>
    public XmlSchemaForm Form { get; set; }

    /// <summary>
    /// When true a null value is written as <c>xsi:nil="true"</c> instead of being omitted. Not set, a
    /// <see cref="Nullable{T}"/> member of a System.Xml model (see <see cref="XmlSerializerOptions.SystemXmlRules"/>) is
    /// nillable, as in XmlSerializer.
    /// </summary>
    public bool IsNullable
    {
        get;
        set
        {
            field = value;
            IsNullableSpecified = true;
        }
    }

    /// <summary>Whether <see cref="IsNullable"/> was set.</summary>
    internal bool IsNullableSpecified { get; private set; }

    /// <summary>The explicit order of the element (-1 = declaration order).</summary>
    public int Order
    {
        get => _order;
        set
        {
            if (value < 0)
            {
                throw new ArgumentException("Order must be non-negative.", nameof(value));
            }

            _order = value;
        }
    }
}

/// <summary>Serializes a simple member as an XML attribute. Mirrors <c>XmlAttributeAttribute</c>.</summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter | AttributeTargets.ReturnValue)]
public class XmlAttributeAttribute : Attribute
{
    private string? _attributeName;

    public XmlAttributeAttribute()
    {
    }

    public XmlAttributeAttribute(string? attributeName) => _attributeName = attributeName;

    public XmlAttributeAttribute(Type? type) => Type = type;

    public XmlAttributeAttribute(string? attributeName, Type? type)
    {
        _attributeName = attributeName;
        Type = type;
    }

    /// <summary>The attribute name (default: the member name).</summary>
    public string AttributeName
    {
        get => _attributeName ?? string.Empty;
        set => _attributeName = value;
    }

    /// <summary>The attribute namespace (requires a prefix when written).</summary>
    public string? Namespace { get; set; }

    /// <summary>The XML Schema data type.</summary>
    public string DataType { get; set; } = string.Empty;

    /// <summary>Whether the attribute name is namespace-qualified (qualified attributes use the type's namespace).</summary>
    public XmlSchemaForm Form { get; set; }

    /// <summary>The type of the attribute value (must be assignable to the member type).</summary>
    public Type? Type { get; set; }
}

/// <summary>Serializes a simple member as the text content of the parent element. Mirrors <c>XmlTextAttribute</c>.</summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter | AttributeTargets.ReturnValue)]
public class XmlTextAttribute : Attribute
{
    public XmlTextAttribute()
    {
    }

    public XmlTextAttribute(Type? type) => Type = type;

    public Type? Type { get; set; }

    /// <summary>The XML Schema data type.</summary>
    public string DataType { get; set; } = string.Empty;
}

/// <summary>
/// Excludes a member from serialization. Mirrors <c>XmlIgnoreAttribute</c>; <see cref="Condition"/> is a
/// System.Text.Json-style extension (default <see cref="XmlIgnoreCondition.Always"/>).
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter | AttributeTargets.ReturnValue)]
public class XmlIgnoreAttribute : Attribute
{
    /// <summary>Specifies the condition under which the member is ignored.</summary>
    public XmlIgnoreCondition Condition { get; set; } = XmlIgnoreCondition.Always;
}

/// <summary>Controls the wrapper element of a collection member. Mirrors <c>XmlArrayAttribute</c>.</summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter | AttributeTargets.ReturnValue)]
public class XmlArrayAttribute : Attribute
{
    private string? _elementName;
    private int _order = -1;

    public XmlArrayAttribute()
    {
    }

    public XmlArrayAttribute(string? elementName) => _elementName = elementName;

    /// <summary>The wrapper element name (default: the member name).</summary>
    public string ElementName
    {
        get => _elementName ?? string.Empty;
        set => _elementName = value;
    }

    /// <summary>The wrapper element namespace.</summary>
    public string? Namespace { get; set; }

    /// <summary>Whether the wrapper element name is namespace-qualified.</summary>
    public XmlSchemaForm Form { get; set; }

    /// <summary>When true a null collection is written as <c>xsi:nil="true"</c>.</summary>
    public bool IsNullable { get; set; }

    /// <summary>The explicit order of the element (-1 = declaration order).</summary>
    public int Order
    {
        get => _order;
        set
        {
            if (value < 0)
            {
                throw new ArgumentException("Order must be non-negative.", nameof(value));
            }

            _order = value;
        }
    }
}

/// <summary>
/// Controls the item elements of a wrapped collection. Several instances with different <see cref="Type"/>s define
/// a choice of item elements; <see cref="NestingLevel"/> targets the items of nested (jagged) collections.
/// Mirrors <c>XmlArrayItemAttribute</c>.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter | AttributeTargets.ReturnValue, AllowMultiple = true)]
public class XmlArrayItemAttribute : Attribute
{
    private string? _elementName;
    private int _nestingLevel;

    public XmlArrayItemAttribute()
    {
    }

    public XmlArrayItemAttribute(string? elementName) => _elementName = elementName;

    public XmlArrayItemAttribute(Type? type) => Type = type;

    public XmlArrayItemAttribute(string? elementName, Type? type)
    {
        _elementName = elementName;
        Type = type;
    }

    /// <summary>The item element name (default: the item type's XML type name).</summary>
    public string ElementName
    {
        get => _elementName ?? string.Empty;
        set => _elementName = value;
    }

    /// <summary>The item element namespace.</summary>
    public string? Namespace { get; set; }

    /// <summary>The type of item represented by this element (for choices / polymorphism).</summary>
    public Type? Type { get; set; }

    /// <summary>The XML Schema data type of the items.</summary>
    public string DataType { get; set; } = string.Empty;

    /// <summary>Whether the item element name is namespace-qualified.</summary>
    public XmlSchemaForm Form { get; set; }

    /// <summary>When true (default) null items are written with <c>xsi:nil="true"</c>.</summary>
    public bool IsNullable { get; set; } = true;

    /// <summary>The nesting level this attribute applies to (0 = items of the member's collection).</summary>
    public int NestingLevel
    {
        get => _nestingLevel;
        set
        {
            if (value < 0)
            {
                throw new ArgumentException("NestingLevel must be non-negative.", nameof(value));
            }

            _nestingLevel = value;
        }
    }
}

/// <summary>Controls the XML text of an enum member. Mirrors <c>XmlEnumAttribute</c>.</summary>
[AttributeUsage(AttributeTargets.Field)]
public class XmlEnumAttribute : Attribute
{
    public XmlEnumAttribute()
    {
    }

    public XmlEnumAttribute(string? name) => Name = name;

    public string? Name { get; set; }
}

/// <summary>
/// Registers a derived type for polymorphic serialization. Instances are written with <c>xsi:type="TypeName"</c>.
/// Mirrors <c>XmlIncludeAttribute</c>.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Interface | AttributeTargets.Method, AllowMultiple = true)]
public class XmlIncludeAttribute : Attribute
{
    public XmlIncludeAttribute(Type? type) => Type = type;

    public Type? Type { get; set; }
}

/// <summary>
/// Captures elements that are not mapped to any other member (optionally only those with the given name/namespace).
/// The member type must be <see cref="XmlElement"/>, <see cref="Nodes.XmlElementNode"/>, <see cref="Nodes.XmlNode"/>,
/// or an array / <c>List&lt;T&gt;</c> of them. Mirrors <c>XmlAnyElementAttribute</c>.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter | AttributeTargets.ReturnValue, AllowMultiple = true)]
public class XmlAnyElementAttribute : Attribute
{
    private string? _name;
    private int _order = -1;

    public XmlAnyElementAttribute()
    {
    }

    public XmlAnyElementAttribute(string? name) => _name = name;

    public XmlAnyElementAttribute(string? name, string? ns)
    {
        _name = name;
        Namespace = ns;
    }

    /// <summary>Only elements with this local name are captured (empty = any).</summary>
    public string Name
    {
        get => _name ?? string.Empty;
        set => _name = value;
    }

    /// <summary>Only elements in this namespace are captured (null = any).</summary>
    public string? Namespace { get; set; }

    /// <summary>The explicit order of the member (-1 = declaration order).</summary>
    public int Order
    {
        get => _order;
        set
        {
            if (value < 0)
            {
                throw new ArgumentException("Order must be non-negative.", nameof(value));
            }

            _order = value;
        }
    }
}

/// <summary>
/// Captures attributes that are not mapped to any other member. The member type must be
/// <c>Dictionary&lt;string, string&gt;</c> / <c>IDictionary&lt;string, string&gt;</c> (keyed by qualified name) or
/// <c>List&lt;KeyValuePair&lt;string, string&gt;&gt;</c>. Mirrors <c>XmlAnyAttributeAttribute</c> (which uses
/// <c>System.Xml.XmlAttribute[]</c>).
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter | AttributeTargets.ReturnValue)]
public class XmlAnyAttributeAttribute : Attribute
{
}

/// <summary>
/// Marks an <see cref="XmlSerializerNamespaces"/> member whose prefixes are declared on the element when writing and
/// which receives the element's namespace declarations when reading. Mirrors <c>XmlNamespaceDeclarationsAttribute</c>.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter | AttributeTargets.ReturnValue)]
public class XmlNamespaceDeclarationsAttribute : Attribute
{
}

/// <summary>
/// Names an enum member (or enum array member) whose values identify which element of a choice
/// (multiple <see cref="XmlElementAttribute"/>s) is used. Mirrors <c>XmlChoiceIdentifierAttribute</c>.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter | AttributeTargets.ReturnValue)]
public class XmlChoiceIdentifierAttribute : Attribute
{
    private string? _memberName;

    public XmlChoiceIdentifierAttribute()
    {
    }

    public XmlChoiceIdentifierAttribute(string? name) => _memberName = name;

    public string MemberName
    {
        get => _memberName ?? string.Empty;
        set => _memberName = value;
    }
}

/// <summary>
/// Holds prefix/namespace pairs to declare. Mirrors <c>System.Xml.Serialization.XmlSerializerNamespaces</c>.
/// Used with <see cref="XmlNamespaceDeclarationsAttribute"/> members and <see cref="XmlSerializerOptions.Namespaces"/>.
/// </summary>
/// <remarks>
/// Derives from <see cref="XmlNamespaceList"/>: the bindings are declared on the root element in order and their
/// prefixes are used for elements, attributes and <c>xsi:type</c> values in those namespaces (as System.Xml does).
/// <c>Add("", "")</c> is accepted for compatibility; nothing is declared for it (xsi / xsd are never declared unless needed).
/// </remarks>
public class XmlSerializerNamespaces : XmlNamespaceList
{
    public XmlSerializerNamespaces()
    {
    }

    public XmlSerializerNamespaces(XmlSerializerNamespaces namespaces)
        : base(namespaces ?? throw new ArgumentNullException(nameof(namespaces)))
    {
    }

    public XmlSerializerNamespaces(XmlQualifiedName[] namespaces)
    {
        ArgumentNullException.ThrowIfNull(namespaces);

        foreach (XmlQualifiedName name in namespaces)
        {
            Add(name.Name, name.Namespace);
        }
    }

    /// <summary>Returns the bindings; <see cref="XmlQualifiedName.Name"/> is the prefix.</summary>
    public XmlQualifiedName[] ToArray()
    {
        var result = new XmlQualifiedName[Count];
        int i = 0;
        foreach (KeyValuePair<string, string> pair in this)
        {
            result[i++] = new XmlQualifiedName(pair.Key, pair.Value);
        }

        return result;
    }
}

/// <summary>A name and namespace pair. Mirrors <c>System.Xml.XmlQualifiedName</c>.</summary>
public sealed class XmlQualifiedName : IEquatable<XmlQualifiedName>
{
    public static readonly XmlQualifiedName Empty = new(string.Empty, string.Empty);

    public XmlQualifiedName() : this(string.Empty, string.Empty)
    {
    }

    public XmlQualifiedName(string? name) : this(name, string.Empty)
    {
    }

    public XmlQualifiedName(string? name, string? ns)
    {
        Name = name ?? string.Empty;
        Namespace = ns ?? string.Empty;
    }

    public string Name { get; }
    public string Namespace { get; }
    public bool IsEmpty => Name.Length == 0 && Namespace.Length == 0;

    public bool Equals(XmlQualifiedName? other) => other is not null && Name == other.Name && Namespace == other.Namespace;
    public override bool Equals(object? obj) => Equals(obj as XmlQualifiedName);
    public override int GetHashCode() => Name.GetHashCode() ^ Namespace.GetHashCode();
    public override string ToString() => Namespace.Length == 0 ? Name : Namespace + ":" + Name;

    public static bool operator ==(XmlQualifiedName? a, XmlQualifiedName? b) => a is null ? b is null : a.Equals(b);
    public static bool operator !=(XmlQualifiedName? a, XmlQualifiedName? b) => !(a == b);
}

// ------------------------------------------------------------------------------------------------
// System.Text.Json-style extensions (no System.Xml.Serialization equivalent)
// ------------------------------------------------------------------------------------------------

/// <summary>Includes a non-public property, or a public field when fields are not included, in serialization. Counterpart of <c>JsonIncludeAttribute</c>.</summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
public sealed class XmlIncludeMemberAttribute : Attribute
{
}

/// <summary>Indicates that the member must be present in the XML when deserializing. Counterpart of <c>JsonRequiredAttribute</c>.</summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
public sealed class XmlRequiredAttribute : Attribute
{
}

/// <summary>
/// Sets the <see cref="XmlObjectCreationHandling"/> of a member, or of all members of a type.
/// Counterpart of <c>JsonObjectCreationHandlingAttribute</c>.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Interface | AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
public sealed class XmlObjectCreationHandlingAttribute(XmlObjectCreationHandling handling) : Attribute
{
    /// <summary>Gets the handling to use.</summary>
    public XmlObjectCreationHandling Handling { get; } = handling;
}

/// <summary>
/// Sets how a type treats elements and attributes that map to none of its members, overriding
/// <see cref="XmlSerializerOptions.UnmappedMemberHandling"/> (<see cref="Metadata.XmlTypeInfo.UnmappedMemberHandling"/>).
/// Derived types inherit it. Counterpart of <c>JsonUnmappedMemberHandlingAttribute</c>.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Interface, AllowMultiple = false, Inherited = true)]
public sealed class XmlUnmappedMemberHandlingAttribute(XmlUnmappedMemberHandling unmappedMemberHandling) : Attribute
{
    /// <summary>Gets the handling to use.</summary>
    public XmlUnmappedMemberHandling UnmappedMemberHandling { get; } = unmappedMemberHandling;
}

/// <summary>Specifies the constructor to use when deserializing. Counterpart of <c>JsonConstructorAttribute</c>.</summary>
[AttributeUsage(AttributeTargets.Constructor, AllowMultiple = false)]
public sealed class XmlConstructorAttribute : Attribute
{
}

/// <summary>
/// Specifies the converter type to use for a type or member. Counterpart of <c>JsonConverterAttribute</c>.
/// The converter type must derive from <see cref="XmlConverter"/> and have a public parameterless constructor.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Enum | AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Interface, AllowMultiple = false)]
public class XmlConverterAttribute : Attribute
{
    public XmlConverterAttribute([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)] Type converterType) =>
        ConverterType = converterType;

    protected XmlConverterAttribute()
    {
    }

    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)]
    public Type? ConverterType { get; }

    /// <summary>When overridden, creates a converter for <paramref name="typeToConvert"/> (used when <see cref="ConverterType"/> is null).</summary>
    public virtual XmlConverter? CreateConverter(Type typeToConvert) => null;
}
