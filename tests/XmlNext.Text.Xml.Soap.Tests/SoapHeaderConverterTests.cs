using XmlNext.Text.Xml.Serialization;
using XmlNext.Text.Xml.Soap.Addressing;
using XmlNext.Text.Xml.Soap.Security;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Soap.Tests;

/// <summary>Writes an <see cref="AuthHeader"/> as "user:token" text.</summary>
public sealed class AuthAsTextConverter : XmlConverter<AuthHeader>
{
    public override AuthHeader? Read(ref Utf8XmlReader reader, Type typeToConvert, XmlSerializerOptions options)
    {
        string[] parts = reader.ReadContentAsString().Split(':');
        return new AuthHeader { User = parts[0], Token = parts.Length > 1 ? parts[1] : "" };
    }

    public override void Write(Utf8XmlWriter writer, AuthHeader value, XmlSerializerOptions options) =>
        writer.WriteStringValue(value.User + ":" + value.Token);
}

/// <summary>A username token that only sends the user name.</summary>
public sealed class UsernameOnlyConverter : XmlConverter<WsUsernameToken>
{
    public override WsUsernameToken? Read(ref Utf8XmlReader reader, Type typeToConvert, XmlSerializerOptions options)
    {
        string? username = null;
        while (reader.Read())
        {
            if (reader.TokenType == XmlTokenType.StartElement)
            {
                username = reader.ReadContentAsString();
            }
            else if (reader.TokenType == XmlTokenType.EndElement)
            {
                break;
            }
        }

        return new WsUsernameToken(username ?? "", password: null);
    }

    public override void Write(Utf8XmlWriter writer, WsUsernameToken value, XmlSerializerOptions options)
    {
        writer.WriteStartElement("wsse", "Username", WsSecurityNamespaces.Wsse);
        writer.WriteStringValue(value.Username);
        writer.WriteEndElement();
    }
}

/// <summary>An endpoint reference converter that adds a note when writing and marks what it reads.</summary>
public sealed class NotedEndpointConverter : XmlConverter<WsEndpointReference>
{
    public override WsEndpointReference? Read(ref Utf8XmlReader reader, Type typeToConvert, XmlSerializerOptions options)
    {
        reader.Skip();
        return new WsEndpointReference("urn:read-by-the-custom-converter");
    }

    public override void Write(Utf8XmlWriter writer, WsEndpointReference value, XmlSerializerOptions options)
    {
        writer.WriteStartElement("Address", WsAddressingNamespaces.WsAddressing10);
        writer.WriteStringValue(value.Address.OriginalString);
        writer.WriteEndElement();
        writer.WriteStartElement("x", "Note", "urn:note");
        writer.WriteStringValue("custom");
        writer.WriteEndElement();
    }
}

/// <summary>Invalid: a header block as a member type (the member's type is the header's value).</summary>
public class BlockMemberMessage
{
    [SoapHeader]
    public SoapHeaderBlock<AuthHeader>? Auth { get; set; }

    [SoapBody]
    public GetQuote? Request { get; set; }
}

[TestClass]
public class SoapHeaderConverterTests
{
    private const string Soap11 = "http://schemas.xmlsoap.org/soap/envelope/";

    private static SoapSerializerOptions WithConverter(XmlConverter converter)
    {
        var content = new XmlSerializerOptions();
        content.Converters.Add(converter);
        return new SoapSerializerOptions { SerializerOptions = content };
    }

    [TestMethod]
    public void HeadersAreWrittenAndReadByTheConvertersOfTheirTypes()
    {
        SoapSerializerOptions options = WithConverter(new AuthAsTextConverter());
        options.KnownHeaders.Add<AuthHeader>();

        var envelope = new SoapEnvelope<GetQuote>(new GetQuote { Symbol = "S" });
        envelope.Headers.Add(new AuthHeader { User = "u", Token = "t" }, mustUnderstand: true);
        string xml = SoapSerializer.Serialize(envelope, options);
        Assert.Contains("""<soap:Header><Auth xmlns="urn:auth" soap:mustUnderstand="1">u:t</Auth></soap:Header>""", xml);

        SoapEnvelope<GetQuote> back = SoapSerializer.Deserialize<GetQuote>(xml, options);
        Assert.AreEqual("t", back.Headers.GetValue<AuthHeader>()!.Token);
        Assert.IsTrue(back.Headers.Single().MustUnderstand);

        // Message contract members too.
        var message = new QuoteRequestMessage { Auth = new AuthHeader { User = "m", Token = "n" }, Request = new GetQuote { Symbol = "M" } };
        string messageXml = SoapSerializer.SerializeMessage(message, options);
        Assert.Contains("""<Auth xmlns="urn:auth" soap:mustUnderstand="1">m:n</Auth>""", messageXml);
        Assert.AreEqual("n", SoapSerializer.DeserializeMessage<QuoteRequestMessage>(messageXml, options).Auth!.Token);
    }

    [TestMethod]
    public void NamedHeadersNeedNoContract()
    {
        var options = new SoapSerializerOptions();
        options.KnownHeaders.Add<string>("TraceId", "urn:trace");

        var envelope = new SoapEnvelope<GetQuote>(new GetQuote { Symbol = "S" });
        envelope.Headers.Add(new SoapHeaderBlock<string>("abc", "TraceId", "urn:trace", "t") { Actor = "urn:logger" });
        string xml = SoapSerializer.Serialize(envelope, options);
        Assert.Contains("""<t:TraceId xmlns:t="urn:trace" soap:actor="urn:logger">abc</t:TraceId>""", xml);

        SoapEnvelope<GetQuote> back = SoapSerializer.Deserialize<GetQuote>(xml, options);
        Assert.IsTrue(back.Headers.TryGetBlock(out SoapHeaderBlock<string>? block));
        Assert.AreEqual("abc", block.Value);
        Assert.AreEqual("TraceId", block.LocalName);
        Assert.AreEqual("urn:trace", block.NamespaceUri);
        Assert.AreEqual("t", block.Prefix);
        Assert.AreEqual("urn:logger", block.Actor);
        Assert.AreEqual(xml, SoapSerializer.Serialize(back, options)); // written back as read

        Assert.ThrowsExactly<ArgumentException>(() => new SoapSerializerOptions().KnownHeaders.Add<SoapRawHeaderBlock>());
        Assert.ThrowsExactly<InvalidOperationException>(() => SoapSerializer.SerializeMessage(new BlockMemberMessage { Request = new GetQuote() }));
    }

    [TestMethod]
    public void RepeatedHeadersFollowTheSystemXmlRule()
    {
        string xml = $"""
            <soap:Envelope xmlns:soap="{Soap11}">
              <soap:Header>
                <Auth xmlns="urn:auth"><User>first</User></Auth>
                <Auth xmlns="urn:auth"><User>second</User></Auth>
              </soap:Header>
              <soap:Body><GetQuote xmlns="urn:quotes"><Symbol>S</Symbol></GetQuote></soap:Body>
            </soap:Envelope>
            """;

        // Message contracts: the first one is read, the others are not mapped.
        Assert.AreEqual("first", SoapSerializer.DeserializeMessage<QuoteRequestMessage>(xml).Auth!.User);

        // ... or rejected, with AllowDuplicateElements = false (set by XmlSerializerDefaults.Strict).
        var strict = new SoapSerializerOptions { SerializerOptions = new XmlSerializerOptions { AllowDuplicateElements = false } };
        Assert.ThrowsExactly<XmlException>(() => SoapSerializer.DeserializeMessage<QuoteRequestMessage>(xml, strict));

        // Envelopes keep every block in document order; GetValue returns the first.
        var options = new SoapSerializerOptions();
        options.KnownHeaders.Add<AuthHeader>();
        SoapEnvelope<GetQuote> envelope = SoapSerializer.Deserialize<GetQuote>(xml, options);
        Assert.HasCount(2, envelope.Headers);
        Assert.AreEqual("first", envelope.Headers.GetValue<AuthHeader>()!.User);
    }

    [TestMethod]
    public void SecurityConvertersCanBeReplaced()
    {
        SoapSerializerOptions options = WithConverter(new UsernameOnlyConverter());
        options.KnownHeaders.AddWsSecurity();

        var envelope = new SoapEnvelope<GetQuote>(new GetQuote { Symbol = "S" });
        envelope.Headers.AddWsSecurity(new WsSecurityHeader { UsernameToken = new WsUsernameToken("u", "p") });
        string xml = SoapSerializer.Serialize(envelope, options);
        Assert.Contains("<wsse:UsernameToken><wsse:Username>u</wsse:Username></wsse:UsernameToken>", xml);
        Assert.DoesNotContain("Password", xml);

        WsSecurityHeader security = SoapSerializer.Deserialize<GetQuote>(xml, options).Headers.GetValue<WsSecurityHeader>()!;
        Assert.AreEqual("u", security.UsernameToken!.Username);
        Assert.IsNull(security.UsernameToken.Password);
    }

    [TestMethod]
    public void AddressingConvertersCanBeReplaced()
    {
        SoapSerializerOptions options = WithConverter(new NotedEndpointConverter());
        var message = new AddressedQuoteMessage
        {
            Addressing = WsAddressingHeaders.CreateRequest("urn:GetQuote", new Uri("https://example.com/quotes")),
            Request = new GetQuote { Symbol = "A" },
        };

        string xml = SoapSerializer.SerializeMessage(message, options);
        Assert.Contains(
            $"""<wsa:ReplyTo xmlns:wsa="{WsAddressingNamespaces.WsAddressing10}"><wsa:Address>{WsAddressingNamespaces.Anonymous10}</wsa:Address><x:Note xmlns:x="urn:note">custom</x:Note></wsa:ReplyTo>""",
            xml);

        AddressedQuoteMessage back = SoapSerializer.DeserializeMessage<AddressedQuoteMessage>(xml, options);
        Assert.AreEqual("urn:read-by-the-custom-converter", back.Addressing!.ReplyTo!.Address.OriginalString);
        Assert.AreEqual("urn:GetQuote", back.Addressing.Action);

        // Envelope headers read with the registration use it too; without it they are raw and parsed as XML.
        var envelope = new SoapEnvelope<GetQuote>(new GetQuote());
        message.Addressing.ApplyTo(envelope.Headers);
        string envelopeXml = SoapSerializer.Serialize(envelope, options);
        options = WithConverter(new NotedEndpointConverter());
        options.KnownHeaders.AddWsAddressing();
        Assert.AreEqual(
            "urn:read-by-the-custom-converter",
            WsAddressingHeaders.Read(SoapSerializer.Deserialize<GetQuote>(envelopeXml, options).Headers)!.ReplyTo!.Address.OriginalString);
        Assert.IsTrue(WsAddressingHeaders.Read(SoapSerializer.Deserialize<GetQuote>(envelopeXml).Headers)!.ReplyTo!.IsAnonymous);
    }
}
