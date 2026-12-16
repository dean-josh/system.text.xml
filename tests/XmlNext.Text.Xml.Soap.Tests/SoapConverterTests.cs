using System.IO.Pipelines;
using XmlNext.Text.Xml.Nodes;
using XmlNext.Text.Xml.Serialization;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Soap.Tests;

[XmlRoot(Namespace = "urn:quotes")]
public class QuoteBatch
{
    [XmlElement("Quote")]
    public List<GetQuoteResponse> Quotes { get; set; } = new();
}

/// <summary>A message contract with a large body, for streaming.</summary>
public class QuoteBatchMessage
{
    [SoapHeader(MustUnderstand = true)]
    public AuthHeader? Auth { get; set; }

    [SoapBody]
    public QuoteBatch? Batch { get; set; }
}

/// <summary>Envelopes and faults as members of other types.</summary>
public class AuditRecord
{
    public string? Note { get; set; }

    /// <summary>In the SOAP 1.2 envelope namespace: the version comes from the element.</summary>
    [XmlElement(Namespace = SoapNamespaces.Soap12Envelope)]
    public SoapEnvelope<GetQuote>? Envelope { get; set; }

    /// <summary>In no namespace: the version comes from the Header / Body children.</summary>
    public SoapEnvelope<GetQuoteResponse>? Response { get; set; }

    public SoapFault? Error { get; set; }

    public int Count { get; set; }
}

/// <summary>Replaces the built-in fault converter: reasons are read in upper case.</summary>
public sealed class UpperCaseFaultConverter : XmlConverter<SoapFault>
{
    public override SoapFault? Read(ref Utf8XmlReader reader, Type typeToConvert, XmlSerializerOptions options)
    {
        SoapFault fault = new SoapFaultConverter().Read(ref reader, typeToConvert, options)!;
        fault.Reason = fault.Reason.ToUpperInvariant();
        return fault;
    }

    public override void Write(Utf8XmlWriter writer, SoapFault value, XmlSerializerOptions options) =>
        new SoapFaultConverter().Write(writer, value, options);
}

[TestClass]
public class SoapConverterTests
{
    private const string Soap11 = "http://schemas.xmlsoap.org/soap/envelope/";
    private const string Soap12 = "http://www.w3.org/2003/05/soap-envelope";

    private sealed class TrickleStream(byte[] data, int chunk) : MemoryStream(data)
    {
        public override int Read(byte[] buffer, int offset, int count) => base.Read(buffer, offset, Math.Min(count, chunk));

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            Task.FromResult(Read(buffer, offset, count));

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            new(base.Read(buffer.Span.Slice(0, Math.Min(buffer.Length, chunk))));
    }

    /// <summary>Counts the writes that reach the stream, to see the output being flushed as it is written.</summary>
    private sealed class CountingStream : MemoryStream
    {
        public int Writes { get; private set; }

        public override void Write(byte[] buffer, int offset, int count)
        {
            Writes++;
            base.Write(buffer, offset, count);
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            Writes++;
            base.Write(buffer);
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            Write(buffer, offset, count);
            return Task.CompletedTask;
        }

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Write(buffer.Span);
            return default;
        }
    }

    private static SoapEnvelope<QuoteBatch> CreateBatchEnvelope(int count, SoapVersion version)
    {
        var batch = new QuoteBatch();
        for (int i = 0; i < count; i++)
        {
            batch.Quotes.Add(new GetQuoteResponse { Price = i + 0.5m });
        }

        var envelope = new SoapEnvelope<QuoteBatch>(batch, version);
        envelope.Headers.Add(new AuthHeader { User = "u", Token = "t" }, mustUnderstand: true);
        envelope.Headers.Add(XmlNode.Parse("""<x:Trace xmlns:x="urn:trace"><x:Id>abc</x:Id></x:Trace>"""));
        return envelope;
    }

    private static SoapSerializerOptions SmallBuffers(SoapSerializerOptions? options = null, int bufferSize = 1)
    {
        var copy = options is null ? new SoapSerializerOptions() : new SoapSerializerOptions(options);
        copy.SerializerOptions = new XmlSerializerOptions { DefaultBufferSize = bufferSize };
        return copy;
    }

    private static void AssertBatch(SoapEnvelope<QuoteBatch> back, int count, SoapVersion version)
    {
        Assert.AreEqual(version, back.Version);
        Assert.HasCount(count, back.Body!.Quotes);
        Assert.AreEqual(count - 0.5m, back.Body.Quotes[^1].Price);
        Assert.AreEqual("u", back.Headers.GetValue<AuthHeader>()!.User);
        Assert.IsTrue(back.Headers[0].MustUnderstand);
        Assert.AreEqual("abc", back.Headers.FindRaw("Trace", "urn:trace")!.Element.Elements().Single().Text);
    }

    // ------------------------------------------------------------------ streaming

    [TestMethod]
    public void StreamsLargeEnvelopesInBothDirections()
    {
        foreach (SoapVersion version in new[] { SoapVersion.Soap11, SoapVersion.Soap12 })
        {
            SoapEnvelope<QuoteBatch> envelope = CreateBatchEnvelope(500, version);
            string expected = SoapSerializer.Serialize(envelope);

            // Written in passes: the output reaches the stream before the envelope is complete.
            var options = new SoapSerializerOptions();
            options.KnownHeaders.Add<AuthHeader>();
            using var stream = new CountingStream();
            SoapSerializer.Serialize(stream, envelope, SmallBuffers(options, 256));
            Assert.IsGreaterThan(10, stream.Writes);
            Assert.AreEqual(expected, Encoding.UTF8.GetString(stream.ToArray()));

            // Read as it arrives, a few bytes at a time and with the smallest buffer: every part is resumed.
            AssertBatch(SoapSerializer.Deserialize<QuoteBatch>(new TrickleStream(stream.ToArray(), 7), SmallBuffers(options)), 500, version);
            AssertBatch(SoapSerializer.Deserialize<QuoteBatch>(new TrickleStream(stream.ToArray(), 4096), SmallBuffers(options, 1024)), 500, version);
        }
    }

    [TestMethod]
    public async Task StreamsAsynchronouslyAndThroughPipes()
    {
        SoapEnvelope<QuoteBatch> envelope = CreateBatchEnvelope(300, SoapVersion.Soap12);
        string expected = SoapSerializer.Serialize(envelope);
        var options = new SoapSerializerOptions();
        options.KnownHeaders.Add<AuthHeader>();

        using var stream = new CountingStream();
        await SoapSerializer.SerializeAsync(stream, envelope, SmallBuffers(options, 512));
        Assert.IsGreaterThan(5, stream.Writes);
        Assert.AreEqual(expected, Encoding.UTF8.GetString(stream.ToArray()));
        AssertBatch(await SoapSerializer.DeserializeAsync<QuoteBatch>(new TrickleStream(stream.ToArray(), 13), SmallBuffers(options)), 300, SoapVersion.Soap12);

        var pipe = new Pipe();
        await SoapSerializer.SerializeAsync(pipe.Writer, envelope, SmallBuffers(options, 512));
        await pipe.Writer.CompleteAsync();
        SoapEnvelope<QuoteBatch> back = await SoapSerializer.DeserializeAsync<QuoteBatch>(pipe.Reader, SmallBuffers(options, 64));
        AssertBatch(back, 300, SoapVersion.Soap12);
    }

    [TestMethod]
    public async Task StreamsMessageContracts()
    {
        var message = new QuoteBatchMessage { Auth = new AuthHeader { User = "m" }, Batch = CreateBatchEnvelope(200, SoapVersion.Soap11).Body };
        string expected = SoapSerializer.SerializeMessage(message);

        using var stream = new CountingStream();
        SoapSerializer.SerializeMessage(stream, message, SmallBuffers(bufferSize: 256));
        Assert.IsGreaterThan(5, stream.Writes);
        Assert.AreEqual(expected, Encoding.UTF8.GetString(stream.ToArray()));

        QuoteBatchMessage back = SoapSerializer.DeserializeMessage<QuoteBatchMessage>(new TrickleStream(stream.ToArray(), 5), SmallBuffers());
        Assert.AreEqual("m", back.Auth!.User);
        Assert.HasCount(200, back.Batch!.Quotes);

        var pipe = new Pipe();
        await SoapSerializer.SerializeMessageAsync(pipe.Writer, message, SmallBuffers(bufferSize: 128));
        await pipe.Writer.CompleteAsync();
        QuoteBatchMessage piped = await SoapSerializer.DeserializeMessageAsync<QuoteBatchMessage>(pipe.Reader, SmallBuffers(bufferSize: 32));
        Assert.HasCount(200, piped.Batch!.Quotes);
    }

    [TestMethod]
    public void StreamedFaultsAndErrorsBehaveAsInMemory()
    {
        var fault = new SoapFault(SoapFaultCode.Sender, "no");
        fault.AddDetail(new QuoteError { Code = 3 });
        byte[] faultXml = SoapSerializer.SerializeToUtf8Bytes(new SoapEnvelope<SoapFault>(fault, SoapVersion.Soap12));

        SoapFaultException ex = Assert.ThrowsExactly<SoapFaultException>(() => SoapSerializer.Deserialize<GetQuote>(new TrickleStream(faultXml, 3), SmallBuffers()));
        Assert.AreEqual("no", ex.Fault.Reason);
        Assert.AreEqual(3, ex.Fault.GetDetail<QuoteError>()!.Code);
        Assert.AreEqual(SoapVersion.Soap12, ex.Version);

        string noBody = $"<Envelope xmlns=\"{Soap11}\"><Header/></Envelope>";
        Assert.ThrowsExactly<XmlException>(() => SoapSerializer.Deserialize<GetQuote>(new TrickleStream(Encoding.UTF8.GetBytes(noBody), 2), SmallBuffers()));

        string truncated = Encoding.UTF8.GetString(SoapSerializer.SerializeToUtf8Bytes(CreateBatchEnvelope(20, SoapVersion.Soap11)));
        truncated = truncated.Substring(0, truncated.Length - 40);
        Assert.ThrowsExactly<XmlException>(() => SoapSerializer.Deserialize<QuoteBatch>(new TrickleStream(Encoding.UTF8.GetBytes(truncated), 9), SmallBuffers()));

        // A nil envelope is rejected when streamed too, a byte at a time.
        string nil = $"<Envelope xmlns=\"{Soap11}\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\" xsi:nil=\"true\"></Envelope>";
        Assert.ThrowsExactly<XmlException>(() => SoapSerializer.Deserialize<GetQuote>(Encoding.UTF8.GetBytes(nil)));
        Assert.ThrowsExactly<XmlException>(() => SoapSerializer.Deserialize<GetQuote>(new TrickleStream(Encoding.UTF8.GetBytes(nil), 1), SmallBuffers()));

        // A null message is an argument error, before its contract is checked.
        Assert.ThrowsExactly<ArgumentNullException>(() => SoapSerializer.SerializeMessage<QuoteBatchMessage>(null!));
    }

    // ------------------------------------------------------------------ envelopes and faults as members

    [TestMethod]
    public void EnvelopesAndFaultsAreMembersOfOtherTypes()
    {
        var record = new AuditRecord
        {
            Note = "n",
            Envelope = new SoapEnvelope<GetQuote>(new GetQuote { Symbol = "IN" }),
            Response = new SoapEnvelope<GetQuoteResponse>(new GetQuoteResponse { Price = 2.5m }, SoapVersion.Soap12),
            Error = new SoapFault(SoapFaultCode.Sender, "bad") { Actor = "urn:a" },
            Count = 3,
        };
        record.Envelope.Headers.Add(new AuthHeader { User = "h" }, mustUnderstand: true);

        string xml = XmlSerializer.Serialize(record);
        Assert.Contains($"""<Envelope xmlns="{Soap12}" xmlns:soap="{Soap12}"><soap:Header>""", xml);
        Assert.Contains($"""<Response xmlns:soap="{Soap12}"><soap:Body><GetQuoteResponse xmlns="urn:quotes">""", xml);
        Assert.Contains($"""<Error xmlns:soap="{Soap11}"><faultcode>soap:Client</faultcode><faultstring>bad</faultstring><faultactor>urn:a</faultactor></Error>""", xml);

        AuditRecord back = XmlSerializer.Deserialize<AuditRecord>(xml)!;
        Assert.AreEqual("n", back.Note);
        Assert.AreEqual(SoapVersion.Soap12, back.Envelope!.Version);
        Assert.AreEqual("IN", back.Envelope.Body!.Symbol);
        Assert.IsTrue(back.Envelope.Headers.Single().MustUnderstand); // kept as XML: no known headers by default
        Assert.AreEqual(SoapVersion.Soap12, back.Response!.Version);
        Assert.AreEqual(2.5m, back.Response.Body!.Price);
        Assert.IsTrue(back.Error!.Code.Matches(SoapFaultCode.Sender));
        Assert.AreEqual("bad", back.Error.Reason);
        Assert.AreEqual("urn:a", back.Error.Actor);
        Assert.AreEqual(3, back.Count);

        // Streamed through the object converter, a byte at a time.
        AuditRecord streamed = XmlSerializer.Deserialize<AuditRecord>(new TrickleStream(Encoding.UTF8.GetBytes(xml), 1), new XmlSerializerOptions { DefaultBufferSize = 1 })!;
        Assert.AreEqual("IN", streamed.Envelope!.Body!.Symbol);
        Assert.AreEqual(2.5m, streamed.Response!.Body!.Price);
        Assert.AreEqual("bad", streamed.Error!.Reason);
        Assert.AreEqual(3, streamed.Count);
    }

    [TestMethod]
    public void TheFactoryCarriesSoapOptionsForMembers()
    {
        var soap = new SoapSerializerOptions { Version = SoapVersion.Soap12 };
        soap.KnownHeaders.Add<AuthHeader>();
        var options = new XmlSerializerOptions();
        options.Converters.Add(new SoapConverterFactory(soap));

        var record = new AuditRecord { Response = new SoapEnvelope<GetQuoteResponse>(new GetQuoteResponse { Price = 1 }) };
        record.Response.Headers.Add(new AuthHeader { User = "k" }, mustUnderstand: false);
        string xml = XmlSerializer.Serialize(record, options);
        Assert.Contains($"""<Response xmlns:soap="{Soap12}"><soap:Header>""", xml); // the options' version

        AuditRecord back = XmlSerializer.Deserialize<AuditRecord>(xml, options)!;
        Assert.AreEqual("k", back.Response!.Headers.GetValue<AuthHeader>()!.User); // a known header
    }

    [TestMethod]
    public void TheElementNamespaceAndTheEnvelopeVersionMustAgree()
    {
        var record = new AuditRecord { Envelope = new SoapEnvelope<GetQuote>(new GetQuote(), SoapVersion.Soap11) };
        Assert.ThrowsExactly<InvalidOperationException>(() => XmlSerializer.Serialize(record));
    }

    [TestMethod]
    public void FaultsCanUseACustomConverter()
    {
        var content = new XmlSerializerOptions();
        content.Converters.Add(new UpperCaseFaultConverter());
        var options = new SoapSerializerOptions { SerializerOptions = content };

        string xml = SoapSerializer.Serialize(new SoapEnvelope<SoapFault>(new SoapFault(SoapFaultCode.Receiver, "down")), options);
        Assert.Contains("<faultstring>down</faultstring>", xml);

        SoapFaultException ex = Assert.ThrowsExactly<SoapFaultException>(() => SoapSerializer.Deserialize<GetQuote>(xml, options));
        Assert.AreEqual("DOWN", ex.Fault.Reason);

        // Without it, the built-in converter reads the fault.
        Assert.AreEqual("down", SoapSerializer.Deserialize<SoapFault>(xml).Body!.Reason);
    }

    [TestMethod]
    public void EnvelopesWithoutHeadersOrBodyStillRoundTrip()
    {
        string xml = SoapSerializer.Serialize(new SoapEnvelope<GetQuote>(), new SoapSerializerOptions { Version = SoapVersion.Soap12 });
        Assert.AreEqual($"""<soap:Envelope xmlns:soap="{Soap12}"><soap:Body /></soap:Envelope>""", xml);

        // Elements after the body are skipped (SOAP 1.1), and the version is reported.
        string extra = $"""<s:Envelope xmlns:s="{Soap11}"><s:Body><GetQuote xmlns="urn:quotes"><Symbol>Z</Symbol></GetQuote></s:Body><x:After xmlns:x="urn:x"><x:Y/></x:After></s:Envelope>""";
        SoapEnvelope<GetQuote> back = SoapSerializer.Deserialize<GetQuote>(new TrickleStream(Encoding.UTF8.GetBytes(extra), 2), SmallBuffers());
        Assert.AreEqual("Z", back.Body!.Symbol);
        Assert.AreEqual(SoapVersion.Soap11, back.Version);
    }
}
