using System.Reflection;

namespace XmlNext.Text.Xml.Serialization.Metadata;

/// <summary>
/// Describes a parameter of the constructor a contract creates instances with (<see cref="XmlPropertyInfo.AssociatedParameter"/>),
/// for contract modifiers. Counterpart of <c>JsonParameterInfo</c>.
/// </summary>
public sealed class XmlParameterInfo
{
    private readonly XmlConstructorParameterMetadata _metadata;

    internal XmlParameterInfo(Type declaringType, int position, XmlConstructorParameterMetadata metadata)
    {
        DeclaringType = declaringType;
        Position = position;
        _metadata = metadata;
    }

    /// <summary>Gets the type whose constructor has the parameter.</summary>
    public Type DeclaringType { get; }

    /// <summary>Gets the zero-based position of the parameter.</summary>
    public int Position { get; }

    /// <summary>Gets the name of the parameter.</summary>
    public string Name => _metadata.Name;

    /// <summary>Gets the type of the parameter.</summary>
    public Type ParameterType => _metadata.ParameterType;

    /// <summary>Gets whether the parameter has a default value (and so is not required).</summary>
    public bool HasDefaultValue => _metadata.IsOptional;

    /// <summary>Gets the value passed when the XML has none: the declared default, or the type's default.</summary>
    public object? DefaultValue => _metadata.DefaultValue;

    /// <summary>Gets whether the parameter accepts null (from nullable annotations; true when they are not respected or unknown).</summary>
    public bool IsNullable => _metadata.IsNullable;

    /// <summary>Gets the parameter's attributes (its <see cref="ParameterInfo"/> by reflection; null from source-generated code).</summary>
    public ICustomAttributeProvider? AttributeProvider => _metadata.AttributeProvider;
}
