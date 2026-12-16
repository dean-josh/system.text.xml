namespace XmlNext.Text.Xml;

/// <summary>
/// Well-known namespace URIs, as <see cref="string"/> constants and as UTF-8 bytes.
/// </summary>
/// <remarks>
/// The reader and <see cref="XmlDocument"/> return these exact string instances when they read one of these URIs,
/// so no string is allocated for them and comparing against the constants hits the reference-equality fast path.
/// Use the <c>Utf8</c> properties to compare raw UTF-8 without creating strings.
/// </remarks>
public static class XmlNamespaces
{
    /// <summary>The namespace bound to the <c>xml</c> prefix (<c>xml:lang</c>, <c>xml:space</c>).</summary>
    public const string Xml = "http://www.w3.org/XML/1998/namespace";

    /// <summary>The namespace of namespace declarations (<c>xmlns</c>, <c>xmlns:p</c>).</summary>
    public const string Xmlns = "http://www.w3.org/2000/xmlns/";

    /// <summary>XML Schema instance (<c>xsi:type</c>, <c>xsi:nil</c>, <c>xsi:schemaLocation</c>).</summary>
    public const string Xsi = "http://www.w3.org/2001/XMLSchema-instance";

    /// <summary>XML Schema (built-in types such as <c>xsd:int</c>).</summary>
    public const string Xsd = "http://www.w3.org/2001/XMLSchema";

    /// <summary>UTF-8 bytes of <see cref="Xml"/>.</summary>
    public static ReadOnlySpan<byte> XmlUtf8 => "http://www.w3.org/XML/1998/namespace"u8;

    /// <summary>UTF-8 bytes of <see cref="Xmlns"/>.</summary>
    public static ReadOnlySpan<byte> XmlnsUtf8 => "http://www.w3.org/2000/xmlns/"u8;

    /// <summary>UTF-8 bytes of <see cref="Xsi"/>.</summary>
    public static ReadOnlySpan<byte> XsiUtf8 => "http://www.w3.org/2001/XMLSchema-instance"u8;

    /// <summary>UTF-8 bytes of <see cref="Xsd"/>.</summary>
    public static ReadOnlySpan<byte> XsdUtf8 => "http://www.w3.org/2001/XMLSchema"u8;

    /// <summary>Returns the constant instance when <paramref name="utf8"/> is a well-known namespace URI, otherwise null.</summary>
    // All well-known URIs start with "http://www.w3.org/" and differ in length, so length picks the candidate.
    internal static string? GetWellKnown(ReadOnlySpan<byte> utf8) => utf8.Length switch
    {
        41 when utf8.SequenceEqual(XsiUtf8) => Xsi,
        32 when utf8.SequenceEqual(XsdUtf8) => Xsd,
        36 when utf8.SequenceEqual(XmlUtf8) => Xml,
        29 when utf8.SequenceEqual(XmlnsUtf8) => Xmlns,
        _ => null,
    };
}
