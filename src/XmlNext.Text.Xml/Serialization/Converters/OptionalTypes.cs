using System.Runtime.CompilerServices;

namespace XmlNext.Text.Xml.Serialization.Converters;

/// <summary>
/// The built-in types from System.Private.Xml (<c>XmlQualifiedName</c>, the System.Xml DOM), System.Runtime.Numerics
/// (<c>BigInteger</c>) and System.Private.Uri (<c>Uri</c>). They are referenced only from methods of this class that run
/// for such types (checked by name first, one assembly per method), so applications that do not use them never load
/// those assemblies: loading them would cost startup time.
/// </summary>
internal static class OptionalTypes
{
    private enum Origin
    {
        None,
        Xml,
        Numerics,
        Uri,
    }

    private static Origin GetOrigin(Type type) => type.Namespace switch
    {
        "System.Xml" => Origin.Xml,
        "System.Numerics" => Origin.Numerics,
        "System" when type.Name == "Uri" => Origin.Uri,
        _ => Origin.None,
    };

    /// <summary>Whether the type is <see cref="Uri"/> (without loading System.Private.Uri for other types).</summary>
    public static bool IsUri(Type type) => GetOrigin(type) == Origin.Uri && IsUriCore(type);

    /// <summary>The built-in converter of one of these types, or null.</summary>
    public static XmlConverter? TryGetConverter(Type type) => GetOrigin(type) switch
    {
        Origin.Xml => GetXmlConverter(type),
        Origin.Numerics => GetNumericsConverter(type),
        Origin.Uri => GetUriConverter(type),
        _ => null,
    };

    /// <summary>The XML Schema type name of one of these types (<c>QName</c>, <c>integer</c>, <c>anyURI</c>), or null.</summary>
    public static string? TryGetXsdName(Type type) => GetOrigin(type) switch
    {
        Origin.Xml => IsQualifiedName(type) ? "QName" : null,
        Origin.Numerics => IsBigInteger(type) ? "integer" : null,
        Origin.Uri => IsUriCore(type) ? "anyURI" : null,
        _ => null,
    };

    /// <summary>The type of an XML Schema name that maps to one of these types, or null.</summary>
    public static Type? GetXsdType(string localName) => localName switch
    {
        "integer" => GetBigIntegerType(),
        "QName" => GetQualifiedNameType(),
        _ => null,
    };

    // System.Private.Xml

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static XmlConverter? GetXmlConverter(Type type) =>
        type == typeof(System.Xml.XmlQualifiedName) ? XmlConverters.QualifiedName :
        type == typeof(System.Xml.XmlElement) ? XmlConverters.Element :
        type == typeof(System.Xml.XmlNode) ? XmlConverters.Node :
        null;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool IsQualifiedName(Type type) => type == typeof(System.Xml.XmlQualifiedName);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Type GetQualifiedNameType() => typeof(System.Xml.XmlQualifiedName);

    private static class XmlConverters
    {
        public static readonly XmlConverter QualifiedName = new XmlQualifiedNameConverter();
        public static readonly XmlConverter Element = new SystemXmlElementConverter();
        public static readonly XmlConverter Node = new SystemXmlNodeConverter();
    }

    // System.Runtime.Numerics

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static XmlConverter? GetNumericsConverter(Type type) => type == typeof(System.Numerics.BigInteger) ? NumericsConverters.BigInteger : null;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool IsBigInteger(Type type) => type == typeof(System.Numerics.BigInteger);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Type GetBigIntegerType() => typeof(System.Numerics.BigInteger);

    private static class NumericsConverters
    {
        public static readonly XmlConverter BigInteger = new BigIntegerConverter();
    }

    // System.Private.Uri

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static XmlConverter? GetUriConverter(Type type) => type == typeof(Uri) ? UriConverters.Uri : null;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool IsUriCore(Type type) => type == typeof(Uri);

    private static class UriConverters
    {
        public static readonly XmlConverter Uri = new UriConverter();
    }
}
