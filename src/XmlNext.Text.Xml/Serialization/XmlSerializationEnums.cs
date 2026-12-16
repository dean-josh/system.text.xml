namespace XmlNext.Text.Xml.Serialization;

/// <summary>Controls how members are ignored on serialization. Counterpart of <c>JsonIgnoreCondition</c>.</summary>
/// <remarks>
/// Because XML has no null literal, the serializer default is <see cref="WhenWritingNull"/> (null members are omitted).
/// With <see cref="Never"/>, null members are written as <c>&lt;Name xsi:nil="true" /&gt;</c>.
/// </remarks>
public enum XmlIgnoreCondition
{
    /// <summary>The member is always serialized; null values are written with <c>xsi:nil="true"</c>.</summary>
    Never = 0,
    /// <summary>The member is always ignored.</summary>
    Always = 1,
    /// <summary>The member is ignored when its value is the default for its type (null for reference types).</summary>
    WhenWritingDefault = 2,
    /// <summary>The member is ignored when its value is null.</summary>
    WhenWritingNull = 3,
}

/// <summary>Determines how elements and attributes that don't map to a .NET member are handled. Counterpart of <c>JsonUnmappedMemberHandling</c>.</summary>
public enum XmlUnmappedMemberHandling
{
    /// <summary>Unmapped elements and attributes are skipped (default).</summary>
    Skip = 0,
    /// <summary>Unmapped elements and attributes cause an <see cref="XmlException"/>.</summary>
    Disallow = 1,
}

/// <summary>
/// Determines what an <see cref="object"/> member holds when its element has no <c>xsi:type</c> of a known primitive.
/// Counterpart of <c>JsonUnknownTypeHandling</c>.
/// </summary>
public enum XmlUnknownTypeHandling
{
    /// <summary>A read-only <see cref="XmlNext.Text.Xml.XmlElement"/> of the element (default).</summary>
    XmlElement = 0,
    /// <summary>A mutable <see cref="XmlNext.Text.Xml.Nodes.XmlElementNode"/> of the element.</summary>
    XmlNode = 1,
}

/// <summary>Defines how a derived runtime type that is not registered with <see cref="XmlIncludeAttribute"/> is serialized.</summary>
public enum XmlUnknownDerivedTypeHandling
{
    /// <summary>An unregistered derived type causes an <see cref="InvalidOperationException"/> (as in XmlSerializer).</summary>
    FailSerialization = 0,
    /// <summary>The value is serialized using the nearest registered ancestor (or the declared base type).</summary>
    FallBackToNearestAncestor = 1,
    /// <summary>The value is serialized as the declared base type.</summary>
    FallBackToBaseType = 2,
}

/// <summary>Specifies how a property is represented in XML.</summary>
public enum XmlPropertyKind
{
    /// <summary>A child element (default).</summary>
    Element = 0,
    /// <summary>An attribute of the parent element. Requires a simple type.</summary>
    Attribute = 1,
    /// <summary>The text content of the parent element. Requires a simple type; at most one per type.</summary>
    Text = 2,
    /// <summary>Receives unmapped elements (<see cref="XmlAnyElementAttribute"/>).</summary>
    AnyElement = 3,
    /// <summary>Receives unmapped attributes (<see cref="XmlAnyAttributeAttribute"/>).</summary>
    AnyAttribute = 4,
    /// <summary>Holds the element's namespace declarations (<see cref="XmlNamespaceDeclarationsAttribute"/>).</summary>
    NamespaceDeclarations = 5,
}

/// <summary>
/// Determines how deserialization handles members whose existing value is an object or collection.
/// Counterpart of <c>JsonObjectCreationHandling</c>.
/// </summary>
public enum XmlObjectCreationHandling
{
    /// <summary>A new instance is created and assigned to the member (default).</summary>
    Replace = 0,
    /// <summary>
    /// The existing instance is filled in: object members are read into it and collection items are appended to it.
    /// A null member value is still replaced by a new instance.
    /// </summary>
    Populate = 1,
}
