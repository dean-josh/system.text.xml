using System.Collections.Generic;
using XmlNext.Text.Xml.Serialization.Metadata;

namespace XmlNext.Text.Xml.Serialization.Converters;

/// <summary>
/// Converters for members of System.Xml models (see <see cref="XmlSerializerOptions.SystemXmlRules"/>), where XmlSerializer
/// writes and reads a value differently from XmlNext.Text.Xml's defaults. Set as the member's converter when its contract
/// is built.
/// </summary>
internal static class SystemXmlRuleConverters
{
    private static readonly SystemXmlCharConverter s_char = new();
    private static readonly NullableConverter<char> s_nullableChar = new(s_char);

    /// <summary><c>char</c> as its number (XmlSerializer and DataContractSerializer).</summary>
    public static XmlConverter Char => s_char;

    /// <summary><c>char?</c> as its number.</summary>
    public static XmlConverter NullableChar => s_nullableChar;

    /// <summary>The converter XmlSerializer's rules give a member of <paramref name="memberType"/>, or null for the usual one.</summary>
    public static XmlConverter? ForMember(Type memberType, Type declaringType, XmlTypeInfo? declaringTypeInfo)
    {
        if (memberType == typeof(char))
        {
            return s_char;
        }

        if (memberType == typeof(char?))
        {
            return s_nullableChar;
        }

        if (memberType == typeof(object))
        {
            return new SystemXmlObjectConverter(declaringType, declaringTypeInfo);
        }

        return null;
    }
}

/// <summary><c>char</c> as XmlSerializer writes it: its UTF-16 code as a number (<c>65</c> for <c>'A'</c>).</summary>
internal sealed class SystemXmlCharConverter : XmlPrimitiveConverter<char>
{
    protected override bool TryParse(ReadOnlySpan<byte> utf8, out char value)
    {
        bool parsed = XmlValueConverter.TryParse(utf8, out ushort number);
        value = (char)number;
        return parsed;
    }

    protected override int Format(char value, Span<byte> destination) => XmlValueConverter.Format((uint)value, destination);
}

/// <summary>
/// An <c>object</c> member as XmlSerializer reads it: an <c>xsi:type</c> of an XML Schema type or of a type included in the
/// declaring type (<c>[XmlInclude]</c>) gives a value of that type; otherwise the element's attributes and child nodes as
/// <c>System.Xml.XmlNode[]</c>. Written as the usual <c>object</c> converter writes it, or the nodes as they are.
/// </summary>
internal sealed class SystemXmlObjectConverter : XmlConverter<object>
{
    private readonly Type _declaringType;
    private readonly XmlTypeInfo? _declaringTypeInfo;
    private List<XmlDerivedType>? _included;

    /// <param name="declaringType">The type whose <c>[XmlInclude]</c>s apply (a service contract, for an operation parameter).</param>
    /// <param name="declaringTypeInfo">Its contract (for its polymorphism options), or null.</param>
    public SystemXmlObjectConverter(Type declaringType, XmlTypeInfo? declaringTypeInfo)
    {
        _declaringType = declaringType;
        _declaringTypeInfo = declaringTypeInfo;
    }

    public override object? Read(ref Utf8XmlReader reader, Type typeToConvert, XmlSerializerOptions options)
    {
        if (TryReadXsiType(ref reader, out string localName, out string ns))
        {
            if ((ns == XmlTypeNames.XsdNamespace || options.IgnoreNamespacesOnRead) && XmlTypeNames.GetXsdType(localName) is { } primitive)
            {
                return options.GetConverterInternal(primitive).ReadAsObject(ref reader, primitive, options);
            }

            foreach (XmlDerivedType included in GetIncludedTypes())
            {
                // A type without an XML type namespace takes the enclosing element's, as for derived types.
                if (included.TypeDiscriminator == localName && (included.TypeNamespace is null || options.IgnoreNamespacesOnRead || included.TypeNamespace == ns))
                {
                    return options.GetConverterInternal(included.DerivedType).ReadAsObject(ref reader, included.DerivedType, options);
                }
            }
        }

        return SystemXmlNodes.ReadAnyType(ref reader);
    }

    public override void Write(Utf8XmlWriter writer, object value, XmlSerializerOptions options)
    {
        if (!SystemXmlNodes.TryWriteAnyType(writer, value))
        {
            options.GetConverterInternal(typeof(object)).WriteAsObject(writer, value, options);
        }
    }

    /// <summary>The types included in the declaring type and its bases (<c>[XmlInclude]</c> of either namespace).</summary>
    private List<XmlDerivedType> GetIncludedTypes()
    {
        if (_included is { } cached)
        {
            return cached;
        }

        var types = new List<XmlDerivedType>();
        if (_declaringTypeInfo?.PolymorphismOptions is { } polymorphism)
        {
            types.AddRange(polymorphism.DerivedTypes);
        }

        for (Type? current = _declaringType; current is not null && current != typeof(object); current = current.BaseType)
        {
            foreach (Type included in SystemXmlAttributes.GetIncludedTypes(current))
            {
                types.Add(new XmlDerivedType(included));
            }

            foreach (object attribute in current.GetCustomAttributes(typeof(XmlIncludeAttribute), inherit: false))
            {
                if (((XmlIncludeAttribute)attribute).Type is { } included)
                {
                    types.Add(new XmlDerivedType(included));
                }
            }
        }

        return _included = types;
    }
}
