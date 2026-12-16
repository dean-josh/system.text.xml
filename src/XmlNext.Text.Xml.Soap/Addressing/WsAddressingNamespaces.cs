namespace XmlNext.Text.Xml.Soap.Addressing;

/// <summary>The WS-Addressing versions that can be written and read.</summary>
public enum WsAddressingVersion
{
    /// <summary>
    /// W3C WS-Addressing 1.0 (<c>http://www.w3.org/2005/08/addressing</c>). WCF's <c>Soap11WSAddressing10</c> /
    /// <c>Soap12WSAddressing10</c>.
    /// </summary>
    WsAddressing10 = 0,

    /// <summary>
    /// The August 2004 member submission (<c>http://schemas.xmlsoap.org/ws/2004/08/addressing</c>). WCF's
    /// <c>Soap11WSAddressingAugust2004</c> / <c>Soap12WSAddressingAugust2004</c>.
    /// </summary>
    WsAddressingAugust2004 = 1,
}

/// <summary>Namespace and URI constants of WS-Addressing 1.0 and August 2004, as strings and as UTF-8 bytes.</summary>
public static class WsAddressingNamespaces
{
    /// <summary>The WS-Addressing 1.0 namespace.</summary>
    public const string WsAddressing10 = "http://www.w3.org/2005/08/addressing";

    /// <summary>The WS-Addressing August 2004 namespace.</summary>
    public const string WsAddressingAugust2004 = "http://schemas.xmlsoap.org/ws/2004/08/addressing";

    /// <summary>The anonymous address of WS-Addressing 1.0 (reply on the transport's back channel, e.g. the HTTP response).</summary>
    public const string Anonymous10 = "http://www.w3.org/2005/08/addressing/anonymous";

    /// <summary>The anonymous address of WS-Addressing August 2004.</summary>
    public const string AnonymousAugust2004 = "http://schemas.xmlsoap.org/ws/2004/08/addressing/role/anonymous";

    /// <summary>The WS-Addressing 1.0 address to which nothing is sent.</summary>
    public const string None10 = "http://www.w3.org/2005/08/addressing/none";

    /// <summary>The WS-Addressing 1.0 <c>RelationshipType</c> of a reply (the default).</summary>
    public const string Reply10 = "http://www.w3.org/2005/08/addressing/reply";

    /// <summary>The WS-Addressing 1.0 action of a fault message.</summary>
    public const string Fault10 = "http://www.w3.org/2005/08/addressing/fault";

    /// <summary>The WS-Addressing August 2004 action of a fault message.</summary>
    public const string FaultAugust2004 = "http://schemas.xmlsoap.org/ws/2004/08/addressing/fault";

    /// <summary>UTF-8 bytes of <see cref="WsAddressing10"/>.</summary>
    public static ReadOnlySpan<byte> WsAddressing10Utf8 => "http://www.w3.org/2005/08/addressing"u8;

    /// <summary>UTF-8 bytes of <see cref="WsAddressingAugust2004"/>.</summary>
    public static ReadOnlySpan<byte> WsAddressingAugust2004Utf8 => "http://schemas.xmlsoap.org/ws/2004/08/addressing"u8;

    /// <summary>The namespace of <paramref name="version"/>.</summary>
    public static string GetNamespace(WsAddressingVersion version) => version switch
    {
        WsAddressingVersion.WsAddressing10 => WsAddressing10,
        WsAddressingVersion.WsAddressingAugust2004 => WsAddressingAugust2004,
        _ => throw new ArgumentOutOfRangeException(nameof(version)),
    };

    /// <summary>Gets the version whose namespace is <paramref name="namespaceUri"/>.</summary>
    public static bool TryGetVersion(string? namespaceUri, out WsAddressingVersion version)
    {
        switch (namespaceUri)
        {
            case WsAddressing10:
                version = WsAddressingVersion.WsAddressing10;
                return true;
            case WsAddressingAugust2004:
                version = WsAddressingVersion.WsAddressingAugust2004;
                return true;
            default:
                version = default;
                return false;
        }
    }

    /// <summary>The anonymous address of <paramref name="version"/>.</summary>
    public static string GetAnonymousAddress(WsAddressingVersion version) =>
        version == WsAddressingVersion.WsAddressingAugust2004 ? AnonymousAugust2004 : Anonymous10;

    /// <summary>The action of a fault message in <paramref name="version"/>.</summary>
    public static string GetFaultAction(WsAddressingVersion version) =>
        version == WsAddressingVersion.WsAddressingAugust2004 ? FaultAugust2004 : Fault10;
}

/// <summary>Local names of the WS-Addressing vocabulary, as UTF-8 for allocation-free comparisons while reading.</summary>
internal static class WsaNames
{
    public const string Prefix = "wsa";

    public const string Action = "Action";
    public const string To = "To";
    public const string MessageId = "MessageID";
    public const string RelatesTo = "RelatesTo";
    public const string From = "From";
    public const string ReplyTo = "ReplyTo";
    public const string FaultTo = "FaultTo";
    public const string Address = "Address";
    public const string ReferenceParameters = "ReferenceParameters";
    public const string ReferenceProperties = "ReferenceProperties";
    public const string RelationshipType = "RelationshipType";
    public const string IsReferenceParameter = "IsReferenceParameter";

    /// <summary>The header blocks of a message's addressing properties.</summary>
    public static readonly string[] Headers = [Action, To, MessageId, RelatesTo, From, ReplyTo, FaultTo];

    public static ReadOnlySpan<byte> ActionUtf8 => "Action"u8;
    public static ReadOnlySpan<byte> ToUtf8 => "To"u8;
    public static ReadOnlySpan<byte> MessageIdUtf8 => "MessageID"u8;
    public static ReadOnlySpan<byte> RelatesToUtf8 => "RelatesTo"u8;
    public static ReadOnlySpan<byte> FromUtf8 => "From"u8;
    public static ReadOnlySpan<byte> ReplyToUtf8 => "ReplyTo"u8;
    public static ReadOnlySpan<byte> FaultToUtf8 => "FaultTo"u8;
    public static ReadOnlySpan<byte> IsReferenceParameterUtf8 => "IsReferenceParameter"u8;
}
