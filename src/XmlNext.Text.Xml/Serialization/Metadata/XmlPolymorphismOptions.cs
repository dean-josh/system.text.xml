using System.Collections.Generic;

namespace XmlNext.Text.Xml.Serialization.Metadata;

/// <summary>
/// Defines polymorphic configuration for a base type. Counterpart of <c>JsonPolymorphismOptions</c>.
/// The default resolver populates it from <see cref="XmlIncludeAttribute"/>. Instances of registered derived types are
/// written with <c>xsi:type="TypeName"</c>, as <c>System.Xml.Serialization.XmlSerializer</c> does.
/// </summary>
public sealed class XmlPolymorphismOptions
{
    /// <summary>Gets the registered derived types.</summary>
    public IList<XmlDerivedType> DerivedTypes { get; } = new List<XmlDerivedType>();

    /// <summary>Gets or sets how unregistered derived types are handled when serializing.</summary>
    public XmlUnknownDerivedTypeHandling UnknownDerivedTypeHandling { get; set; }

    /// <summary>Gets or sets whether unknown <c>xsi:type</c> values deserialize as the base type instead of failing.</summary>
    public bool IgnoreUnrecognizedTypeDiscriminators { get; set; }
}

/// <summary>Represents a supported derived type of a polymorphic base type. Counterpart of <c>JsonDerivedType</c>.</summary>
public readonly struct XmlDerivedType
{
    /// <param name="derivedType">The derived type.</param>
    /// <param name="typeDiscriminator">The <c>xsi:type</c> value; defaults to the type's XML type name (<see cref="XmlTypeAttribute"/>).</param>
    /// <param name="typeNamespace">The namespace of the XML type; defaults to <see cref="XmlTypeAttribute.Namespace"/>.</param>
    public XmlDerivedType(Type derivedType, string? typeDiscriminator = null, string? typeNamespace = null)
    {
        DerivedType = derivedType ?? throw new ArgumentNullException(nameof(derivedType));
        TypeDiscriminator = typeDiscriminator ?? XmlTypeNames.GetTypeName(derivedType);
        TypeNamespace = typeNamespace ?? XmlTypeNames.GetTypeNamespace(derivedType);
    }

    public Type DerivedType { get; }

    /// <summary>The local part of the <c>xsi:type</c> value.</summary>
    public string TypeDiscriminator { get; }

    /// <summary>The namespace of the XML type (written with a prefix), or null.</summary>
    public string? TypeNamespace { get; }
}
