using XmlNext.Text.Xml.Nodes;
using XmlNext.Text.Xml.Serialization;

namespace XmlNext.Text.Xml.Soap.Security;

/// <summary>
/// Converts a <see cref="WsSecurityHeader"/>: the content of the <c>wsse:Security</c> element its caller writes (the SOAP
/// attributes are the header block's). The timestamp and the username token are written and read by the converters of
/// <see cref="WsTimestamp"/> and <see cref="WsUsernameToken"/> in the serializer options, so either can be replaced on its own.
/// Add a converter for <see cref="WsSecurityHeader"/> to <see cref="XmlSerializerOptions.Converters"/> to replace this one.
/// </summary>
public sealed class WsSecurityHeaderConverter : XmlConverter<WsSecurityHeader>
{
    /// <inheritdoc />
    /// <exception cref="WsSecurityException">A token or the timestamp is not valid.</exception>
    public override WsSecurityHeader? Read(ref Utf8XmlReader reader, Type typeToConvert, XmlSerializerOptions options)
    {
        var header = new WsSecurityHeader();
        while (reader.Read())
        {
            if (reader.TokenType == XmlTokenType.StartElement)
            {
                if (header.Timestamp is null && reader.LocalNameEquals("Timestamp") && reader.NamespaceUriEquals(WsSecurityNamespaces.Wsu))
                {
                    header.Timestamp = ReadChild<WsTimestamp>(ref reader, options);
                }
                else if (header.UsernameToken is null && reader.LocalNameEquals("UsernameToken") && reader.NamespaceUriEquals(WsSecurityNamespaces.Wsse))
                {
                    header.UsernameToken = ReadChild<WsUsernameToken>(ref reader, options);
                }
                else
                {
                    // Other tokens, signatures, ...: kept as XML, with the declarations in scope (except unused envelope ones).
                    header.AdditionalElements.Add(WsXml.RemoveUnusedEnvelopeDeclarations(XmlNode.Parse(ref reader)));
                }
            }
            else if (reader.TokenType == XmlTokenType.EndElement)
            {
                break; // </wsse:Security>
            }
        }

        return header;
    }

    /// <inheritdoc />
    public override void Write(Utf8XmlWriter writer, WsSecurityHeader value, XmlSerializerOptions options)
    {
        if (value is null)
        {
            throw new ArgumentNullException(nameof(value));
        }

        writer.WriteNamespaceDeclaration("wsu", WsSecurityNamespaces.Wsu);
        if (value.Timestamp is not null)
        {
            WriteChild(writer, "wsu", "Timestamp", WsSecurityNamespaces.Wsu, value.Timestamp, options);
        }

        if (value.UsernameToken is not null)
        {
            WriteChild(writer, "wsse", "UsernameToken", WsSecurityNamespaces.Wsse, value.UsernameToken, options);
        }

        foreach (XmlElementNode element in value.AdditionalElements)
        {
            element.WriteTo(writer);
        }
    }

    private static T ReadChild<T>(ref Utf8XmlReader reader, XmlSerializerOptions options)
        where T : class
    {
        var converter = (XmlConverter<T>)options.GetConverter(typeof(T));
        return converter.Read(ref reader, typeof(T), options)
            ?? throw new WsSecurityException(WsSecurityFaultCodes.InvalidSecurity, $"The {typeof(T).Name} could not be read.");
    }

    private static void WriteChild<T>(Utf8XmlWriter writer, string prefix, string localName, string ns, T value, XmlSerializerOptions options)
    {
        var converter = (XmlConverter<T>)options.GetConverter(typeof(T));
        writer.WriteStartElement(prefix, localName, ns);
        converter.Write(writer, value, options);
        writer.WriteEndElement();
    }
}

/// <summary>
/// Converts a <see cref="WsTimestamp"/>: the content of the <c>wsu:Timestamp</c> element (<c>wsu:Id</c>, <c>Created</c>,
/// <c>Expires</c>). Add a converter for <see cref="WsTimestamp"/> to <see cref="XmlSerializerOptions.Converters"/> to replace it.
/// </summary>
public sealed class WsTimestampConverter : XmlConverter<WsTimestamp>
{
    /// <inheritdoc />
    /// <exception cref="WsSecurityException">The timestamp is not valid.</exception>
    public override WsTimestamp? Read(ref Utf8XmlReader reader, Type typeToConvert, XmlSerializerOptions options) =>
        WsTimestamp.Parse(XmlNode.Parse(ref reader));

    /// <inheritdoc />
    public override void Write(Utf8XmlWriter writer, WsTimestamp value, XmlSerializerOptions options)
    {
        if (value is null)
        {
            throw new ArgumentNullException(nameof(value));
        }

        value.WriteContent(writer);
    }
}

/// <summary>
/// Converts a <see cref="WsUsernameToken"/>: the content of the <c>wsse:UsernameToken</c> element (user name, password,
/// nonce, creation time). Add a converter for <see cref="WsUsernameToken"/> to <see cref="XmlSerializerOptions.Converters"/>
/// to replace it.
/// </summary>
public sealed class WsUsernameTokenConverter : XmlConverter<WsUsernameToken>
{
    /// <inheritdoc />
    /// <exception cref="WsSecurityException">The token is not valid.</exception>
    public override WsUsernameToken? Read(ref Utf8XmlReader reader, Type typeToConvert, XmlSerializerOptions options) =>
        WsUsernameToken.Parse(XmlNode.Parse(ref reader));

    /// <inheritdoc />
    public override void Write(Utf8XmlWriter writer, WsUsernameToken value, XmlSerializerOptions options)
    {
        if (value is null)
        {
            throw new ArgumentNullException(nameof(value));
        }

        value.WriteContent(writer);
    }
}
