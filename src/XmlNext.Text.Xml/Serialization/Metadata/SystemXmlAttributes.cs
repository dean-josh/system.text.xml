using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using SX = System.Xml.Serialization;

namespace XmlNext.Text.Xml.Serialization.Metadata;

/// <summary>
/// Reads the attributes of System.Xml.Serialization (as written on xsd.exe / dotnet-svcutil models) as the XmlNext.Text.Xml
/// attributes of the same names, so unchanged models are serialized as XmlSerializer serializes them.
/// </summary>
/// <remarks>
/// The attributes are translated once, when a contract is built (from reflection or from source-generated metadata);
/// serialization itself is unaffected. When a member or type has both, the XmlNext.Text.Xml attribute of a kind wins over
/// the System.Xml.Serialization one. The SOAP-encoding attributes (<c>SoapElement</c>, ...) are not supported, as for the
/// XmlNext.Text.Xml attributes.
/// </remarks>
internal static class SystemXmlAttributes
{
    private const string Namespace = "System.Xml.Serialization";

    /// <summary>
    /// The attributes with those of System.Xml.Serialization translated (the same array when there are none);
    /// <paramref name="found"/> tells whether any was found.
    /// </summary>
    public static Attribute[] Translate(Attribute[] attributes, out bool found)
    {
        found = false;
        List<Attribute>? result = null;
        for (int i = 0; i < attributes.Length; i++)
        {
            Attribute attribute = attributes[i];
            Attribute? translated = attribute.GetType().Namespace == Namespace ? Translate(attribute) : null;
            if (translated is null)
            {
                result?.Add(attribute);
                continue;
            }

            found = true;
            if (result is null)
            {
                result = new List<Attribute>(attributes.Length);
                for (int j = 0; j < i; j++)
                {
                    result.Add(attributes[j]);
                }
            }

            if (!HasOwn(attributes, translated.GetType()))
            {
                result.Add(translated);
            }
        }

        return result is null ? attributes : result.ToArray();
    }

    /// <summary>Whether the array has a XmlNext.Text.Xml attribute of exactly <paramref name="type"/>.</summary>
    private static bool HasOwn(Attribute[] attributes, Type type)
    {
        foreach (Attribute attribute in attributes)
        {
            if (attribute.GetType() == type)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The XmlNext.Text.Xml attribute for a System.Xml.Serialization one, or null when it has none.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static Attribute? Translate(Attribute attribute)
    {
        switch (attribute)
        {
            case SX.XmlElementAttribute e:
                var element = new XmlElementAttribute(e.ElementName, e.Type)
                {
                    Namespace = e.Namespace,
                    DataType = e.DataType ?? string.Empty,
                    Form = (XmlSchemaForm)(int)e.Form,
                };
                if (IsNullableSpecified(e))
                {
                    element.IsNullable = e.IsNullable; // not set: a Nullable<T> member is nillable (XmlSerializer)
                }

                if (e.Order >= 0)
                {
                    element.Order = e.Order;
                }

                return element;
            case SX.XmlAttributeAttribute a:
                return new XmlAttributeAttribute(a.AttributeName, a.Type)
                {
                    Namespace = a.Namespace,
                    DataType = a.DataType ?? string.Empty,
                    Form = (XmlSchemaForm)(int)a.Form,
                };
            case SX.XmlArrayItemAttribute item:
                return new XmlArrayItemAttribute(item.ElementName, item.Type)
                {
                    Namespace = item.Namespace,
                    DataType = item.DataType ?? string.Empty,
                    Form = (XmlSchemaForm)(int)item.Form,

                    // Not set means nillable items for reference and nullable types, as in XmlSerializer (and our default).
                    IsNullable = item.IsNullable || !IsNullableSpecified(item),
                    NestingLevel = item.NestingLevel,
                };
            case SX.XmlArrayAttribute array:
                var xmlArray = new XmlArrayAttribute(array.ElementName)
                {
                    Namespace = array.Namespace,
                    Form = (XmlSchemaForm)(int)array.Form,
                    IsNullable = array.IsNullable,
                };
                if (array.Order >= 0)
                {
                    xmlArray.Order = array.Order;
                }

                return xmlArray;
            case SX.XmlTextAttribute text:
                return new XmlTextAttribute(text.Type) { DataType = text.DataType ?? string.Empty };
            case SX.XmlIgnoreAttribute:
                return new XmlIgnoreAttribute();
            case SX.XmlAnyElementAttribute any:
                var anyElement = new XmlAnyElementAttribute(string.IsNullOrEmpty(any.Name) ? null : any.Name, any.Namespace);
                if (any.Order >= 0)
                {
                    anyElement.Order = any.Order;
                }

                return anyElement;
            case SX.XmlAnyAttributeAttribute:
                return new XmlAnyAttributeAttribute();
            case SX.XmlNamespaceDeclarationsAttribute:
                return new XmlNamespaceDeclarationsAttribute();
            case SX.XmlChoiceIdentifierAttribute choice:
                return new XmlChoiceIdentifierAttribute(choice.MemberName);
            case SX.XmlEnumAttribute enumAttribute:
                return new XmlEnumAttribute(enumAttribute.Name);
            case SX.XmlIncludeAttribute include:
                return new XmlIncludeAttribute(include.Type);
            case SX.XmlRootAttribute root:
                return new XmlRootAttribute(root.ElementName)
                {
                    Namespace = root.Namespace,
                    DataType = root.DataType ?? string.Empty,
                    IsNullable = root.IsNullable,
                };
            case SX.XmlTypeAttribute type:
                return new XmlTypeAttribute(type.TypeName)
                {
                    Namespace = type.Namespace,
                    IncludeInSchema = type.IncludeInSchema,
                    AnonymousType = type.AnonymousType,
                };
            default:
                return null; // SOAP-encoding attributes, XmlSerializerAssembly, XmlSchemaProvider, ...
        }
    }

    private static bool IsNullableSpecified(SX.XmlArrayItemAttribute item) =>
        NullableSpecified.ArrayItem?.GetValue(item) is bool specified ? specified : item.IsNullable;

    private static bool IsNullableSpecified(SX.XmlElementAttribute element) =>
        NullableSpecified.Element?.GetValue(element) is bool specified ? specified : element.IsNullable;

    // XmlSerializer tells "IsNullable = false" apart from "not set" with these internal properties.
    private static class NullableSpecified
    {
        public static readonly PropertyInfo? ArrayItem =
            typeof(SX.XmlArrayItemAttribute).GetProperty("IsNullableSpecified", BindingFlags.Instance | BindingFlags.NonPublic);

        public static readonly PropertyInfo? Element =
            typeof(SX.XmlElementAttribute).GetProperty("IsNullableSpecified", BindingFlags.Instance | BindingFlags.NonPublic);
    }

    // Startup: the System.Xml.Serialization types live in System.Private.Xml, which applications that only use the
    // XmlNext.Text.Xml attributes never need to load. So a member's attributes are first checked by the namespace of their
    // types (attributes it does not have are never loaded), and only the methods below that run for System.Xml models
    // refer to those types. GetCustomAttributes is used rather than GetCustomAttributesData: it is the path the attribute
    // lookups already take, so it costs no extra startup code.
    // One scan per type tells which kinds of attributes it has (its own, not its bases'): System.Xml.Serialization's,
    // System.Runtime.Serialization's, and XmlNext.Text.Xml's [XmlType] / [XmlRoot]. A source-generated context registers the
    // kinds of its types (found at compile time), so they are never scanned.
    // Values are boxed (shared instances): a dictionary of reference types reuses the startup code other caches already
    // compiled (and ReadyToRun precompiled), where one of int would need its own.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Type, object> s_typeAttributeKinds = new();
    private static readonly object[] s_boxedKinds = [0, 1, 2, 3, 4, 5, 6, 7];
    public const int SystemXmlKind = 1;
    public const int DataContractKind = 2;
    public const int NamingKind = 4;

    private static int GetTypeAttributeKinds(Type type) => (int)s_typeAttributeKinds.GetOrAdd(type, static t =>
    {
        int kinds = 0;
        foreach (object attribute in t.GetCustomAttributes(inherit: false))
        {
            if (attribute is XmlTypeAttribute or XmlRootAttribute)
            {
                kinds |= NamingKind;
                continue;
            }

            string? ns = attribute.GetType().Namespace;
            kinds |= ns == Namespace ? SystemXmlKind : ns == DataContractAttributes.AttributeNamespace ? DataContractKind : 0;
        }

        return s_boxedKinds[kinds];
    });

    /// <summary>Records the attribute kinds of types found by the source generator (so they are not scanned at run time).</summary>
    public static void RegisterTypeAttributeKinds(Type[] types, byte[] kinds)
    {
        for (int i = 0; i < types.Length; i++)
        {
            s_typeAttributeKinds.TryAdd(types[i], s_boxedKinds[kinds[i] & 7]);
        }
    }

    /// <summary>Whether the type itself (not its bases) has System.Xml.Serialization attributes. Cached.</summary>
    private static bool HasOwnSystemXmlAttributes(Type type) => (GetTypeAttributeKinds(type) & SystemXmlKind) != 0;

    /// <summary>Whether the type itself (not its bases) has System.Runtime.Serialization attributes. Cached (the same scan).</summary>
    public static bool HasOwnDataContractAttributes(Type type) => (GetTypeAttributeKinds(type) & DataContractKind) != 0;

    private static bool HasSystemXmlData(MemberInfo member)
    {
        foreach (object attribute in member.GetCustomAttributes(inherit: false))
        {
            if (attribute.GetType().Namespace == Namespace)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The XmlNext.Text.Xml attribute <typeparamref name="T"/> of a type, or the translated System.Xml.Serialization one
    /// (<see cref="XmlTypeAttribute"/>, <see cref="XmlRootAttribute"/>).
    /// </summary>
    public static T? GetTypeAttribute<T>(Type type) where T : Attribute
    {
        int kinds = GetTypeAttributeKinds(type);
        bool naming = typeof(T) == typeof(XmlTypeAttribute) || typeof(T) == typeof(XmlRootAttribute);
        if ((!naming || (kinds & NamingKind) != 0) && Attribute.GetCustomAttribute(type, typeof(T), inherit: false) is T own)
        {
            return own;
        }

        return (kinds & SystemXmlKind) != 0 ? (T?)GetSystemXmlTypeAttribute(type, typeof(T)) : null;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Attribute? GetSystemXmlTypeAttribute(Type type, Type ownAttributeType)
    {
        Type? counterpart = ownAttributeType == typeof(XmlTypeAttribute) ? typeof(SX.XmlTypeAttribute)
            : ownAttributeType == typeof(XmlRootAttribute) ? typeof(SX.XmlRootAttribute)
            : null;
        return counterpart is not null && Attribute.GetCustomAttribute(type, counterpart, inherit: false) is Attribute other ? Translate(other) : null;
    }

    /// <summary>Whether the type or one of its base types carries System.Xml.Serialization attributes.</summary>
    public static bool HasTypeAttributes(Type type)
    {
        for (Type? current = type; current is not null && current != typeof(object) && current != typeof(ValueType); current = current.BaseType)
        {
            if (HasOwnSystemXmlAttributes(current))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The XML name of an enum field: <see cref="XmlEnumAttribute"/> or System.Xml.Serialization's, else the field name.</summary>
    /// <remarks>As XmlSerializer: <c>[XmlEnum]</c> without a name keeps the field name, <c>[XmlEnum("")]</c> is the empty value.</remarks>
    public static string GetEnumName(FieldInfo field)
    {
        if (((XmlEnumAttribute?)Attribute.GetCustomAttribute(field, typeof(XmlEnumAttribute)))?.Name is { } name)
        {
            return name;
        }

        if (HasSystemXmlData(field) && GetSystemXmlEnumName(field) is { } systemXmlName)
        {
            return systemXmlName;
        }

        return field.Name;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string? GetSystemXmlEnumName(FieldInfo field) =>
        ((SX.XmlEnumAttribute?)Attribute.GetCustomAttribute(field, typeof(SX.XmlEnumAttribute)))?.Name;

    /// <summary>The types of System.Xml.Serialization's <c>[XmlInclude]</c> on a type.</summary>
    public static IEnumerable<Type> GetIncludedTypes(Type type) =>
        HasOwnSystemXmlAttributes(type) ? GetSystemXmlIncludedTypes(type) : Array.Empty<Type>();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static List<Type> GetSystemXmlIncludedTypes(Type type)
    {
        var result = new List<Type>();
        foreach (object attribute in type.GetCustomAttributes(typeof(SX.XmlIncludeAttribute), inherit: false))
        {
            if (((SX.XmlIncludeAttribute)attribute).Type is { } included)
            {
                result.Add(included);
            }
        }

        return result;
    }
}
