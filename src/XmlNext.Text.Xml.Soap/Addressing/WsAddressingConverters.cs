using XmlNext.Text.Xml.Nodes;
using XmlNext.Text.Xml.Serialization;

namespace XmlNext.Text.Xml.Soap.Addressing;

/// <summary>
/// The <c>RelatesTo</c> header of WS-Addressing: the identifier of the message this one relates to and the type of the
/// relationship (null for a reply). Header blocks of this type are read when <c>KnownHeaders.AddWsAddressing()</c> is registered.
/// </summary>
[XmlConverter(typeof(WsRelatesToConverter))]
public sealed class WsRelatesTo
{
    /// <summary>Creates the header value.</summary>
    public WsRelatesTo(string value, string? relationshipType = null)
    {
        ArgumentNullException.ThrowIfNull(value);

        Value = value;
        RelationshipType = relationshipType;
    }

    /// <summary>Gets or sets the message identifier.</summary>
    public string Value { get; set; }

    /// <summary>Gets or sets the relationship type (a URI in 1.0, a QName in August 2004), or null for a reply (the default, which is not written).</summary>
    public string? RelationshipType { get; set; }
}

/// <summary>
/// Converts a <see cref="WsRelatesTo"/>: the <c>RelationshipType</c> attribute and the identifier, inside the element its
/// caller writes. Add a converter for <see cref="WsRelatesTo"/> to <see cref="XmlSerializerOptions.Converters"/> to replace it.
/// </summary>
public sealed class WsRelatesToConverter : XmlConverter<WsRelatesTo>
{
    /// <inheritdoc />
    public override WsRelatesTo? Read(ref Utf8XmlReader reader, Type typeToConvert, XmlSerializerOptions options)
    {
        WsAddressingVersion version = WsAddressingConverters.GetVersion(ref reader);
        reader.TryGetAttribute(WsaNames.RelationshipType, string.Empty, out string? type);
        string? typeNamespace = type is null ? null : reader.LookupNamespace(WsAddressingReader.GetQNamePrefix(type)); // August 2004: a QName
        string value = reader.ReadContentAsString().Trim();
        return new WsRelatesTo(value, WsAddressingReader.NormalizeRelationshipType(type, version, typeNamespace));
    }

    /// <inheritdoc />
    public override void Write(Utf8XmlWriter writer, WsRelatesTo value, XmlSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(value);

        if (value.RelationshipType is not null)
        {
            writer.WriteAttributeString(WsaNames.RelationshipType, value.RelationshipType);
        }

        writer.WriteStringValue(value.Value);
    }
}

/// <summary>
/// Converts a <see cref="WsEndpointReference"/> (<c>From</c>, <c>ReplyTo</c>, <c>FaultTo</c>): the <c>Address</c>, the
/// reference parameters (and in August 2004 the reference properties) and other children, inside the element its caller
/// writes. The WS-Addressing version is the one of the element's namespace (1.0 outside both). Add a converter for
/// <see cref="WsEndpointReference"/> to <see cref="XmlSerializerOptions.Converters"/> to replace it.
/// </summary>
public sealed class WsEndpointReferenceConverter : XmlConverter<WsEndpointReference>
{
    /// <inheritdoc />
    /// <exception cref="WsAddressingException">The endpoint reference has no address, or the address is not a valid URI.</exception>
    public override WsEndpointReference? Read(ref Utf8XmlReader reader, Type typeToConvert, XmlSerializerOptions options)
    {
        WsAddressingVersion version = WsAddressingConverters.GetVersion(ref reader);
        string header = reader.GetLocalName();
        XmlElementNode element = SoapContent.ParseElement(ref reader);
        return WsEndpointReference.Parse(element, header, version);
    }

    /// <inheritdoc />
    public override void Write(Utf8XmlWriter writer, WsEndpointReference value, XmlSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(value);

        WsAddressingVersion version = WsAddressingNamespaces.TryGetVersion(writer.CurrentNamespace, out WsAddressingVersion own) ? own : WsAddressingVersion.WsAddressing10;
        value.WriteContent(writer, version);
    }
}

internal static class WsAddressingConverters
{
    /// <summary>The version of the element the reader is on (1.0 when it is in neither namespace).</summary>
    public static WsAddressingVersion GetVersion(ref Utf8XmlReader reader) =>
        reader.NamespaceUriEquals(WsAddressingNamespaces.WsAddressingAugust2004Utf8) ? WsAddressingVersion.WsAddressingAugust2004 : WsAddressingVersion.WsAddressing10;
}
