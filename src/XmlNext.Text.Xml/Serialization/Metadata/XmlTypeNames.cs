using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using XmlNext.Text.Xml.Nodes;

namespace XmlNext.Text.Xml.Serialization.Metadata;

/// <summary>
/// Computes XML type and element names following the conventions of <c>System.Xml.Serialization.XmlSerializer</c>:
/// XML Schema names for primitives (<c>int</c>, <c>string</c>, ...), <c>ArrayOfX</c> for collections, the CLR type
/// name otherwise (generic arguments appended as <c>NameOfArg1Arg2</c>), overridden by <see cref="XmlTypeAttribute"/>
/// (type name) and <see cref="XmlRootAttribute"/> (root element name).
/// </summary>
internal static class XmlTypeNames
{
    public const string XsdNamespace = XmlNamespaces.Xsd;

    private static readonly Dictionary<Type, string> s_primitiveNames = new Dictionary<Type, string>
    {
        [typeof(string)] = "string",
        [typeof(bool)] = "boolean",
        [typeof(byte)] = "unsignedByte",
        [typeof(sbyte)] = "byte",
        [typeof(short)] = "short",
        [typeof(ushort)] = "unsignedShort",
        [typeof(int)] = "int",
        [typeof(uint)] = "unsignedInt",
        [typeof(long)] = "long",
        [typeof(ulong)] = "unsignedLong",
        [typeof(float)] = "float",
        [typeof(double)] = "double",
        [typeof(decimal)] = "decimal",
        [typeof(char)] = "char",
        [typeof(Guid)] = "guid",
        [typeof(DateTime)] = "dateTime",
        [typeof(DateTimeOffset)] = "dateTimeOffset",
        [typeof(TimeSpan)] = "TimeSpan",
        [typeof(byte[])] = "base64Binary",
        [typeof(Memory<byte>)] = "base64Binary",
        [typeof(ReadOnlyMemory<byte>)] = "base64Binary",
        [typeof(object)] = "anyType",
        [typeof(XmlElement)] = "anyType",
        [typeof(XmlElementNode)] = "anyType",
        [typeof(XmlNode)] = "anyType",
    };

    /// <summary>Types that are written with <c>xsi:type="xsd:name"</c> when they appear in an <c>object</c> member.</summary>
    private static readonly Dictionary<string, Type> s_xsdTypes = new(StringComparer.Ordinal)
    {
        ["string"] = typeof(string),
        ["boolean"] = typeof(bool),
        ["unsignedByte"] = typeof(byte),
        ["byte"] = typeof(sbyte),
        ["short"] = typeof(short),
        ["unsignedShort"] = typeof(ushort),
        ["int"] = typeof(int),
        ["unsignedInt"] = typeof(uint),
        ["long"] = typeof(long),
        ["unsignedLong"] = typeof(ulong),
        ["float"] = typeof(float),
        ["double"] = typeof(double),
        ["decimal"] = typeof(decimal),
        ["dateTime"] = typeof(DateTime),
        ["base64Binary"] = typeof(byte[]),
    };

    // BigInteger (xs:integer), XmlQualifiedName (xs:QName) and Uri (xs:anyURI) are looked up through OptionalTypes, which
    // keeps their assemblies from loading for applications that do not use them.

    public static bool TryGetXsdName(Type type, out string name)
    {
        if (s_primitiveNames.TryGetValue(type, out string? n) && s_xsdTypes.ContainsKey(n))
        {
            name = n;
            return true;
        }

        // xs:anyURI is a type name only, not an xsi:type the reader maps back (as before Uri moved to OptionalTypes).
        if (Converters.OptionalTypes.TryGetXsdName(type) is { } optional && optional != "anyURI")
        {
            name = optional;
            return true;
        }

        name = string.Empty;
        return false;
    }

    public static Type? GetXsdType(string localName) => s_xsdTypes.TryGetValue(localName, out Type? t) ? t : Converters.OptionalTypes.GetXsdType(localName);

    private static Type Unwrap(Type type) => Nullable.GetUnderlyingType(type) ?? type;

    // XmlType / XmlRoot, or System.Xml.Serialization's (svcutil / xsd.exe models).
    private static T? GetAttribute<T>(Type type) where T : Attribute => SystemXmlAttributes.GetTypeAttribute<T>(type);

    /// <summary>The XML type name (<see cref="XmlTypeAttribute.TypeName"/> or the convention-based name).</summary>
    public static string GetTypeName(Type type)
    {
        type = Unwrap(type);

        XmlTypeAttribute? xmlType = GetAttribute<XmlTypeAttribute>(type);
        if (xmlType is not null && xmlType.TypeName.Length > 0)
        {
            return xmlType.TypeName;
        }

        if (s_primitiveNames.TryGetValue(type, out string? name))
        {
            return name;
        }

        if (Converters.OptionalTypes.TryGetXsdName(type) is { } optional)
        {
            return optional;
        }

        if (type.IsArray)
        {
            return "ArrayOf" + Capitalize(GetTypeName(type.GetElementType()!));
        }

        if (IsWellKnownNonGenericList(type))
        {
            return "ArrayOfAnyType"; // as XmlSerializer names ArrayList
        }

        // As XmlSerializer: every collection (a List<T>, a collection class, ...) is an array of its items. Dictionaries,
        // which XmlSerializer does not support, keep their generic names.
        Type? element = GetEnumerableElementType(type);
        bool dictionary = IsDictionary(type);
        if (element is not null && !dictionary && (element != typeof(object) || typeof(System.Collections.ICollection).IsAssignableFrom(type)))
        {
            return "ArrayOf" + Capitalize(GetTypeName(element));
        }

        if (dictionary && type.IsGenericType)
        {
            // Not an XmlSerializer type: the names XmlNext.Text.Xml has always given (XML Schema names of the arguments).
            var dictionaryName = new StringBuilder(StripArity(type.Name)).Append("Of");
            foreach (Type arg in type.GetGenericArguments())
            {
                dictionaryName.Append(Capitalize(GetTypeName(arg)));
            }

            return Sanitize(dictionaryName.ToString());
        }

        return type.IsGenericType ? Sanitize(ClrTypeName(type)) : Sanitize(type.Name);
    }

    private static string StripArity(string name)
    {
        int tick = name.IndexOf('`');
        return tick > 0 ? name.Substring(0, tick) : name;
    }

    /// <summary>
    /// XmlSerializer's name of a generic type: the type name, <c>Of</c>, and the CLR names of the arguments
    /// (<c>PairOfInt32String</c>, <c>WrapperOfListOfInt32</c>, <c>WrapperOfArrayOfInt32</c>).
    /// </summary>
    private static string ClrTypeName(Type type)
    {
        if (type.IsArray)
        {
            return "ArrayOf" + ClrTypeName(type.GetElementType()!);
        }

        if (!type.IsGenericType)
        {
            return type.Name;
        }

        var sb = new StringBuilder(StripArity(type.Name)).Append("Of");
        foreach (Type arg in type.GetGenericArguments())
        {
            sb.Append(ClrTypeName(arg));
        }

        return sb.ToString();
    }

    private static bool IsDictionary(Type type)
    {
        if (typeof(System.Collections.IDictionary).IsAssignableFrom(type))
        {
            return true;
        }

        return type.IsGenericType && type.GetGenericTypeDefinition() is { } definition &&
               (definition == typeof(IDictionary<,>) || definition == typeof(IReadOnlyDictionary<,>));
    }

    /// <summary>The namespace of the XML type (<see cref="XmlTypeAttribute.Namespace"/>), or null.</summary>
    public static string? GetTypeNamespace(Type type) => GetAttribute<XmlTypeAttribute>(Unwrap(type))?.Namespace;

    /// <summary>The root element name (<see cref="XmlRootAttribute.ElementName"/> or the type name).</summary>
    public static string GetRootElementName(Type type)
    {
        XmlRootAttribute? root = GetAttribute<XmlRootAttribute>(Unwrap(type));
        return root is not null && root.ElementName.Length > 0 ? root.ElementName : GetTypeName(type);
    }

    /// <summary>The namespace of the root element (<see cref="XmlRootAttribute.Namespace"/>, else the type namespace).</summary>
    public static string? GetRootNamespace(Type type) => GetAttribute<XmlRootAttribute>(Unwrap(type))?.Namespace ?? GetTypeNamespace(type);

    // The namespace first: ArrayList, Queue and Stack live in System.Collections.NonGeneric, which is not loaded otherwise.
    private static bool IsWellKnownNonGenericList(Type type) => type.Namespace == "System.Collections" && IsWellKnownNonGenericListCore(type);

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static bool IsWellKnownNonGenericListCore(Type type) =>
        type == typeof(System.Collections.ArrayList) || type == typeof(System.Collections.IList) || type == typeof(System.Collections.ICollection) ||
        type == typeof(System.Collections.IEnumerable) || type == typeof(System.Collections.Queue) || type == typeof(System.Collections.Stack);

    /// <summary>Item types of collection types, registered by source-generated contexts (so no interface inspection is needed).</summary>
    private static readonly ConcurrentDictionary<Type, Type> s_registeredElementTypes = new();

    internal static void RegisterElementType(Type collectionType, Type elementType) => s_registeredElementTypes.TryAdd(collectionType, elementType);

    /// <summary>
    /// The T of the first <c>IEnumerable&lt;T&gt;</c> that <paramref name="type"/> implements, or null. Arrays, <c>IEnumerable&lt;T&gt;</c>
    /// itself and collection types registered by a source-generated context need no reflection; other types are inspected
    /// only while reflection-based serialization is enabled.
    /// </summary>
    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = XmlSerializer.ReflectionGuardJustification)]
    internal static Type? GetEnumerableElementType(Type type)
    {
        if (type == typeof(string))
        {
            return null;
        }

        if (type.IsArray)
        {
            return type.GetElementType();
        }

        if (type.IsGenericType && (type.GetGenericTypeDefinition() == typeof(IEnumerable<>) || type.GetGenericTypeDefinition() == typeof(IAsyncEnumerable<>) ||
                                   type.GetGenericTypeDefinition() == typeof(Memory<>) || type.GetGenericTypeDefinition() == typeof(ReadOnlyMemory<>)))
        {
            return type.GetGenericArguments()[0];
        }

        if (s_registeredElementTypes.TryGetValue(type, out Type? registered))
        {
            return registered;
        }

        return XmlSerializer.IsReflectionEnabledByDefault ? FindEnumerableInterface(type) ?? GetNonGenericElementType(type) : null;
    }

    /// <summary>The item type of a non-generic collection: object, or the key/value pair of a non-generic dictionary.</summary>
    private static Type? GetNonGenericElementType(Type type)
    {
        if (typeof(System.Collections.IDictionary).IsAssignableFrom(type))
        {
            return typeof(KeyValuePair<object, object>);
        }

        return typeof(System.Collections.IEnumerable).IsAssignableFrom(type) ? typeof(object) : null;
    }

    [RequiresUnreferencedCode(XmlSerializer.SerializationUnreferencedCodeMessage)]
    private static Type? FindEnumerableInterface(Type type)
    {
        foreach (Type i in type.GetInterfaces())
        {
            if (i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEnumerable<>))
            {
                return i.GetGenericArguments()[0];
            }
        }

        foreach (Type i in type.GetInterfaces())
        {
            if (i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IAsyncEnumerable<>))
            {
                return i.GetGenericArguments()[0];
            }
        }

        return null;
    }

    private static string Capitalize(string name) =>
        name.Length == 0 || char.IsUpper(name[0]) ? name : char.ToUpperInvariant(name[0]) + name.Substring(1);

    /// <summary>Removes characters that are not valid in XML names (e.g. from nested or compiler-generated type names).</summary>
    private static string Sanitize(string name)
    {
        var sb = new StringBuilder(name.Length);
        foreach (char c in name)
        {
            if (char.IsLetterOrDigit(c) || c is '_' or '-' or '.')
            {
                sb.Append(c);
            }
        }

        if (sb.Length == 0 || char.IsDigit(sb[0]) || sb[0] == '-' || sb[0] == '.')
        {
            sb.Insert(0, '_');
        }

        return sb.ToString();
    }
}
