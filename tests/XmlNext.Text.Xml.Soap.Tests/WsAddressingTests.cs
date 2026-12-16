using XmlNext.Text.Xml.Nodes;
using XmlNext.Text.Xml.Soap.Addressing;
using XmlNext.Text.Xml.Soap.Security;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Soap.Tests;

/// <summary>A message contract carrying the WS-Addressing and Security headers.</summary>
public class AddressedQuoteMessage
{
    [SoapHeader]
    public WsAddressingHeaders? Addressing { get; set; }

    [SoapHeader]
    public WsSecurityHeader? Security { get; set; }

    [SoapBody]
    public GetQuote? Request { get; set; }
}

/// <summary>Invalid: SOAP attributes on the WS-Addressing member (it is written as several header blocks).</summary>
public class MustUnderstandAddressingMessage
{
    [SoapHeader(MustUnderstand = true)]
    public WsAddressingHeaders? Addressing { get; set; }

    [SoapBody]
    public GetQuote? Request { get; set; }
}

[TestClass]
public class WsAddressingTests
{
    private const string Soap11 = "http://schemas.xmlsoap.org/soap/envelope/";
    private const string Soap12 = "http://www.w3.org/2003/05/soap-envelope";
    private const string Wsa10 = WsAddressingNamespaces.WsAddressing10;
    private const string Wsa2004 = WsAddressingNamespaces.WsAddressingAugust2004;

    private static readonly Guid s_id = new("6f2c1d3e-0a4b-4c5d-8e9f-a0b1c2d3e4f5");

    private static SoapSerializerOptions CreateOptions(bool registerAddressing = true)
    {
        var options = new SoapSerializerOptions { MustUnderstandHandling = SoapMustUnderstandHandling.Throw };
        if (registerAddressing)
        {
            options.KnownHeaders.AddWsAddressing();
        }

        return options;
    }

    private static string Send<TBody>(TBody body, WsAddressingHeaders headers, SoapVersion version = SoapVersion.Soap11)
    {
        var envelope = new SoapEnvelope<TBody>(body, version);
        headers.ApplyTo(envelope.Headers);
        return SoapSerializer.Serialize(envelope);
    }

    [TestMethod]
    public void WritesTheRequestHeaders()
    {
        var headers = new WsAddressingHeaders
        {
            Action = "urn:GetQuote",
            To = new Uri("https://example.com/quotes"),
            MessageId = WsAddressingHeaders.CreateMessageId(s_id),
            ReplyTo = WsEndpointReference.CreateAnonymous(),
        };

        string xml = Send(new GetQuote { Symbol = "S" }, headers);

        Assert.AreEqual(
            $"""<soap:Envelope xmlns:soap="{Soap11}"><soap:Header>""" +
            $"""<wsa:Action xmlns:wsa="{Wsa10}" soap:mustUnderstand="1">urn:GetQuote</wsa:Action>""" +
            $"""<wsa:MessageID xmlns:wsa="{Wsa10}">urn:uuid:6f2c1d3e-0a4b-4c5d-8e9f-a0b1c2d3e4f5</wsa:MessageID>""" +
            $"""<wsa:ReplyTo xmlns:wsa="{Wsa10}"><wsa:Address>{WsAddressingNamespaces.Anonymous10}</wsa:Address></wsa:ReplyTo>""" +
            $"""<wsa:To xmlns:wsa="{Wsa10}" soap:mustUnderstand="1">https://example.com/quotes</wsa:To>""" +
            """</soap:Header><soap:Body><GetQuote xmlns="urn:quotes"><Symbol>S</Symbol></GetQuote></soap:Body></soap:Envelope>""",
            xml);
    }

    [TestMethod]
    public void WritesAugust2004()
    {
        WsAddressingHeaders headers = WsAddressingHeaders.CreateRequest("urn:GetQuote", new Uri("https://example.com/quotes"), WsAddressingVersion.WsAddressingAugust2004);
        headers.MustUnderstand = false;
        string xml = Send(new GetQuote(), headers);

        Assert.Contains($"""<wsa:Action xmlns:wsa="{Wsa2004}">urn:GetQuote</wsa:Action>""", xml);
        Assert.Contains($"""<wsa:Address>{WsAddressingNamespaces.AnonymousAugust2004}</wsa:Address>""", xml);
        Assert.DoesNotContain(Wsa10, xml);
    }

    [TestMethod]
    public void RoundTripsBothVersions()
    {
        foreach (WsAddressingVersion version in new[] { WsAddressingVersion.WsAddressing10, WsAddressingVersion.WsAddressingAugust2004 })
        {
            foreach (SoapVersion soapVersion in new[] { SoapVersion.Soap11, SoapVersion.Soap12 })
            {
                var headers = new WsAddressingHeaders(version)
                {
                    Action = "urn:GetQuote",
                    To = new Uri("https://example.com/quotes"),
                    MessageId = WsAddressingHeaders.CreateMessageId(s_id),
                    RelatesTo = "urn:uuid:previous",
                    From = new WsEndpointReference("https://client.example.com/"),
                    ReplyTo = WsEndpointReference.CreateAnonymous(),
                    FaultTo = new WsEndpointReference("https://client.example.com/faults"),
                };

                string xml = Send(new GetQuote { Symbol = "S" }, headers, soapVersion);
                SoapEnvelope<GetQuote> envelope = SoapSerializer.Deserialize<GetQuote>(xml, CreateOptions());

                Assert.IsTrue(WsAddressingHeaders.TryRead(envelope.Headers, out WsAddressingHeaders? back));
                Assert.AreEqual(version, back.Version);
                Assert.AreEqual("urn:GetQuote", back.Action);
                Assert.AreEqual("https://example.com/quotes", back.To!.OriginalString);
                Assert.AreEqual("urn:uuid:6f2c1d3e-0a4b-4c5d-8e9f-a0b1c2d3e4f5", back.MessageId);
                Assert.AreEqual("urn:uuid:previous", back.RelatesTo);
                Assert.IsNull(back.RelationshipType);
                Assert.AreEqual("https://client.example.com/", back.From!.Address.OriginalString);
                Assert.IsTrue(back.ReplyTo!.IsAnonymous);
                Assert.AreEqual("https://client.example.com/faults", back.FaultTo!.Address.OriginalString);
                Assert.IsTrue(back.MustUnderstand);

                // Registered headers are written back as they were read.
                Assert.AreEqual(xml, SoapSerializer.Serialize(envelope));
            }
        }
    }

    [TestMethod]
    public void MustUnderstandHeadersNeedTheRegistration()
    {
        string xml = Send(new GetQuote(), WsAddressingHeaders.CreateRequest("urn:GetQuote", new Uri("https://example.com/quotes")));

        SoapFaultException ex = Assert.ThrowsExactly<SoapFaultException>(() => SoapSerializer.Deserialize<GetQuote>(xml, CreateOptions(registerAddressing: false)));
        Assert.IsTrue(ex.Fault.Code.Matches(SoapFaultCode.MustUnderstand));

        // Without Throw, they are kept as raw blocks and still read.
        SoapEnvelope<GetQuote> envelope = SoapSerializer.Deserialize<GetQuote>(xml);
        Assert.IsInstanceOfType<SoapRawHeaderBlock>(envelope.Headers[0]);
        Assert.AreEqual("urn:GetQuote", WsAddressingHeaders.Read(envelope.Headers)!.Action);
    }

    [TestMethod]
    public void ReadsWcfMessages()
    {
        string xml = $"""
            <s:Envelope xmlns:s="{Soap12}" xmlns:a="{Wsa10}">
              <s:Header>
                <a:Action s:mustUnderstand="1">urn:GetQuote</a:Action>
                <a:MessageID>urn:uuid:6f2c1d3e-0a4b-4c5d-8e9f-a0b1c2d3e4f5</a:MessageID>
                <a:ReplyTo><a:Address>http://www.w3.org/2005/08/addressing/anonymous</a:Address></a:ReplyTo>
                <a:To s:mustUnderstand="1">https://example.com/quotes</a:To>
              </s:Header>
              <s:Body><GetQuote xmlns="urn:quotes"><Symbol>S</Symbol></GetQuote></s:Body>
            </s:Envelope>
            """;

        SoapEnvelope<GetQuote> envelope = SoapSerializer.Deserialize<GetQuote>(xml, CreateOptions());
        WsAddressingHeaders headers = WsAddressingHeaders.Read(envelope.Headers)!;
        Assert.AreEqual("urn:GetQuote", headers.Action);
        Assert.AreEqual("https://example.com/quotes", headers.To!.OriginalString);
        Assert.IsTrue(headers.ReplyTo!.IsAnonymous);
        Assert.IsTrue(envelope.Headers[0].MustUnderstand);

        string again = SoapSerializer.Serialize(envelope);
        Assert.Contains($"""<a:Action xmlns:a="{Wsa10}" soap:mustUnderstand="true">urn:GetQuote</a:Action>""", again);
        Assert.Contains($"""<a:ReplyTo xmlns:a="{Wsa10}"><a:Address>""", again);
    }

    [TestMethod]
    public void RepliesGoToReplyToWithItsReferenceParameters()
    {
        WsAddressingHeaders request = WsAddressingHeaders.CreateRequest("urn:GetQuote", new Uri("https://example.com/quotes"));
        request.ReplyTo = new WsEndpointReference("https://client.example.com/callback");
        request.ReplyTo.ReferenceParameters.Add(XmlNode.Parse("""<c:ClientId xmlns:c="urn:client">42</c:ClientId>"""));
        string xml = Send(new GetQuote { Symbol = "S" }, request);

        WsAddressingHeaders received = WsAddressingHeaders.Read(SoapSerializer.Deserialize<GetQuote>(xml).Headers)!;
        Assert.AreEqual("42", received.ReplyTo!.ReferenceParameters.Single().Text);

        WsAddressingHeaders reply = received.CreateReply("urn:GetQuoteResponse");
        Assert.AreEqual("urn:GetQuoteResponse", reply.Action);
        Assert.AreEqual(request.MessageId, reply.RelatesTo);
        Assert.AreNotEqual(request.MessageId, reply.MessageId);
        Assert.AreEqual("https://client.example.com/callback", reply.To!.OriginalString);

        string responseXml = Send(new GetQuoteResponse { Price = 1 }, reply);
        Assert.Contains($"""<c:ClientId xmlns:c="urn:client" xmlns:wsa="{Wsa10}" wsa:IsReferenceParameter="true">42</c:ClientId>""", responseXml);

        WsAddressingHeaders back = WsAddressingHeaders.Read(SoapSerializer.Deserialize<GetQuoteResponse>(responseXml).Headers)!;
        XmlElementNode parameter = back.ReferenceParameters.Single();
        Assert.AreEqual("urn:client", parameter.GetNamespaceUri());
        Assert.IsNull(parameter.GetAttribute("wsa:IsReferenceParameter"));
        Assert.IsFalse(parameter.Attributes.ContainsKey("xmlns:wsa"));
    }

    [TestMethod]
    public void AnonymousNoneAndFaultReplies()
    {
        WsAddressingHeaders request = WsAddressingHeaders.CreateRequest("urn:GetQuote");
        request.FaultTo = new WsEndpointReference("https://client.example.com/faults");

        WsAddressingHeaders reply = request.CreateReply("urn:GetQuoteResponse");
        Assert.IsNull(reply.To); // anonymous: back on the same connection, no To in 1.0

        WsAddressingHeaders fault = request.CreateFaultReply();
        Assert.AreEqual(WsAddressingNamespaces.Fault10, fault.Action);
        Assert.AreEqual("https://client.example.com/faults", fault.To!.OriginalString);
        Assert.AreEqual(request.MessageId, fault.RelatesTo);

        request.ReplyTo = WsEndpointReference.CreateNone();
        Assert.ThrowsExactly<InvalidOperationException>(() => request.CreateReply("urn:GetQuoteResponse"));

        WsAddressingHeaders request2004 = WsAddressingHeaders.CreateRequest("urn:GetQuote", version: WsAddressingVersion.WsAddressingAugust2004);
        WsAddressingHeaders reply2004 = request2004.CreateReply("urn:GetQuoteResponse");
        Assert.AreEqual(WsAddressingNamespaces.AnonymousAugust2004, reply2004.To!.OriginalString); // To is required in August 2004
        Assert.AreEqual(WsAddressingNamespaces.FaultAugust2004, request2004.CreateFaultReply().Action);

        request2004.ReplyTo = WsEndpointReference.CreateNone();
        Assert.ThrowsExactly<InvalidOperationException>(() => Send(new GetQuote(), request2004));
    }

    [TestMethod]
    public void ApplyToReplacesTheHeadersAndRequiresAnAction()
    {
        var envelope = new SoapEnvelope<GetQuote>(new GetQuote());
        envelope.Headers.AddWsSecurity(WsSecurityHeader.Create("u", "p"));
        WsAddressingHeaders headers = WsAddressingHeaders.CreateRequest("urn:A", new Uri("https://example.com/"));
        headers.ApplyTo(envelope.Headers);
        Assert.AreEqual(5, envelope.Headers.Count); // Action, MessageID, ReplyTo, To, Security
        Assert.IsInstanceOfType<SoapHeaderBlock<WsSecurityHeader>>(envelope.Headers[4]);

        headers.Action = "urn:B";
        headers.ReplyTo = null;
        headers.ApplyTo(envelope.Headers);
        Assert.AreEqual(4, envelope.Headers.Count);
        Assert.AreEqual("urn:B", WsAddressingHeaders.Read(envelope.Headers)!.Action);

        Assert.ThrowsExactly<InvalidOperationException>(() => new WsAddressingHeaders().ApplyTo(envelope.Headers));
    }

    [TestMethod]
    public void InvalidHeadersBecomeFaults()
    {
        string xml = $"""
            <soap:Envelope xmlns:soap="{Soap11}" xmlns:wsa="{Wsa10}">
              <soap:Header><wsa:Action>urn:A</wsa:Action><wsa:MessageID>urn:1</wsa:MessageID><wsa:MessageID>urn:2</wsa:MessageID></soap:Header>
              <soap:Body/>
            </soap:Envelope>
            """;
        SoapEnvelope<GetQuote> envelope = SoapSerializer.Deserialize<GetQuote>(xml);
        WsAddressingException ex = Assert.ThrowsExactly<WsAddressingException>(() => WsAddressingHeaders.Read(envelope.Headers));
        Assert.IsTrue(ex.FaultCode.Matches(WsAddressingFaultCodes.InvalidAddressingHeader(WsAddressingVersion.WsAddressing10)));
        Assert.IsTrue(ex.Subcode!.Matches(WsAddressingFaultCodes.InvalidCardinality));
        Assert.AreEqual("MessageID", ex.ProblemHeader);

        SoapFault fault12 = ex.ToFault(SoapVersion.Soap12);
        Assert.IsTrue(fault12.Code.Matches(SoapFaultCode.Sender));
        Assert.IsTrue(fault12.Code.Subcode!.Matches(WsAddressingFaultCodes.InvalidAddressingHeader(WsAddressingVersion.WsAddressing10)));
        Assert.IsTrue(fault12.Code.Subcode.Subcode!.Matches(WsAddressingFaultCodes.InvalidCardinality));
        Assert.AreEqual("wsa:MessageID", fault12.Details.Single().Text);

        string soap11 = SoapSerializer.Serialize(new SoapEnvelope<SoapFault>(ex.ToFault(SoapVersion.Soap11)));
        Assert.Contains($"""<faultcode xmlns:c="{Wsa10}">c:InvalidAddressingHeader</faultcode>""", soap11);

        string mixed = $"""
            <soap:Envelope xmlns:soap="{Soap11}">
              <soap:Header><Action xmlns="{Wsa10}">urn:A</Action><To xmlns="{Wsa2004}">urn:b</To></soap:Header>
              <soap:Body/>
            </soap:Envelope>
            """;
        Assert.ThrowsExactly<WsAddressingException>(() => WsAddressingHeaders.Read(SoapSerializer.Deserialize<GetQuote>(mixed).Headers));

        Assert.AreEqual("MessageInformationHeaderRequired",
            WsAddressingFaultCodes.MessageAddressingHeaderRequired(WsAddressingVersion.WsAddressingAugust2004).Name);
    }

    [TestMethod]
    public void MessageContracts()
    {
        var message = new AddressedQuoteMessage
        {
            Addressing = WsAddressingHeaders.CreateRequest("urn:GetQuote", new Uri("https://example.com/quotes")),
            Security = WsSecurityHeader.Create("user", "secret"),
            Request = new GetQuote { Symbol = "M" },
        };

        string xml = SoapSerializer.SerializeMessage(message);
        Assert.Contains($"""<soap:Header><wsa:Action xmlns:wsa="{Wsa10}" soap:mustUnderstand="1">urn:GetQuote</wsa:Action>""", xml);
        Assert.IsTrue(xml.IndexOf("<wsa:To", StringComparison.Ordinal) < xml.IndexOf("<wsse:Security", StringComparison.Ordinal)); // member order

        var options = new SoapSerializerOptions { MustUnderstandHandling = SoapMustUnderstandHandling.Throw };
        options.KnownHeaders.AddWsSecurity();
        AddressedQuoteMessage back = SoapSerializer.DeserializeMessage<AddressedQuoteMessage>(xml, options);
        Assert.AreEqual("urn:GetQuote", back.Addressing!.Action);
        Assert.AreEqual(message.Addressing.MessageId, back.Addressing.MessageId);
        Assert.IsTrue(back.Addressing.ReplyTo!.IsAnonymous);
        Assert.AreEqual("user", back.Security!.UsernameToken!.Username);
        Assert.AreEqual("M", back.Request!.Symbol);

        Assert.ThrowsExactly<InvalidOperationException>(
            () => SoapSerializer.SerializeMessage(new MustUnderstandAddressingMessage { Addressing = message.Addressing }));
    }
}
