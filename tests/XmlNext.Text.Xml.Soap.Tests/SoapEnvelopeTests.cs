using System.Text;
using XmlNext.Text.Xml.Nodes;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Soap.Tests;

[TestClass]
public class SoapEnvelopeTests
{
    private const string Soap11 = "http://schemas.xmlsoap.org/soap/envelope/";
    private const string Soap12 = "http://www.w3.org/2003/05/soap-envelope";

    [TestMethod]
    public void WritesSoap11EnvelopeWithBody()
    {
        string xml = SoapSerializer.Serialize(new SoapEnvelope<GetQuote>(new GetQuote { Symbol = "MSFT" }));

        Assert.AreEqual(
            $"""<soap:Envelope xmlns:soap="{Soap11}"><soap:Body><GetQuote xmlns="urn:quotes"><Symbol>MSFT</Symbol></GetQuote></soap:Body></soap:Envelope>""",
            xml);
    }

    [TestMethod]
    public void WritesSoap12FromTheEnvelopeOrTheOptions()
    {
        string fromEnvelope = SoapSerializer.Serialize(new SoapEnvelope<GetQuote>(new GetQuote(), SoapVersion.Soap12));
        Assert.StartsWith($"""<soap:Envelope xmlns:soap="{Soap12}">""", fromEnvelope);

        var options = new SoapSerializerOptions { Version = SoapVersion.Soap12, EnvelopePrefix = "env" };
        string fromOptions = SoapSerializer.Serialize(new SoapEnvelope<GetQuote>(new GetQuote()), options);
        Assert.StartsWith($"""<env:Envelope xmlns:env="{Soap12}"><env:Body>""", fromOptions);
    }

    [TestMethod]
    public void RoundTripsBothVersions()
    {
        foreach (SoapVersion version in new[] { SoapVersion.Soap11, SoapVersion.Soap12 })
        {
            string xml = SoapSerializer.Serialize(new SoapEnvelope<GetQuote>(new GetQuote { Symbol = "A&B" }, version));
            SoapEnvelope<GetQuote> back = SoapSerializer.Deserialize<GetQuote>(xml);

            Assert.AreEqual(version, back.Version);
            Assert.AreEqual("A&B", back.Body!.Symbol);
            Assert.IsEmpty(back.Headers);
        }
    }

    [TestMethod]
    public void ReadsAnyPrefixAndDefaultNamespaces()
    {
        string prefixed = $"""<s:Envelope xmlns:s="{Soap11}"><s:Header/><s:Body><q:GetQuote xmlns:q="urn:quotes"><q:Symbol>X</q:Symbol></q:GetQuote></s:Body></s:Envelope>""";
        Assert.AreEqual("X", SoapSerializer.Deserialize<GetQuote>(prefixed).Body!.Symbol);

        string unprefixed = $"""
            <?xml version="1.0" encoding="utf-8"?>
            <Envelope xmlns="{Soap12}">
              <Body>
                <GetQuote xmlns="urn:quotes"><Symbol>Y</Symbol></GetQuote>
              </Body>
            </Envelope>
            """;
        SoapEnvelope<GetQuote> envelope = SoapSerializer.Deserialize<GetQuote>(unprefixed);
        Assert.AreEqual(SoapVersion.Soap12, envelope.Version);
        Assert.AreEqual("Y", envelope.Body!.Symbol);
    }

    [TestMethod]
    public void EmptyBodyReadsAsNull()
    {
        string xml = SoapSerializer.Serialize(new SoapEnvelope<GetQuote>());
        Assert.AreEqual($"""<soap:Envelope xmlns:soap="{Soap11}"><soap:Body /></soap:Envelope>""", xml);
        Assert.IsNull(SoapSerializer.Deserialize<GetQuote>(xml).Body);
    }

    [TestMethod]
    public void TypedAndRawHeaderBlocks()
    {
        var envelope = new SoapEnvelope<GetQuote>(new GetQuote { Symbol = "S" });
        envelope.Headers.Add(new AuthHeader { User = "u", Token = "t" }, mustUnderstand: true);
        envelope.Headers.Add(XmlNode.Parse("""<wsse:Security xmlns:wsse="urn:sec"><wsse:Token>abc</wsse:Token></wsse:Security>"""));
        string xml = SoapSerializer.Serialize(envelope);

        Assert.Contains("""<soap:Header><Auth xmlns="urn:auth" soap:mustUnderstand="1"><User>u</User><Token>t</Token></Auth>""", xml);
        Assert.Contains("""<wsse:Security xmlns:wsse="urn:sec"><wsse:Token>abc</wsse:Token></wsse:Security></soap:Header>""", xml);

        // Known header types are read as typed blocks; the others are kept as XML.
        var options = new SoapSerializerOptions();
        options.KnownHeaders.Add<AuthHeader>();
        SoapEnvelope<GetQuote> back = SoapSerializer.Deserialize<GetQuote>(xml, options);

        Assert.HasCount(2, back.Headers);
        var auth = (SoapHeaderBlock<AuthHeader>)back.Headers[0];
        Assert.IsTrue(auth.MustUnderstand);
        Assert.AreEqual("u", auth.Value.User);
        Assert.AreEqual("t", back.Headers.GetValue<AuthHeader>()!.Token);

        SoapRawHeaderBlock security = back.Headers.FindRaw("Security", "urn:sec")!;
        Assert.IsFalse(security.MustUnderstand);
        Assert.AreEqual("abc", security.Element.Elements().Single().Text);

        // Without known headers every block is kept as XML, and written back with its attributes.
        SoapEnvelope<GetQuote> raw = SoapSerializer.Deserialize<GetQuote>(xml);
        Assert.IsTrue(raw.Headers.All(h => h is SoapRawHeaderBlock));
        Assert.IsTrue(raw.Headers[0].MustUnderstand);
        SoapEnvelope<GetQuote> again = SoapSerializer.Deserialize<GetQuote>(SoapSerializer.Serialize(raw), options);
        Assert.IsTrue(again.Headers[0].MustUnderstand);
        Assert.AreEqual("u", again.Headers.GetValue<AuthHeader>()!.User);
        Assert.IsNotNull(again.Headers.FindRaw("Security", "urn:sec"));
    }

    [TestMethod]
    public void Soap12HeaderAttributes()
    {
        var envelope = new SoapEnvelope<GetQuote>(new GetQuote(), SoapVersion.Soap12);
        SoapHeaderBlock<AuthHeader> block = envelope.Headers.Add(new AuthHeader(), mustUnderstand: true, actor: SoapNamespaces.Soap12RoleNext);
        block.Relay = true;
        string xml = SoapSerializer.Serialize(envelope);

        Assert.Contains($"""soap:mustUnderstand="true" soap:role="{SoapNamespaces.Soap12RoleNext}" soap:relay="true">""", xml);

        var options = new SoapSerializerOptions();
        options.KnownHeaders.Add<AuthHeader>();
        SoapHeaderBlock back = SoapSerializer.Deserialize<GetQuote>(xml, options).Headers.Single();
        Assert.IsTrue(back.MustUnderstand);
        Assert.AreEqual(SoapNamespaces.Soap12RoleNext, back.Actor);
        Assert.IsTrue(back.Relay);

        // relay does not exist in SOAP 1.1, and actor replaces role.
        envelope.Version = SoapVersion.Soap11;
        string soap11 = SoapSerializer.Serialize(envelope);
        Assert.Contains($"""soap:mustUnderstand="1" soap:actor="{SoapNamespaces.Soap12RoleNext}">""", soap11);
        Assert.DoesNotContain("relay", soap11);
    }

    [TestMethod]
    public void MustUnderstandHeadersThatAreNotUnderstoodCanFault()
    {
        string xml = $"""
            <soap:Envelope xmlns:soap="{Soap11}">
              <soap:Header><x:Unknown xmlns:x="urn:x" soap:mustUnderstand="1"/></soap:Header>
              <soap:Body><GetQuote xmlns="urn:quotes"/></soap:Body>
            </soap:Envelope>
            """;
        var strict = new SoapSerializerOptions { MustUnderstandHandling = SoapMustUnderstandHandling.Throw };

        SoapFaultException ex = Assert.ThrowsExactly<SoapFaultException>(() => SoapSerializer.Deserialize<GetQuote>(xml, strict));
        Assert.IsTrue(ex.Fault.Code.Matches(SoapFaultCode.MustUnderstand));
        Assert.Contains("{urn:x}Unknown", ex.Fault.Reason);

        // Ignored by default, and when the block targets another node or is known.
        Assert.IsTrue(SoapSerializer.Deserialize<GetQuote>(xml).Headers.Single().MustUnderstand);
        Assert.IsNotNull(SoapSerializer.Deserialize<GetQuote>(xml.Replace("soap:mustUnderstand=\"1\"", "soap:mustUnderstand=\"1\" soap:actor=\"urn:other\""), strict).Body);
    }

    [TestMethod]
    public void RawBody()
    {
        string xml = SoapSerializer.Serialize(new SoapEnvelope<GetQuote>(new GetQuote { Symbol = "R" }));
        SoapEnvelope<XmlElementNode> raw = SoapSerializer.Deserialize<XmlElementNode>(xml);

        Assert.AreEqual("GetQuote", raw.Body!.LocalName);
        Assert.AreEqual("urn:quotes", raw.Body.GetNamespaceUri());
        Assert.AreEqual("R", SoapSerializer.Deserialize<GetQuote>(SoapSerializer.Serialize(raw)).Body!.Symbol);
    }

    [TestMethod]
    public void StreamsBytesWritersAndReaders()
    {
        var envelope = new SoapEnvelope<GetQuote>(new GetQuote { Symbol = "S" }, SoapVersion.Soap12);
        string expected = SoapSerializer.Serialize(envelope);

        byte[] bytes = SoapSerializer.SerializeToUtf8Bytes(envelope);
        Assert.AreEqual(expected, Encoding.UTF8.GetString(bytes));
        Assert.AreEqual("S", SoapSerializer.Deserialize<GetQuote>(bytes).Body!.Symbol);

        using var stream = new MemoryStream();
        SoapSerializer.Serialize(stream, envelope);
        stream.Position = 0;
        Assert.AreEqual("S", SoapSerializer.Deserialize<GetQuote>(stream).Body!.Symbol);

        var buffer = new System.Buffers.ArrayBufferWriter<byte>();
        using (var writer = new Utf8XmlWriter(buffer))
        {
            SoapSerializer.Serialize(writer, envelope);
        }

        Assert.AreEqual(expected, Encoding.UTF8.GetString(buffer.WrittenSpan));
        var reader = new Utf8XmlReader(buffer.WrittenSpan);
        SoapEnvelope<GetQuote> back = SoapSerializer.Deserialize<GetQuote>(ref reader);
        Assert.AreEqual(SoapVersion.Soap12, back.Version);
        Assert.AreEqual(XmlTokenType.EndElement, reader.TokenType);
    }

    [TestMethod]
    public async Task AsyncStreams()
    {
        using var stream = new MemoryStream();
        await SoapSerializer.SerializeAsync(stream, new SoapEnvelope<GetQuote>(new GetQuote { Symbol = "A" }));
        stream.Position = 0;
        SoapEnvelope<GetQuote> back = await SoapSerializer.DeserializeAsync<GetQuote>(stream);
        Assert.AreEqual("A", back.Body!.Symbol);
    }

    [TestMethod]
    public void UsesTheContentOptions()
    {
        var options = new SoapSerializerOptions { SerializerOptions = new XmlSerializerOptions { WriteXmlDeclaration = true, WriteIndented = true } };
        string xml = SoapSerializer.Serialize(new SoapEnvelope<GetQuote>(new GetQuote { Symbol = "I" }), options);

        Assert.StartsWith("""<?xml version="1.0" encoding="utf-16"?>""", xml);
        Assert.Contains("\n", xml);
        Assert.AreEqual("I", SoapSerializer.Deserialize<GetQuote>(xml, options).Body!.Symbol);
    }

    [TestMethod]
    public void RejectsInvalidEnvelopes()
    {
        Assert.ThrowsExactly<XmlException>(() => SoapSerializer.Deserialize<GetQuote>("<GetQuote xmlns=\"urn:quotes\"/>"));
        Assert.ThrowsExactly<XmlException>(() => SoapSerializer.Deserialize<GetQuote>("<Envelope xmlns=\"urn:not-soap\"><Body/></Envelope>"));
        Assert.ThrowsExactly<XmlException>(() => SoapSerializer.Deserialize<GetQuote>($"<Envelope xmlns=\"{Soap11}\"><Header/></Envelope>"));

        // The body element must be the root element of the body type.
        Assert.ThrowsExactly<XmlException>(() => SoapSerializer.Deserialize<GetQuote>(
            $"<Envelope xmlns=\"{Soap11}\"><Body><GetQuoteResponse xmlns=\"urn:quotes\"/></Body></Envelope>"));
    }

    [TestMethod]
    public void OptionsBecomeReadOnly()
    {
        var options = new SoapSerializerOptions();
        _ = SoapSerializer.Serialize(new SoapEnvelope<GetQuote>(new GetQuote()), options);

        Assert.IsTrue(options.IsReadOnly);
        Assert.ThrowsExactly<InvalidOperationException>(() => options.Version = SoapVersion.Soap12);
        Assert.ThrowsExactly<InvalidOperationException>(() => options.KnownHeaders.Add<AuthHeader>());
        Assert.ThrowsExactly<ArgumentException>(() => new SoapSerializerOptions { EnvelopePrefix = "" });

        var copy = new SoapSerializerOptions(options) { Version = SoapVersion.Soap12 };
        Assert.AreEqual(SoapVersion.Soap12, copy.Version);
    }

    [TestMethod]
    public void NamespaceConstants()
    {
        Assert.AreEqual(Soap11, SoapNamespaces.GetEnvelopeNamespace(SoapVersion.Soap11));
        Assert.AreEqual(Soap12, Encoding.UTF8.GetString(SoapNamespaces.Soap12EnvelopeUtf8));
        Assert.IsTrue(SoapNamespaces.TryGetVersion(Soap12, out SoapVersion version));
        Assert.AreEqual(SoapVersion.Soap12, version);
        Assert.IsFalse(SoapNamespaces.TryGetVersion("urn:x", out _));
    }
}
