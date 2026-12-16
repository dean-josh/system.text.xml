namespace XmlNext.Text.Xml.Soap;

/// <summary>
/// Namespace URIs of SOAP 1.1 and 1.2, as strings and as UTF-8 bytes (no allocation). Counterpart of
/// <see cref="XmlNamespaces"/>.
/// </summary>
public static class SoapNamespaces
{
    /// <summary>The SOAP 1.1 envelope namespace.</summary>
    public const string Soap11Envelope = "http://schemas.xmlsoap.org/soap/envelope/";

    /// <summary>The SOAP 1.2 envelope namespace.</summary>
    public const string Soap12Envelope = "http://www.w3.org/2003/05/soap-envelope";

    /// <summary>The SOAP 1.1 encoding namespace (<c>encodingStyle</c>, <c>soapenc:</c>).</summary>
    public const string Soap11Encoding = "http://schemas.xmlsoap.org/soap/encoding/";

    /// <summary>The SOAP 1.2 encoding namespace.</summary>
    public const string Soap12Encoding = "http://www.w3.org/2003/05/soap-encoding";

    /// <summary>The SOAP 1.1 <c>actor</c> URI that targets the next SOAP node.</summary>
    public const string Soap11ActorNext = "http://schemas.xmlsoap.org/soap/actor/next";

    /// <summary>The SOAP 1.2 <c>role</c> URI that targets the next SOAP node.</summary>
    public const string Soap12RoleNext = "http://www.w3.org/2003/05/soap-envelope/role/next";

    /// <summary>The SOAP 1.2 <c>role</c> URI that targets no SOAP node.</summary>
    public const string Soap12RoleNone = "http://www.w3.org/2003/05/soap-envelope/role/none";

    /// <summary>The SOAP 1.2 <c>role</c> URI that targets the ultimate receiver (the same as no role).</summary>
    public const string Soap12RoleUltimateReceiver = "http://www.w3.org/2003/05/soap-envelope/role/ultimateReceiver";

    /// <summary>UTF-8 bytes of <see cref="Soap11Envelope"/>.</summary>
    public static ReadOnlySpan<byte> Soap11EnvelopeUtf8 => "http://schemas.xmlsoap.org/soap/envelope/"u8;

    /// <summary>UTF-8 bytes of <see cref="Soap12Envelope"/>.</summary>
    public static ReadOnlySpan<byte> Soap12EnvelopeUtf8 => "http://www.w3.org/2003/05/soap-envelope"u8;

    /// <summary>UTF-8 bytes of <see cref="Soap11Encoding"/>.</summary>
    public static ReadOnlySpan<byte> Soap11EncodingUtf8 => "http://schemas.xmlsoap.org/soap/encoding/"u8;

    /// <summary>UTF-8 bytes of <see cref="Soap12Encoding"/>.</summary>
    public static ReadOnlySpan<byte> Soap12EncodingUtf8 => "http://www.w3.org/2003/05/soap-encoding"u8;

    /// <summary>The envelope namespace of <paramref name="version"/>.</summary>
    public static string GetEnvelopeNamespace(SoapVersion version) => version switch
    {
        SoapVersion.Soap11 => Soap11Envelope,
        SoapVersion.Soap12 => Soap12Envelope,
        _ => throw new ArgumentOutOfRangeException(nameof(version)),
    };

    /// <summary>Gets the SOAP version whose envelope namespace is <paramref name="envelopeNamespace"/>.</summary>
    public static bool TryGetVersion(string? envelopeNamespace, out SoapVersion version)
    {
        switch (envelopeNamespace)
        {
            case Soap11Envelope:
                version = SoapVersion.Soap11;
                return true;
            case Soap12Envelope:
                version = SoapVersion.Soap12;
                return true;
            default:
                version = default;
                return false;
        }
    }
}

/// <summary>Local names of the envelope vocabulary, as UTF-8 for allocation-free comparisons while reading.</summary>
internal static class SoapNames
{
    public static ReadOnlySpan<byte> Envelope => "Envelope"u8;
    public static ReadOnlySpan<byte> Header => "Header"u8;
    public static ReadOnlySpan<byte> Body => "Body"u8;
    public static ReadOnlySpan<byte> Fault => "Fault"u8;
    public static ReadOnlySpan<byte> MustUnderstand => "mustUnderstand"u8;
    public static ReadOnlySpan<byte> Actor => "actor"u8;
    public static ReadOnlySpan<byte> Role => "role"u8;
    public static ReadOnlySpan<byte> Relay => "relay"u8;

    // SOAP 1.1 fault children (unqualified).
    public static ReadOnlySpan<byte> FaultCode => "faultcode"u8;
    public static ReadOnlySpan<byte> FaultString => "faultstring"u8;
    public static ReadOnlySpan<byte> FaultActor => "faultactor"u8;
    public static ReadOnlySpan<byte> Detail11 => "detail"u8;

    // SOAP 1.2 fault children (in the envelope namespace).
    public static ReadOnlySpan<byte> Code => "Code"u8;
    public static ReadOnlySpan<byte> Value => "Value"u8;
    public static ReadOnlySpan<byte> Subcode => "Subcode"u8;
    public static ReadOnlySpan<byte> Reason => "Reason"u8;
    public static ReadOnlySpan<byte> Text => "Text"u8;
    public static ReadOnlySpan<byte> Node => "Node"u8;
    public static ReadOnlySpan<byte> Role12 => "Role"u8;
    public static ReadOnlySpan<byte> Detail12 => "Detail"u8;

    public static ReadOnlySpan<byte> XmlNamespace => "http://www.w3.org/XML/1998/namespace"u8;
    public static ReadOnlySpan<byte> Lang => "lang"u8;

    public static ReadOnlySpan<byte> EnvelopeNamespace(SoapVersion version) =>
        version == SoapVersion.Soap11 ? SoapNamespaces.Soap11EnvelopeUtf8 : SoapNamespaces.Soap12EnvelopeUtf8;
}
