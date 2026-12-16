using XmlNext.Text.Xml.Nodes;
using XmlNext.Text.Xml.Soap.Addressing;
using XmlNext.Text.Xml.Soap.Security;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Soap.Tests;

[TestClass]
public class SoapMessageTests
{
    private const string Soap11 = "http://schemas.xmlsoap.org/soap/envelope/";

    private static QuoteRequestMessage CreateMessage() => new()
    {
        Auth = new AuthHeader { User = "u", Token = "t" },
        TraceId = "trace-1",
        Request = new GetQuote { Symbol = "MSFT" },
    };

    [TestMethod]
    public void WritesHeadersAndBodyFromTheContract()
    {
        string xml = SoapSerializer.SerializeMessage(CreateMessage());

        Assert.AreEqual(
            $"""<soap:Envelope xmlns:soap="{Soap11}"><soap:Header><Auth xmlns="urn:auth" soap:mustUnderstand="1"><User>u</User><Token>t</Token></Auth><TraceId xmlns="urn:trace">trace-1</TraceId></soap:Header><soap:Body><GetQuote xmlns="urn:quotes"><Symbol>MSFT</Symbol></GetQuote></soap:Body></soap:Envelope>""",
            xml);
    }

    [TestMethod]
    public void RoundTripsMessages()
    {
        foreach (SoapVersion version in new[] { SoapVersion.Soap11, SoapVersion.Soap12 })
        {
            var options = new SoapSerializerOptions { Version = version };
            string xml = SoapSerializer.SerializeMessage(CreateMessage(), options);
            QuoteRequestMessage back = SoapSerializer.DeserializeMessage<QuoteRequestMessage>(xml, options);

            Assert.AreEqual("u", back.Auth!.User);
            Assert.AreEqual("trace-1", back.TraceId);
            Assert.AreEqual("MSFT", back.Request!.Symbol);
        }
    }

    [TestMethod]
    public void NullHeadersAreOmittedAndMissingOnesStayNull()
    {
        string xml = SoapSerializer.SerializeMessage(new QuoteRequestMessage { Request = new GetQuote { Symbol = "X" } });
        Assert.DoesNotContain("Header", xml);

        QuoteRequestMessage back = SoapSerializer.DeserializeMessage<QuoteRequestMessage>(xml);
        Assert.IsNull(back.Auth);
        Assert.IsNull(back.TraceId);
        Assert.AreEqual("X", back.Request!.Symbol);
    }

    [TestMethod]
    public void RenamedBodyAndXmlHeaders()
    {
        var message = new RenamedMessage
        {
            Security = XmlNode.Parse("""<Security xmlns="urn:sec"><Token>abc</Token></Security>"""),
            Request = new GetQuote { Symbol = "R" },
        };
        string xml = SoapSerializer.SerializeMessage(message);

        Assert.Contains("""<soap:Header><Security xmlns="urn:sec"><Token>abc</Token></Security></soap:Header>""", xml);
        Assert.Contains("""<soap:Body><Quote xmlns="urn:renamed"><Symbol>R</Symbol></Quote></soap:Body>""", xml);

        RenamedMessage back = SoapSerializer.DeserializeMessage<RenamedMessage>(xml);
        Assert.AreEqual("abc", back.Security!.Elements().Single().Text);
        Assert.AreEqual("R", back.Request!.Symbol);

        // The body element must have the contract's name.
        Assert.ThrowsExactly<XmlException>(() => SoapSerializer.DeserializeMessage<RenamedMessage>(xml.Replace("Quote xmlns=\"urn:renamed\"", "Other xmlns=\"urn:renamed\"").Replace("</Quote>", "</Other>")));
    }

    [TestMethod]
    public void UnknownHeadersAreSkippedOrFault()
    {
        string xml = $"""
            <soap:Envelope xmlns:soap="{Soap11}">
              <soap:Header><x:Other xmlns:x="urn:x" soap:mustUnderstand="1"/></soap:Header>
              <soap:Body><GetQuote xmlns="urn:quotes"><Symbol>S</Symbol></GetQuote></soap:Body>
            </soap:Envelope>
            """;
        // As WCF: a message contract faults on a mustUnderstand header it does not understand (by default).
        SoapFaultException ex = Assert.ThrowsExactly<SoapFaultException>(() => SoapSerializer.DeserializeMessage<QuoteRequestMessage>(xml));
        Assert.IsTrue(ex.Fault.Code.Matches(SoapFaultCode.MustUnderstand));

        var lenient = new SoapSerializerOptions { MustUnderstandHandling = SoapMustUnderstandHandling.Ignore };
        Assert.AreEqual("S", SoapSerializer.DeserializeMessage<QuoteRequestMessage>(xml, lenient).Request!.Symbol);

        // Not marked mustUnderstand, or targeting another node: skipped.
        Assert.AreEqual("S", SoapSerializer.DeserializeMessage<QuoteRequestMessage>(xml.Replace(" soap:mustUnderstand=\"1\"", "")).Request!.Symbol);
        Assert.AreEqual("S", SoapSerializer.DeserializeMessage<QuoteRequestMessage>(xml.Replace("soap:mustUnderstand=\"1\"", "soap:mustUnderstand=\"1\" soap:actor=\"urn:other\"")).Request!.Symbol);

        // Known headers and WS-Addressing headers are understood.
        var known = new SoapSerializerOptions();
        known.KnownHeaders.Add<string>("Other", "urn:x");
        Assert.AreEqual("S", SoapSerializer.DeserializeMessage<QuoteRequestMessage>(xml, known).Request!.Symbol);
        string addressed = xml.Replace("<x:Other xmlns:x=\"urn:x\" soap:mustUnderstand=\"1\"/>",
            "<a:Action xmlns:a=\"http://www.w3.org/2005/08/addressing\" soap:mustUnderstand=\"1\">urn:GetQuote</a:Action>");
        Assert.AreEqual("S", SoapSerializer.DeserializeMessage<QuoteRequestMessage>(addressed).Request!.Symbol);

        // A SoapEnvelope keeps it by default.
        Assert.IsTrue(SoapSerializer.Deserialize<GetQuote>(xml).Headers.Single().MustUnderstand);
    }

    [TestMethod]
    public void FaultsThrow()
    {
        string fault = SoapSerializer.Serialize(new SoapEnvelope<SoapFault>(new SoapFault(SoapFaultCode.Sender, "no")));
        SoapFaultException ex = Assert.ThrowsExactly<SoapFaultException>(() => SoapSerializer.DeserializeMessage<QuoteRequestMessage>(fault));
        Assert.AreEqual("no", ex.Fault.Reason);
    }

    [TestMethod]
    public void EveryMemberMustBeMapped()
    {
        InvalidOperationException ex = Assert.ThrowsExactly<InvalidOperationException>(
            () => SoapSerializer.SerializeMessage(new UnmarkedMessage { Request = new GetQuote() }));
        Assert.Contains("Stray", ex.Message);
    }

    [TestMethod]
    public async Task StreamsAndAsync()
    {
        using var stream = new MemoryStream();
        await SoapSerializer.SerializeMessageAsync(stream, CreateMessage());
        stream.Position = 0;
        QuoteRequestMessage back = await SoapSerializer.DeserializeMessageAsync<QuoteRequestMessage>(stream);
        Assert.AreEqual("MSFT", back.Request!.Symbol);

        byte[] bytes = SoapSerializer.SerializeMessageToUtf8Bytes(CreateMessage());
        Assert.AreEqual("t", SoapSerializer.DeserializeMessage<QuoteRequestMessage>(bytes).Auth!.Token);
    }
}

/// <summary>Envelopes and message contracts through a source-generated context, with reflection-based serialization off.</summary>
[TestClass]
public class SoapSourceGenerationTests
{
    private static void WithoutReflection(Action action)
    {
        XmlSerializer.t_disableReflectionForTesting = true;
        try
        {
            action();
        }
        finally
        {
            XmlSerializer.t_disableReflectionForTesting = false;
        }
    }

    [TestMethod]
    public void EnvelopesUseTheGeneratedContracts()
    {
        var envelope = new SoapEnvelope<GetQuote>(new GetQuote { Symbol = "G" });
        envelope.Headers.Add(new AuthHeader { User = "u" }, mustUnderstand: true, typeInfo: SoapTestContext.Default.AuthHeader);
        string expected = SoapSerializer.Serialize(envelope); // reflection

        WithoutReflection(() =>
        {
            var context = new SoapTestContext(new XmlSerializerOptions());
            var options = new SoapSerializerOptions { SerializerOptions = context.Options };
            options.KnownHeaders.Add(context.AuthHeader);

            Assert.AreEqual(expected, SoapSerializer.Serialize(envelope, context.GetQuote, options));
            SoapEnvelope<GetQuote> back = SoapSerializer.Deserialize(expected, context.GetQuote, options);
            Assert.AreEqual("G", back.Body!.Symbol);
            Assert.AreEqual("u", back.Headers.GetValue<AuthHeader>()!.User);

            var fault = new SoapFault(SoapFaultCode.Sender, "bad");
            fault.AddDetail(new QuoteError { Code = 1 }, context.QuoteError);
            string faultXml = SoapSerializer.Serialize(new SoapEnvelope<SoapFault>(fault), options);
            SoapFaultException ex = Assert.ThrowsExactly<SoapFaultException>(() => SoapSerializer.Deserialize(faultXml, context.GetQuoteResponse, options));
            Assert.AreEqual(1, ex.Fault.GetDetail(context.QuoteError)!.Code);
        });
    }

    [TestMethod]
    public void MessageContractsUseTheGeneratedAttributes()
    {
        var message = new QuoteRequestMessage { Auth = new AuthHeader { User = "u" }, TraceId = "t", Request = new GetQuote { Symbol = "M" } };
        string expected = SoapSerializer.SerializeMessage(message); // reflection

        WithoutReflection(() =>
        {
            var context = new SoapTestContext(new XmlSerializerOptions());
            Assert.AreEqual(expected, SoapSerializer.SerializeMessage(message, context.QuoteRequestMessage));

            QuoteRequestMessage back = SoapSerializer.DeserializeMessage(expected, context.QuoteRequestMessage);
            Assert.AreEqual("u", back.Auth!.User);
            Assert.AreEqual("t", back.TraceId);
            Assert.AreEqual("M", back.Request!.Symbol);
        });
    }

    [TestMethod]
    public void SecurityAndAddressingMembersWorkWithTheGeneratedContext()
    {
        var message = new AddressedQuoteMessage
        {
            Addressing = WsAddressingHeaders.CreateRequest("urn:GetQuote", new Uri("https://example.com/quotes")),
            Security = WsSecurityHeader.Create("user", "secret"),
            Request = new GetQuote { Symbol = "M" },
        };
        var secured = new SecuredQuoteMessage { Security = WsSecurityHeader.Create("user", "secret"), Request = new GetQuote { Symbol = "S" } };

        WithoutReflection(() =>
        {
            var context = new SoapTestContext(new XmlSerializerOptions());

            // WsSecurityHeader is a member type written by its converter; WsAddressingHeaders is expanded by the SOAP library
            // into header blocks written by the converters of their values, so it has no contract.
            Assert.IsNotNull(context.GetTypeInfo(typeof(WsSecurityHeader)));
            Assert.IsNull(context.GetTypeInfo(typeof(WsAddressingHeaders)));
            Assert.IsNull(context.GetTypeInfo(typeof(WsUsernameToken))); // its converter is used directly

            var options = new SoapSerializerOptions { SerializerOptions = context.Options, MustUnderstandHandling = SoapMustUnderstandHandling.Throw };
            options.KnownHeaders.AddWsSecurity();

            string xml = SoapSerializer.SerializeMessage(message, context.AddressedQuoteMessage, options);
            Assert.Contains("<wsa:Action", xml);
            Assert.Contains("<wsse:Security", xml);

            AddressedQuoteMessage back = SoapSerializer.DeserializeMessage(xml, context.AddressedQuoteMessage, options);
            Assert.AreEqual("urn:GetQuote", back.Addressing!.Action);
            Assert.AreEqual(message.Addressing.MessageId, back.Addressing.MessageId);
            Assert.IsTrue(back.Security!.UsernameToken!.VerifyPassword("secret"));
            Assert.AreEqual("M", back.Request!.Symbol);

            string securedXml = SoapSerializer.SerializeMessage(secured, context.SecuredQuoteMessage, options);
            SecuredQuoteMessage securedBack = SoapSerializer.DeserializeMessage(securedXml, context.SecuredQuoteMessage, options);
            Assert.AreEqual("user", securedBack.Security!.UsernameToken!.Username);
            Assert.AreEqual("S", securedBack.Request!.Symbol);
        });
    }
}
