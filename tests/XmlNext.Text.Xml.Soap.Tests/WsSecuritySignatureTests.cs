using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Xml;
using XmlNext.Text.Xml.Nodes;
using XmlNext.Text.Xml.Soap.Security;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SystemXmlDocument = System.Xml.XmlDocument;
using SystemXmlElement = System.Xml.XmlElement;

namespace XmlNext.Text.Xml.Soap.Tests;

/// <summary>
/// WS-Security X.509 signatures of envelopes: each token reference both ways, interop with .NET's SignedXml (with wsu:Id
/// resolution) both ways, and the refusals: tampering, untrusted certificates, expired timestamps, signature wrapping.
/// </summary>
[TestClass]
public class WsSecuritySignatureTests
{
    private const string Soap11 = "http://schemas.xmlsoap.org/soap/envelope/";
    private const string Soap12 = "http://www.w3.org/2003/05/soap-envelope";
    private const string Wsa = "http://www.w3.org/2005/08/addressing";
    private const string Wsse = WsSecurityNamespaces.Wsse;
    private const string Wsu = WsSecurityNamespaces.Wsu;

    private static readonly DateTime s_now = new(2026, 11, 24, 12, 0, 0, DateTimeKind.Utc);
    private static readonly X509Certificate2 s_certificate = CreateCertificate("CN=wss-signer");
    private static readonly X509Certificate2 s_other = CreateCertificate("CN=someone-else");

    private static X509Certificate2 CreateCertificate(string subject)
    {
        using RSA rsa = RSA.Create(2048);
        var request = new CertificateRequest(subject, rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
        return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
    }

    private static string Envelope(string soap = Soap11, string header = "") =>
        $"<s:Envelope xmlns:s=\"{soap}\">{header}<s:Body><GetQuote xmlns=\"urn:quotes\"><Symbol>MSFT</Symbol></GetQuote></s:Body></s:Envelope>";

    private static WsSignatureOptions SignOptions(WsTokenReference reference = WsTokenReference.BinarySecurityToken) =>
        new(s_certificate) { TokenReference = reference, UtcNow = () => s_now };

    private static WsSignatureVerificationOptions VerifyOptions(DateTime? now = null)
    {
        var options = new WsSignatureVerificationOptions { UtcNow = () => now ?? s_now.AddMinutes(1) };
        options.TrustedCertificates.Add(s_certificate);
        return options;
    }

    private static SystemXmlDocument LoadSystemXml(string xml)
    {
        var document = new SystemXmlDocument { PreserveWhitespace = true, XmlResolver = null };
        document.LoadXml(xml);
        return document;
    }

    /// <summary>SignedXml with WS-Security's wsu:Id resolution.</summary>
    private sealed class WsuSignedXml(SystemXmlDocument document) : SignedXml(document)
    {
        public override SystemXmlElement? GetIdElement(SystemXmlDocument? document, string idValue)
        {
            foreach (SystemXmlElement element in document!.SelectNodes("//*")!)
            {
                if (element.GetAttribute("Id", Wsu) == idValue)
                {
                    return element;
                }
            }

            return base.GetIdElement(document, idValue);
        }
    }

    [TestMethod]
    [DataRow(WsTokenReference.BinarySecurityToken)]
    [DataRow(WsTokenReference.IssuerSerial)]
    [DataRow(WsTokenReference.Thumbprint)]
    [DataRow(WsTokenReference.SubjectKeyIdentifier)]
    public void EachTokenReferenceSignsAndVerifies(WsTokenReference reference)
    {
        string signed = WsSecuritySignature.Sign(Envelope(), SignOptions(reference));
        WsSignatureVerificationResult result = WsSecuritySignature.Verify(signed, VerifyOptions());
        Assert.IsTrue(result.IsValid, result.Error);
        Assert.AreEqual(s_certificate.Thumbprint, result.Certificate!.Thumbprint);
        CollectionAssert.AreEquivalent(new[] { "{" + Wsu + "}Timestamp", "{" + Soap11 + "}Body" }, result.SignedParts.ToArray());
        Assert.AreEqual(reference == WsTokenReference.BinarySecurityToken, signed.Contains("BinarySecurityToken"));
    }

    [TestMethod]
    public void Soap12AndExistingHeadersWork()
    {
        string header = $"<s:Header><wsa:To xmlns:wsa=\"{Wsa}\">http://example.org/quotes</wsa:To></s:Header>";
        WsSignatureOptions options = SignOptions();
        options.SignAllHeaders = false;
        options.SignedHeaders.Add(("To", Wsa));
        byte[] signed = WsSecuritySignature.Sign(Encoding.UTF8.GetBytes(Envelope(Soap12, header)), options);

        WsSignatureVerificationOptions verify = VerifyOptions();
        verify.RequiredSignedHeaders.Add(("To", Wsa));
        WsSignatureVerificationResult result = WsSecuritySignature.Verify(signed, verify);
        Assert.IsTrue(result.IsValid, result.Error);
        Assert.HasCount(3, result.SignedParts);

        WsSignatureOptions bodyOnly = SignOptions();
        bodyOnly.SignAllHeaders = false;
        string unsignedTo = WsSecuritySignature.Sign(Envelope(Soap12, header), bodyOnly);
        Assert.IsFalse(WsSecuritySignature.Verify(unsignedTo, verify).IsValid, "a required header that is not signed");
        Assert.AreEqual($"The header {{{Wsa}}}To is not signed.", WsSecuritySignature.Verify(unsignedTo, VerifyOptions()).Error, "every header must be signed by default");

        WsSignatureVerificationOptions lenient = VerifyOptions();
        lenient.RequireSignedHeaders = false;
        Assert.IsTrue(WsSecuritySignature.Verify(unsignedTo, lenient).IsValid);
        Assert.IsTrue(WsSecuritySignature.Verify(WsSecuritySignature.Sign(Envelope(Soap12, header), SignOptions()), VerifyOptions()).IsValid, "all headers are signed by default");
    }

    [TestMethod]
    public void SignedXmlAcceptsOurSignature()
    {
        string signed = WsSecuritySignature.Sign(Envelope(), SignOptions());
        SystemXmlDocument document = LoadSystemXml(signed);
        var check = new WsuSignedXml(document);
        check.LoadXml((SystemXmlElement)document.GetElementsByTagName("Signature", SignedXml.XmlDsigNamespaceUrl)[0]!);
        Assert.IsTrue(check.CheckSignature(s_certificate.GetRSAPublicKey()!));
        Assert.AreEqual(2, check.SignedInfo!.References.Count);
    }

    [TestMethod]
    public void WeAcceptSignedXmlsSignature()
    {
        string token = Convert.ToBase64String(s_certificate.RawData);
        string xml =
            $"<s:Envelope xmlns:s=\"{Soap11}\" xmlns:wsse=\"{Wsse}\" xmlns:wsu=\"{Wsu}\"><s:Header><wsse:Security s:mustUnderstand=\"1\">" +
            "<wsu:Timestamp wsu:Id=\"TS-1\"><wsu:Created>2026-11-24T12:00:00.000Z</wsu:Created><wsu:Expires>2026-11-24T12:05:00.000Z</wsu:Expires></wsu:Timestamp>" +
            $"<wsse:BinarySecurityToken wsu:Id=\"X509-1\" ValueType=\"{WsSecuritySignature.X509v3}\" EncodingType=\"{WsSecurityNamespaces.Base64Binary}\">{token}</wsse:BinarySecurityToken>" +
            "</wsse:Security></s:Header><s:Body wsu:Id=\"Body-1\"><GetQuote xmlns=\"urn:quotes\"><Symbol>MSFT</Symbol></GetQuote></s:Body></s:Envelope>";
        SystemXmlDocument document = LoadSystemXml(xml);
        using RSA key = s_certificate.GetRSAPrivateKey()!;
        var signer = new WsuSignedXml(document) { SigningKey = key };
        signer.SignedInfo!.CanonicalizationMethod = SignedXml.XmlDsigExcC14NTransformUrl;
        signer.SignedInfo.SignatureMethod = SignedXml.XmlDsigRSASHA256Url;
        foreach (string id in new[] { "TS-1", "Body-1" })
        {
            var reference = new Reference("#" + id) { DigestMethod = SignedXml.XmlDsigSHA256Url };
            reference.AddTransform(new XmlDsigExcC14NTransform());
            signer.AddReference(reference);
        }

        SystemXmlElement str = document.CreateElement("wsse", "SecurityTokenReference", Wsse);
        SystemXmlElement tokenReference = document.CreateElement("wsse", "Reference", Wsse);
        tokenReference.SetAttribute("URI", "#X509-1");
        tokenReference.SetAttribute("ValueType", WsSecuritySignature.X509v3);
        str.AppendChild(tokenReference);
        var keyInfo = new KeyInfo();
        keyInfo.AddClause(new KeyInfoNode(str));
        signer.KeyInfo = keyInfo;
        signer.ComputeSignature();
        document.GetElementsByTagName("Security", Wsse)[0]!.AppendChild(document.ImportNode(signer.GetXml(), true));

        WsSignatureVerificationResult result = WsSecuritySignature.Verify(document.OuterXml, VerifyOptions());
        Assert.IsTrue(result.IsValid, result.Error);
    }

    [TestMethod]
    public void TamperedBodyIsRefused()
    {
        string signed = WsSecuritySignature.Sign(Envelope(), SignOptions());
        WsSignatureVerificationResult result = WsSecuritySignature.Verify(signed.Replace("MSFT", "CONTOSO"), VerifyOptions());
        Assert.IsFalse(result.IsValid);
    }

    [TestMethod]
    public void UntrustedCertificatesAreRefused()
    {
        string signed = WsSecuritySignature.Sign(Envelope(), SignOptions());
        var options = new WsSignatureVerificationOptions { UtcNow = () => s_now };
        options.TrustedCertificates.Add(s_other);
        Assert.IsFalse(WsSecuritySignature.Verify(signed, options).IsValid);

        options.ValidateCertificate = certificate => certificate.Subject == "CN=wss-signer";
        Assert.IsTrue(WsSecuritySignature.Verify(signed, options).IsValid, "the validation callback accepts it");

        string bySerial = WsSecuritySignature.Sign(Envelope(), SignOptions(WsTokenReference.IssuerSerial));
        Assert.IsFalse(WsSecuritySignature.Verify(bySerial, options).IsValid, "a reference to a certificate the receiver does not have");
    }

    [TestMethod]
    public void TimestampsAreChecked()
    {
        string signed = WsSecuritySignature.Sign(Envelope(), SignOptions());
        Assert.IsFalse(WsSecuritySignature.Verify(signed, VerifyOptions(s_now.AddMinutes(11))).IsValid, "expired (5 minutes + 5 minutes of skew)");
        Assert.IsFalse(WsSecuritySignature.Verify(signed, VerifyOptions(s_now.AddMinutes(-6))).IsValid, "created in the future");
        Assert.IsTrue(WsSecuritySignature.Verify(signed, VerifyOptions(s_now.AddMinutes(9))).IsValid, "within the skew");

        WsSignatureOptions noTimestamp = SignOptions();
        noTimestamp.SignTimestamp = false;
        string withoutTimestamp = WsSecuritySignature.Sign(Envelope(), noTimestamp);
        Assert.IsFalse(WsSecuritySignature.Verify(withoutTimestamp, VerifyOptions()).IsValid);
        WsSignatureVerificationOptions optional = VerifyOptions();
        optional.RequireSignedTimestamp = false;
        Assert.IsTrue(WsSecuritySignature.Verify(withoutTimestamp, optional).IsValid);
    }

    [TestMethod]
    public void SignatureWrappingIsRefused()
    {
        // The signed Body is moved into a header; a new Body, without the Id, takes its place.
        string signed = WsSecuritySignature.Sign(Envelope(), SignOptions());
        XmlDocumentNode document = XmlDocumentNode.Parse(signed, new XmlDocumentOptions { PreserveWhitespace = true });
        XmlElementNode envelope = document.DocumentElement!;
        XmlElementNode header = envelope.ChildNodes.OfType<XmlElementNode>().First(e => e.LocalName == "Header");
        XmlElementNode body = envelope.ChildNodes.OfType<XmlElementNode>().First(e => e.LocalName == "Body");
        var wrapper = new XmlElementNode("w:Wrapper");
        wrapper.SetAttribute("xmlns:w", "urn:attacker");
        wrapper.Add(body.DeepClone());
        header.Add(wrapper);
        body.Attributes.Remove("wsu:Id");
        body.ChildNodes.Clear();
        body.Add(new XmlElementNode("GetQuote", new XmlElementNode("Symbol", "CONTOSO")));

        WsSignatureVerificationResult result = WsSecuritySignature.Verify(envelope.ToXmlString(), VerifyOptions());
        Assert.IsFalse(result.IsValid);
        Assert.AreEqual("The Body is not signed.", result.Error);
    }

    private static IEnumerable<XmlElementNode> Descendants(XmlElementNode element)
    {
        foreach (XmlElementNode child in element.ChildNodes.OfType<XmlElementNode>())
        {
            yield return child;
            foreach (XmlElementNode descendant in Descendants(child))
            {
                yield return descendant;
            }
        }
    }

    [TestMethod]
    public void WhatTheMessageChoosesIsAnInvalidResultNotAnException()
    {
        // Inclusive C14N with a PrefixList (which only Exclusive C14N takes), naming a trusted certificate by issuer and serial.
        string signed = WsSecuritySignature.Sign(Envelope(), SignOptions(WsTokenReference.IssuerSerial));
        XmlDocumentNode document = XmlDocumentNode.Parse(signed, new XmlDocumentOptions { PreserveWhitespace = true });
        XmlElementNode method = Descendants(document.DocumentElement!).First(e => e.LocalName == "CanonicalizationMethod");
        method.SetAttribute("Algorithm", "http://www.w3.org/TR/2001/REC-xml-c14n-20010315");
        XmlElementNode prefixList = method.AddElement("ec:InclusiveNamespaces");
        prefixList.SetAttribute("xmlns:ec", "http://www.w3.org/2001/10/xml-exc-c14n#");
        prefixList.SetAttribute("PrefixList", "s");
        WsSignatureVerificationResult result = WsSecuritySignature.Verify(document.DocumentElement!.ToXmlString(), VerifyOptions());
        Assert.IsFalse(result.IsValid);
    }

    [TestMethod]
    public void DuplicatePartsAndBadTimestampsAreRefused()
    {
        string signed = WsSecuritySignature.Sign(Envelope(), SignOptions());
        XmlDocumentNode document = XmlDocumentNode.Parse(signed, new XmlDocumentOptions { PreserveWhitespace = true });
        XmlElementNode envelope = document.DocumentElement!;
        envelope.Add(new XmlElementNode("s:Body", new XmlElementNode("GetQuote", new XmlElementNode("Symbol", "CONTOSO"))));
        Assert.AreEqual("The envelope must have one Body and at most one Header.", WsSecuritySignature.Verify(envelope.ToXmlString(), VerifyOptions()).Error);

        // A signed timestamp whose Created is not an xsd:dateTime (the signer keeps the Timestamp it finds).
        string header = $"<s:Header><wsse:Security xmlns:wsse=\"{Wsse}\"><wsu:Timestamp xmlns:wsu=\"{Wsu}\"><wsu:Created>11/24/2026 12:00</wsu:Created>" +
            "<wsu:Expires>2026-11-24T12:05:00.000Z</wsu:Expires></wsu:Timestamp></wsse:Security></s:Header>";
        string badCreated = WsSecuritySignature.Sign(Envelope(Soap11, header), SignOptions());
        Assert.AreEqual("The Timestamp's Created is not a date.", WsSecuritySignature.Verify(badCreated, VerifyOptions()).Error);
    }

    [TestMethod]
    public void WhatIsNotASignedEnvelopeIsRefused()
    {
        Assert.ThrowsExactly<ArgumentException>(() => WsSecuritySignature.Sign("<order/>", SignOptions()));
        Assert.IsFalse(WsSecuritySignature.Verify(Envelope(), VerifyOptions()).IsValid);
        Assert.IsFalse(WsSecuritySignature.Verify("<s:Envelope", VerifyOptions()).IsValid);
        using RSA rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=no-ski", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using X509Certificate2 withoutSki = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        Assert.ThrowsExactly<ArgumentException>(() => WsSecuritySignature.Sign(Envelope(), new WsSignatureOptions(withoutSki) { TokenReference = WsTokenReference.SubjectKeyIdentifier }));
    }
}
