using XmlNext.Text.Xml.Nodes;
using XmlNext.Text.Xml.Soap.Security;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Soap.Tests;

/// <summary>A message contract carrying the Security header.</summary>
public class SecuredQuoteMessage
{
    [SoapHeader(MustUnderstand = true)]
    public WsSecurityHeader? Security { get; set; }

    [SoapBody]
    public GetQuote? Request { get; set; }
}

[TestClass]
public class WsSecurityTests
{
    private const string Soap11 = "http://schemas.xmlsoap.org/soap/envelope/";
    private const string Wsse = WsSecurityNamespaces.Wsse;
    private const string Wsu = WsSecurityNamespaces.Wsu;

    private static readonly DateTime s_created = new(2026, 10, 6, 12, 0, 0, DateTimeKind.Utc);
    private static readonly byte[] s_nonce = Enumerable.Range(0, 16).Select(i => (byte)i).ToArray();

    private static WsSecurityHeader CreateHeader(WsPasswordType type = WsPasswordType.Text) => new()
    {
        Timestamp = new WsTimestamp { Created = s_created, Expires = s_created.AddMinutes(5) },
        UsernameToken = new WsUsernameToken("user", "secret", type) { Nonce = s_nonce, Created = s_created },
    };

    private static SoapSerializerOptions CreateOptions()
    {
        var options = new SoapSerializerOptions();
        options.KnownHeaders.AddWsSecurity();
        return options;
    }

    [TestMethod]
    public void WritesTheStandardHeader()
    {
        var envelope = new SoapEnvelope<GetQuote>(new GetQuote { Symbol = "S" });
        envelope.Headers.AddWsSecurity(CreateHeader());
        string xml = SoapSerializer.Serialize(envelope);

        Assert.AreEqual(
            $"""<soap:Envelope xmlns:soap="{Soap11}"><soap:Header>""" +
            $"""<wsse:Security xmlns:wsse="{Wsse}" soap:mustUnderstand="1" xmlns:wsu="{Wsu}">""" +
            """<wsu:Timestamp><wsu:Created>2026-10-06T12:00:00.000Z</wsu:Created><wsu:Expires>2026-10-06T12:05:00.000Z</wsu:Expires></wsu:Timestamp>""" +
            """<wsse:UsernameToken><wsse:Username>user</wsse:Username>""" +
            $"""<wsse:Password Type="{WsSecurityNamespaces.PasswordText}">secret</wsse:Password>""" +
            $"""<wsse:Nonce EncodingType="{WsSecurityNamespaces.Base64Binary}">AAECAwQFBgcICQoLDA0ODw==</wsse:Nonce>""" +
            """<wsu:Created>2026-10-06T12:00:00.000Z</wsu:Created></wsse:UsernameToken>""" +
            """</wsse:Security></soap:Header><soap:Body><GetQuote xmlns="urn:quotes"><Symbol>S</Symbol></GetQuote></soap:Body></soap:Envelope>""",
            xml);
    }

    [TestMethod]
    public void WritesThePasswordDigest()
    {
        var envelope = new SoapEnvelope<GetQuote>(new GetQuote());
        envelope.Headers.AddWsSecurity(CreateHeader(WsPasswordType.Digest));
        string xml = SoapSerializer.Serialize(envelope);

        // Base64(SHA-1(nonce + "2026-10-06T12:00:00.000Z" + "secret")), computed independently.
        Assert.Contains($"""<wsse:Password Type="{WsSecurityNamespaces.PasswordDigest}">jPMcWLaX04fq9HSiYhu37vAhL8c=</wsse:Password>""", xml);
        Assert.DoesNotContain("secret", xml);
        Assert.AreEqual("jPMcWLaX04fq9HSiYhu37vAhL8c=", WsUsernameToken.ComputeDigest(s_nonce, "2026-10-06T12:00:00.000Z", "secret"));
    }

    [TestMethod]
    public void ReadsTheHeaderAndVerifiesPasswords()
    {
        foreach (WsPasswordType type in new[] { WsPasswordType.Text, WsPasswordType.Digest })
        {
            // (A non-empty body: an empty string element would read back as null and change the forwarded XML.)
            var envelope = new SoapEnvelope<GetQuote>(new GetQuote { Symbol = "S" }, SoapVersion.Soap12);
            envelope.Headers.AddWsSecurity(CreateHeader(type));
            string xml = SoapSerializer.Serialize(envelope);

            SoapEnvelope<GetQuote> back = SoapSerializer.Deserialize<GetQuote>(xml, CreateOptions());
            var block = (SoapHeaderBlock<WsSecurityHeader>)back.Headers.Single();
            Assert.IsTrue(block.MustUnderstand);
            Assert.AreEqual("wsse", block.Prefix);
            WsSecurityHeader security = block.Value;
            Assert.AreEqual(s_created, security.Timestamp!.Created);
            Assert.AreEqual(s_created.AddMinutes(5), security.Timestamp.Expires);

            WsUsernameToken token = security.UsernameToken!;
            Assert.AreEqual("user", token.Username);
            Assert.AreEqual(type, token.PasswordType);
            Assert.AreSequenceEqual(s_nonce, token.Nonce!);
            Assert.AreEqual(s_created, token.Created);
            Assert.IsTrue(token.VerifyPassword("secret"));
            Assert.IsFalse(token.VerifyPassword("Secret"));

            // Forwarded as it was read: the same password value (not a digest of the digest) and the same Created text.
            string forwarded = SoapSerializer.Serialize(back);
            Assert.AreEqual(xml, forwarded);
            Assert.IsTrue(SoapSerializer.Deserialize<GetQuote>(forwarded, CreateOptions()).Headers.GetValue<WsSecurityHeader>()!.UsernameToken!.VerifyPassword("secret"));
        }
    }

    [TestMethod]
    public void TryGetParsesRawHeaders()
    {
        var envelope = new SoapEnvelope<GetQuote>(new GetQuote());
        envelope.Headers.AddWsSecurity(WsSecurityHeader.Create("u", "p"));
        SoapEnvelope<GetQuote> back = SoapSerializer.Deserialize<GetQuote>(SoapSerializer.Serialize(envelope)); // no registration

        Assert.IsInstanceOfType<SoapRawHeaderBlock>(back.Headers.Single());
        Assert.IsTrue(back.Headers.Single().MustUnderstand);
        Assert.IsTrue(WsSecurityHeader.TryGet(back.Headers, out WsSecurityHeader? security));
        Assert.AreEqual("u", security.UsernameToken!.Username);
        Assert.IsTrue(security.UsernameToken.VerifyPassword("p"));
        Assert.IsNotNull(security.Timestamp!.Expires);

        Assert.IsFalse(WsSecurityHeader.TryGet(new SoapHeaderCollection(), out _));
    }

    [TestMethod]
    public void CreateGeneratesTheNonceCreatedAndExpiry()
    {
        WsSecurityHeader header = WsSecurityHeader.Create("u", "p", timestampLifetime: TimeSpan.FromMinutes(2));
        Assert.AreEqual(TimeSpan.FromMinutes(2), header.Timestamp!.Expires!.Value - header.Timestamp.Created);

        var envelope = new SoapEnvelope<GetQuote>(new GetQuote());
        envelope.Headers.AddWsSecurity(header);
        string xml = SoapSerializer.Serialize(envelope);
        Assert.Contains("<wsse:Nonce EncodingType=", xml);
        Assert.Contains("</wsu:Created></wsse:UsernameToken>", xml);

        header.UsernameToken!.IncludeNonce = false;
        header.UsernameToken.IncludeCreated = false;
        Assert.DoesNotContain("Nonce", SoapSerializer.Serialize(envelope));
    }

    [TestMethod]
    public void ValidatesTimes()
    {
        WsSecurityHeader header = CreateHeader();
        header.Validate(new WsSecurityValidationOptions { UtcNow = () => s_created.AddMinutes(1) });

        WsSecurityException expired = Assert.ThrowsExactly<WsSecurityException>(
            () => header.Validate(new WsSecurityValidationOptions { UtcNow = () => s_created.AddMinutes(11) }));
        Assert.IsTrue(expired.FaultCode.Matches(WsSecurityFaultCodes.MessageExpired));

        WsSecurityException future = Assert.ThrowsExactly<WsSecurityException>(
            () => header.Validate(new WsSecurityValidationOptions { UtcNow = () => s_created.AddMinutes(-6) }));
        Assert.IsTrue(future.FaultCode.Matches(WsSecurityFaultCodes.MessageExpired));

        var noTimestamp = new WsSecurityHeader { UsernameToken = new WsUsernameToken("u", "p") };
        WsSecurityException missing = Assert.ThrowsExactly<WsSecurityException>(
            () => noTimestamp.Validate(new WsSecurityValidationOptions { RequireTimestamp = true }));
        Assert.IsTrue(missing.FaultCode.Matches(WsSecurityFaultCodes.InvalidSecurity));
    }

    [TestMethod]
    public void NonceCacheRejectsReplays()
    {
        var cache = new WsNonceCache();
        var options = new WsSecurityValidationOptions { UtcNow = () => s_created.AddMinutes(1), NonceCache = cache };

        CreateHeader().Validate(options);
        Assert.AreEqual(1, cache.Count);

        WsSecurityException replay = Assert.ThrowsExactly<WsSecurityException>(() => CreateHeader().Validate(options));
        Assert.IsTrue(replay.FaultCode.Matches(WsSecurityFaultCodes.InvalidSecurity));

        // Another nonce is fine; a token without one is refused when a cache is set.
        WsSecurityHeader other = CreateHeader();
        other.UsernameToken!.Nonce = Enumerable.Range(1, 16).Select(i => (byte)i).ToArray();
        other.Validate(options);

        var noNonce = new WsSecurityHeader { UsernameToken = new WsUsernameToken("user", "secret") };
        WsSecurityException missing = Assert.ThrowsExactly<WsSecurityException>(() => noNonce.Validate(new WsSecurityValidationOptions { NonceCache = new WsNonceCache() }));
        Assert.IsTrue(missing.FaultCode.Matches(WsSecurityFaultCodes.InvalidSecurity));

        var noCreated = new WsSecurityHeader { UsernameToken = new WsUsernameToken("user", "secret") { Nonce = s_nonce } };
        WsSecurityException created = Assert.ThrowsExactly<WsSecurityException>(() => noCreated.Validate(new WsSecurityValidationOptions { NonceCache = new WsNonceCache() }));
        Assert.IsTrue(created.FaultCode.Matches(WsSecurityFaultCodes.InvalidSecurity));

        Assert.ThrowsExactly<InvalidOperationException>(
            () => CreateHeader().Validate(new WsSecurityValidationOptions { UtcNow = () => s_created, NonceCache = new WsNonceCache(), UsernameTokenLifetime = null }));
    }

    [TestMethod]
    public void NonceCacheForgetsExpiredEntriesAndRefusesWhenFull()
    {
        var cache = new WsNonceCache { MaxEntries = 1 };
        Assert.IsTrue(cache.TryAdd("a", s_created, s_created.AddMinutes(5)));
        Assert.IsFalse(cache.TryAdd("a", s_created.AddMinutes(1), s_created.AddMinutes(6)));
        Assert.IsFalse(cache.TryAdd("b", s_created.AddMinutes(1), s_created.AddMinutes(6)), "A full cache refuses new nonces.");
        Assert.IsTrue(cache.TryAdd("b", s_created.AddMinutes(10), s_created.AddMinutes(15)), "Expired entries are purged.");
        Assert.IsTrue(cache.TryAdd("a", s_created.AddMinutes(30), s_created.AddMinutes(35)));
    }

    [TestMethod]
    public void ExceptionsBecomeFaults()
    {
        var ex = new WsSecurityException(WsSecurityFaultCodes.FailedAuthentication, "The user name or password is not valid.");

        string soap11 = SoapSerializer.Serialize(new SoapEnvelope<SoapFault>(ex.ToFault(SoapVersion.Soap11)));
        Assert.Contains("<faultcode xmlns:c=\"" + Wsse + "\">c:FailedAuthentication</faultcode>", soap11);

        SoapFault fault12 = ex.ToFault(SoapVersion.Soap12);
        Assert.IsTrue(fault12.Code.Matches(SoapFaultCode.Sender));
        Assert.IsTrue(fault12.Code.Subcode!.Matches(WsSecurityFaultCodes.FailedAuthentication));
        Assert.AreEqual("The user name or password is not valid.", fault12.Reason);
    }

    [TestMethod]
    public void MessageContracts()
    {
        var message = new SecuredQuoteMessage { Security = CreateHeader(), Request = new GetQuote { Symbol = "M" } };
        string xml = SoapSerializer.SerializeMessage(message);
        Assert.Contains($"""<soap:Header><wsse:Security xmlns:wsse="{Wsse}" soap:mustUnderstand="1" xmlns:wsu="{Wsu}">""", xml);

        SecuredQuoteMessage back = SoapSerializer.DeserializeMessage<SecuredQuoteMessage>(xml, CreateOptions());
        Assert.AreEqual("user", back.Security!.UsernameToken!.Username);
        Assert.AreEqual("M", back.Request!.Symbol);

        // A member is read by the converter of its type: no registration is needed.
        Assert.AreEqual("user", SoapSerializer.DeserializeMessage<SecuredQuoteMessage>(xml).Security!.UsernameToken!.Username);
    }

    [TestMethod]
    public void KeepsOtherSecurityElements()
    {
        string xml = $"""
            <soap:Envelope xmlns:soap="{Soap11}">
              <soap:Header>
                <wsse:Security xmlns:wsse="{Wsse}" xmlns:wsu="{Wsu}" xmlns:ds="urn:ds" soap:mustUnderstand="1">
                  <wsse:UsernameToken><wsse:Username>u</wsse:Username><wsse:Password wsse:Type="{WsSecurityNamespaces.PasswordText}">p</wsse:Password></wsse:UsernameToken>
                  <ds:Signature><ds:SignatureValue>abc</ds:SignatureValue></ds:Signature>
                </wsse:Security>
              </soap:Header>
              <soap:Body><GetQuote xmlns="urn:quotes"/></soap:Body>
            </soap:Envelope>
            """;
        SoapEnvelope<GetQuote> envelope = SoapSerializer.Deserialize<GetQuote>(xml, CreateOptions());
        WsSecurityHeader security = envelope.Headers.GetValue<WsSecurityHeader>()!;

        Assert.IsTrue(security.UsernameToken!.VerifyPassword("p")); // a qualified wsse:Type is accepted when reading
        XmlElementNode signature = security.AdditionalElements.Single();
        Assert.AreEqual("Signature", signature.LocalName);
        Assert.AreEqual("urn:ds", signature.GetNamespaceUri());

        // Written back with its namespace declaration.
        SoapEnvelope<GetQuote> again = SoapSerializer.Deserialize<GetQuote>(SoapSerializer.Serialize(envelope), CreateOptions());
        XmlElementNode copy = again.Headers.GetValue<WsSecurityHeader>()!.AdditionalElements.Single();
        Assert.AreEqual("urn:ds", copy.GetNamespaceUri());
        Assert.AreEqual("abc", copy.Elements().Single().Text);
    }
}
