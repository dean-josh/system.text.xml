using System.Collections.Generic;
using XmlNext.Text.Xml.Serialization.Converters;

namespace XmlNext.Text.Xml.Serialization.Metadata;

/// <summary>
/// One possible element for a member or collection item: element name + namespace + the .NET type it carries.
/// Built from <see cref="XmlElementAttribute"/> / <see cref="XmlArrayItemAttribute"/> (or the defaults).
/// </summary>
internal sealed class XmlElementChoice
{
    private XmlConverter? _converter;

    public XmlElementChoice(string name, string? ns, Type type, string? dataType, bool isNullable)
    {
        if (!XmlCharacters.IsValidQualifiedName(name))
        {
            throw new InvalidOperationException($"'{name}' is not a valid XML element name.");
        }

        Name = name;
        Namespace = ns;
        Type = type;
        DataType = string.IsNullOrEmpty(dataType) ? null : dataType;
        IsNullable = isNullable;
        EncodedName = XmlEncodedName.Create(name);
        int colon = name.IndexOf(':');
        LocalNameUtf8 = Utf8Util.GetBytes(colon < 0 ? name : name.Substring(colon + 1));
    }

    public string Name { get; }

    /// <summary>The element namespace; null means "inherit the namespace of the parent element".</summary>
    public string? Namespace { get; }

    public Type Type { get; }
    public string? DataType { get; }
    public bool IsNullable { get; }
    public XmlEncodedName EncodedName { get; }
    public byte[] LocalNameUtf8 { get; }

    /// <summary>A custom converter (from the member) that takes precedence over the type's converter.</summary>
    public XmlConverter? CustomConverter { get; set; }

    /// <summary>Item mapping applied when <see cref="Type"/> is itself a collection (nested <see cref="XmlArrayItemAttribute"/>s).</summary>
    public XmlItemMapping? NestedItems { get; set; }

    public XmlConverter GetConverter(XmlSerializerOptions options)
    {
        XmlConverter? converter = _converter;
        if (converter is null)
        {
            converter = CustomConverter is not null ? options.ExpandConverter(CustomConverter, Type) : options.GetConverterInternal(Type);
            if (DataType is not null)
            {
                converter = DataTypeConverters.Apply(converter, Type, DataType);
            }

            if (NestedItems is not null && converter is IXmlCollectionConverter collection)
            {
                converter = collection.WithItemMapping(NestedItems);
            }

            _converter = converter;
        }

        return converter;
    }

    public bool Matches(ReadOnlySpan<byte> localName) => LocalNameUtf8.AsSpan().SequenceEqual(localName);

    public override string ToString() => Namespace is null ? Name : "{" + Namespace + "}" + Name;
}

/// <summary>The element choices for the items of a collection (one level), plus the mapping for nested levels.</summary>
internal sealed class XmlItemMapping
{
    public XmlItemMapping(List<XmlElementChoice> choices, XmlItemMapping? nested)
    {
        Choices = choices;
        Nested = nested;
    }

    public List<XmlElementChoice> Choices { get; }
    public XmlItemMapping? Nested { get; }

    /// <summary>
    /// Selects the element for a value: the choice whose type is closest to the runtime type,
    /// falling back to the first choice that can hold the value.
    /// </summary>
    public static XmlElementChoice Select(List<XmlElementChoice> choices, object? value)
    {
        if (choices.Count == 1)
        {
            return choices[0];
        }

        if (value is null)
        {
            // Null is written as xsi:nil on the choice marked IsNullable (reflection does not guarantee attribute order).
            foreach (XmlElementChoice choice in choices)
            {
                if (choice.IsNullable)
                {
                    return choice;
                }
            }

            return choices[0];
        }

        Type runtimeType = value.GetType();
        foreach (XmlElementChoice choice in choices)
        {
            if (choice.Type == runtimeType)
            {
                return choice;
            }
        }

        XmlElementChoice? best = null;
        int bestDistance = int.MaxValue;
        foreach (XmlElementChoice choice in choices)
        {
            if (!choice.Type.IsAssignableFrom(runtimeType))
            {
                continue;
            }

            int distance = 0;
            for (Type? t = runtimeType; t is not null && t != choice.Type; t = t.BaseType)
            {
                distance++;
            }

            if (distance < bestDistance)
            {
                best = choice;
                bestDistance = distance;
            }
        }

        if (best is null)
        {
            throw new InvalidOperationException($"The type '{runtimeType}' was not expected: none of the elements {string.Join(", ", choices)} can hold it. Add an [XmlElement] or [XmlArrayItem] with this Type.");
        }

        return best;
    }

    /// <summary>Finds the choice for an element with the given local name and namespace (local name only when <paramref name="ignoreNamespaces"/>).</summary>
    public static XmlElementChoice? Find(List<XmlElementChoice> choices, ReadOnlySpan<byte> localName, string actualNamespace, string inheritedNamespace, bool ignoreNamespaces = false)
    {
        foreach (XmlElementChoice choice in choices)
        {
            if (choice.Matches(localName) && (ignoreNamespaces || (choice.Namespace ?? inheritedNamespace) == actualNamespace))
            {
                return choice;
            }
        }

        return null;
    }
}
