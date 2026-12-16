using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Xml;
using XmlNext.Text.Xml.Nodes;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using StxDocument = XmlNext.Text.Xml.XmlDocument;
using SystemXmlDocument = System.Xml.XmlDocument;
using SystemXmlElement = System.Xml.XmlElement;

namespace XmlNext.Text.Xml.Security.Tests;

/// <summary>
/// XML signatures, against .NET's SignedXml both ways: what XmlNext.Text.Xml signs, SignedXml accepts, and what SignedXml
/// signs, XmlNext.Text.Xml accepts; tampering, wrong keys, duplicate Ids, unsupported transforms and SHA-1 are refused.
/// </summary>
[TestClass]
public class XmlSignatureTests
{
    private const string Order = "<order xmlns=\"urn:orders\" xmlns:x=\"urn:x\">\n  <item Id=\"i1\" x:sku=\"A-1\">Widget</item>\n  <total Id=\"t1\">5</total>\n  <!-- not signed -->\n</order>";

    private static readonly RSA s_rsa = RSA.Create(2048);

    private static XmlDocumentNode ParseMutable(string xml) => XmlDocumentNode.Parse(xml, new XmlDocumentOptions { PreserveWhitespace = true });

    private static StxDocument ParseReadOnly(string xml) => StxDocument.Parse(xml, new XmlDocumentOptions { PreserveWhitespace = true });

    private static SystemXmlDocument LoadSystemXml(string xml)
    {
        var document = new SystemXmlDocument { PreserveWhitespace = true, XmlResolver = null };
        document.LoadXml(xml);
        return document;
    }

    /// <summary>Checks a signed document with .NET's SignedXml.</summary>
    private static bool DotNetAccepts(string xml, AsymmetricAlgorithm key)
    {
        SystemXmlDocument document = LoadSystemXml(xml);
        var signed = new SignedXml(document);
        signed.LoadXml((SystemXmlElement)document.GetElementsByTagName("Signature", SignedXml.XmlDsigNamespaceUrl)[0]!);
        return signed.CheckSignature(key);
    }

    /// <summary>Checks a signed document with XmlNext.Text.Xml.</summary>
    private static XmlSignatureVerificationResult WeVerify(string xml, XmlSignatureKey key, XmlSignatureVerificationOptions? options = null)
    {
        StxDocument document = ParseReadOnly(xml);
        Assert.IsTrue(XmlSignatureVerifier.TryFindSignature(document, out XmlElement signature));
        return XmlSignatureVerifier.Verify(signature, key, options);
    }

    private static string SignWithDotNet(string xml, Action<SignedXml> configure, string? into = null)
    {
        SystemXmlDocument document = LoadSystemXml(xml);
        var signed = new SignedXml(document) { SigningKey = s_rsa };
        signed.SignedInfo!.SignatureMethod = SignedXml.XmlDsigRSASHA256Url;
        configure(signed);
        signed.ComputeSignature();
        SystemXmlElement parent = into is null ? document.DocumentElement! : (SystemXmlElement)document.GetElementsByTagName(into)[0]!;
        parent.AppendChild(document.ImportNode(signed.GetXml(), deep: true));
        return document.OuterXml;
    }

    private static Reference DotNetReference(string uri, bool enveloped, Transform? canonicalization, string digest = SignedXml.XmlDsigSHA256Url)
    {
        var reference = new Reference(uri) { DigestMethod = digest };
        if (enveloped)
        {
            reference.AddTransform(new XmlDsigEnvelopedSignatureTransform());
        }

        if (canonicalization is not null)
        {
            reference.AddTransform(canonicalization);
        }

        return reference;
    }

    public static IEnumerable<object[]> Methods() =>
    [
        [XmlCanonicalizationMethod.Exclusive10, XmlCanonicalizationMethod.Exclusive10, "ds"],
        [XmlCanonicalizationMethod.Canonical10, XmlCanonicalizationMethod.Canonical10, "ds"],
        [XmlCanonicalizationMethod.Exclusive10, XmlCanonicalizationMethod.Canonical10, ""],
        [XmlCanonicalizationMethod.Canonical10WithComments, XmlCanonicalizationMethod.Exclusive10WithComments, "sig"],
    ];

    [TestMethod]
    [DynamicData(nameof(Methods))]
    public void DocumentsWeSignAreAcceptedByDotNet(XmlCanonicalizationMethod signedInfo, XmlCanonicalizationMethod transform, string prefix)
    {
        XmlDocumentNode document = ParseMutable(Order);
        var options = new XmlSignatureOptions { CanonicalizationMethod = signedInfo, Prefix = prefix };
        XmlSigner.Sign(document.DocumentElement!, [new XmlSignatureReference("") { Enveloped = true, CanonicalizationMethod = transform }], XmlSignatureKey.FromRsa(s_rsa), options);
        string xml = document.DocumentElement!.ToXmlString();

        Assert.IsTrue(DotNetAccepts(xml, s_rsa), xml);
        XmlSignatureVerificationResult result = WeVerify(xml, XmlSignatureKey.FromRsa(s_rsa));
        Assert.IsTrue(result.IsValid, result.Error);
        Assert.AreEqual("order", result.SignedElements[0].LocalName);
    }

    [TestMethod]
    public void ElementsWeSignByIdAreAcceptedByDotNet()
    {
        XmlDocumentNode document = ParseMutable(Order);
        XmlSigner.Sign(
            document.DocumentElement!,
            [XmlSignatureReference.Element("i1"), new XmlSignatureReference("#t1") { CanonicalizationMethod = XmlCanonicalizationMethod.Canonical10, DigestAlgorithm = XmlSignatureAlgorithms.Sha512 }],
            XmlSignatureKey.FromRsa(s_rsa, XmlSignatureAlgorithms.RsaSha512),
            new XmlSignatureOptions { InclusiveNamespacePrefixes = ["x"] });
        string xml = document.DocumentElement!.ToXmlString();

        Assert.IsTrue(DotNetAccepts(xml, s_rsa), xml);
        XmlSignatureVerificationResult result = WeVerify(xml, XmlSignatureKey.FromRsa(s_rsa));
        Assert.IsTrue(result.IsValid, result.Error);
        CollectionAssert.AreEqual(new[] { "item", "total" }, result.SignedElements.Select(e => e.LocalName).ToArray());
        CollectionAssert.AreEqual(new[] { "#i1", "#t1" }, result.References.ToArray());
    }

    public static IEnumerable<object[]> DotNetSignatures() =>
    [
        ["enveloped, exclusive"],
        ["enveloped, inclusive"],
        ["enveloped only (default canonicalization)"],
        ["by Id, no transforms"],
        ["by Id, exclusive with prefixes"],
        ["with comments"],
    ];

    private static void Configure(string name, SignedXml s)
    {
        switch (name)
        {
            case "enveloped, exclusive":
                s.SignedInfo!.CanonicalizationMethod = SignedXml.XmlDsigExcC14NTransformUrl;
                s.AddReference(DotNetReference("", enveloped: true, new XmlDsigExcC14NTransform()));
                break;
            case "enveloped, inclusive":
                s.SignedInfo!.CanonicalizationMethod = SignedXml.XmlDsigC14NTransformUrl;
                s.AddReference(DotNetReference("", enveloped: true, new XmlDsigC14NTransform()));
                break;
            case "enveloped only (default canonicalization)":
                s.AddReference(DotNetReference("", enveloped: true, null));
                break;
            case "by Id, no transforms":
                s.AddReference(DotNetReference("#t1", enveloped: false, null));
                break;
            case "by Id, exclusive with prefixes":
                s.SignedInfo!.CanonicalizationMethod = SignedXml.XmlDsigExcC14NTransformUrl;
                s.AddReference(DotNetReference("#i1", enveloped: false, new XmlDsigExcC14NTransform("x")));
                s.AddReference(DotNetReference("#t1", enveloped: false, new XmlDsigExcC14NTransform(), SignedXml.XmlDsigSHA512Url));
                break;
            case "with comments":
                s.SignedInfo!.CanonicalizationMethod = SignedXml.XmlDsigC14NWithCommentsTransformUrl;
                s.AddReference(DotNetReference("", enveloped: true, new XmlDsigExcC14NTransform(includeComments: true)));
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(name));
        }
    }

    [TestMethod]
    [DynamicData(nameof(DotNetSignatures))]
    public void DocumentsDotNetSignsAreAcceptedByUs(string name)
    {
        string xml = SignWithDotNet(Order, s => Configure(name, s));
        Assert.IsTrue(DotNetAccepts(xml, s_rsa), name);
        XmlSignatureVerificationResult result = WeVerify(xml, XmlSignatureKey.FromRsa(s_rsa));
        Assert.IsTrue(result.IsValid, $"{name}: {result.Error}\n{xml}");

        // Any change to what is signed breaks it.
        string tampered = xml.Replace(">5<", ">6<").Replace(">Widget<", ">Gadget<");
        Assert.IsFalse(WeVerify(tampered, XmlSignatureKey.FromRsa(s_rsa)).IsValid, name + ", tampered");
        Assert.IsFalse(WeVerify(xml, XmlSignatureKey.FromRsa(RSA.Create(2048))).IsValid, name + ", another key");
    }

    [TestMethod]
    public void CommentsAndUnsignedPartsDoNotMatter()
    {
        string xml = SignWithDotNet(Order, s => s.AddReference(DotNetReference("#t1", enveloped: false, new XmlDsigExcC14NTransform())));
        string changed = xml.Replace("not signed", "changed").Replace(">Widget<", ">Gadget<");
        XmlSignatureVerificationResult result = WeVerify(changed, XmlSignatureKey.FromRsa(s_rsa));
        Assert.IsTrue(result.IsValid, result.Error);
        Assert.AreEqual("total", result.SignedElements.Single().LocalName, "only total is signed: the application must check what it uses");
    }

    [TestMethod]
    public void Sha1IsAcceptedOnlyWhenAllowed()
    {
        string xml = SignWithDotNet(Order, s =>
        {
            s.SignedInfo!.SignatureMethod = SignedXml.XmlDsigRSASHA1Url;
            s.AddReference(DotNetReference("", enveloped: true, new XmlDsigExcC14NTransform(), SignedXml.XmlDsigSHA1Url));
        });

        XmlSignatureVerificationResult refused = WeVerify(xml, XmlSignatureKey.FromRsa(s_rsa));
        Assert.IsFalse(refused.IsValid);
        Assert.Contains("SHA-1", refused.Error!);
        XmlSignatureVerificationResult allowed = WeVerify(xml, XmlSignatureKey.FromRsa(s_rsa), new XmlSignatureVerificationOptions { AllowSha1 = true });
        Assert.IsTrue(allowed.IsValid, allowed.Error);
    }

    [TestMethod]
    public void HmacSignaturesWorkBothWays()
    {
        byte[] secret = RandomNumberGenerator.GetBytes(32);
        SystemXmlDocument document = LoadSystemXml(Order);
        var signed = new SignedXml(document);
        signed.AddReference(DotNetReference("", enveloped: true, new XmlDsigExcC14NTransform()));
        signed.ComputeSignature(new HMACSHA256(secret));
        document.DocumentElement!.AppendChild(document.ImportNode(signed.GetXml(), deep: true));
        XmlSignatureVerificationResult result = WeVerify(document.OuterXml, XmlSignatureKey.FromHmac(secret));
        Assert.IsTrue(result.IsValid, result.Error);
        Assert.AreEqual(XmlSignatureAlgorithms.HmacSha256, result.SignatureAlgorithm);
        Assert.IsFalse(WeVerify(document.OuterXml, XmlSignatureKey.FromHmac(new byte[32])).IsValid);
        Assert.IsFalse(WeVerify(document.OuterXml, XmlSignatureKey.FromRsa(s_rsa)).IsValid, "an RSA key for an HMAC signature");

        XmlDocumentNode ours = ParseMutable(Order);
        XmlSigner.SignDocument(ours, XmlSignatureKey.FromHmac(secret));
        SystemXmlDocument check = LoadSystemXml(ours.DocumentElement!.ToXmlString());
        var dotNet = new SignedXml(check);
        dotNet.LoadXml((SystemXmlElement)check.GetElementsByTagName("Signature", SignedXml.XmlDsigNamespaceUrl)[0]!);
        Assert.IsTrue(dotNet.CheckSignature(new HMACSHA256(secret)));
    }

    [TestMethod]
    public void CertificatesAreInKeyInfoAndEcdsaWorks()
    {
        using ECDsa ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=signer", ecdsa, HashAlgorithmName.SHA256);
        using X509Certificate2 certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        XmlDocumentNode document = ParseMutable(Order);
        XmlSigner.SignDocument(document, XmlSignatureKey.FromCertificate(certificate));
        string xml = document.DocumentElement!.ToXmlString();

        StxDocument parsed = ParseReadOnly(xml);
        Assert.IsTrue(XmlSignatureVerifier.TryFindSignature(parsed, out XmlElement signature));
        X509Certificate2 fromKeyInfo = XmlSignatureVerifier.GetCertificates(signature).Single();
        Assert.AreEqual(certificate.Thumbprint, fromKeyInfo.Thumbprint);
        XmlSignatureVerificationResult result = XmlSignatureVerifier.Verify(signature, XmlSignatureKey.FromCertificate(fromKeyInfo));
        Assert.IsTrue(result.IsValid, result.Error);
        Assert.AreEqual(XmlSignatureAlgorithms.EcdsaSha256, result.SignatureAlgorithm);
    }

    [TestMethod]
    public void DuplicateIdsAndUnsupportedTransformsAreRefused()
    {
        string xml = SignWithDotNet(Order, s => s.AddReference(DotNetReference("#t1", enveloped: false, new XmlDsigExcC14NTransform())));
        string duplicated = xml.Replace("</order>", "<total Id=\"t1\">5</total></order>");
        XmlSignatureVerificationResult result = WeVerify(duplicated, XmlSignatureKey.FromRsa(s_rsa));
        Assert.IsFalse(result.IsValid);
        Assert.Contains("More than one", result.Error!);

        string xpath = SignWithDotNet(Order, s =>
        {
            Reference reference = DotNetReference("", enveloped: true, null);
            var expression = new SystemXmlDocument();
            expression.LoadXml("<XPath xmlns=\"http://www.w3.org/2000/09/xmldsig#\">true()</XPath>");
            var xpathTransform = new XmlDsigXPathTransform();
            xpathTransform.LoadInnerXml(expression.ChildNodes);
            reference.AddTransform(xpathTransform);
            s.AddReference(reference);
        });
        XmlSignatureVerificationResult refused = WeVerify(xpath, XmlSignatureKey.FromRsa(s_rsa));
        Assert.IsFalse(refused.IsValid);
        Assert.Contains("not supported", refused.Error!);
    }

    [TestMethod]
    public void SigningAnUnknownIdLeavesTheDocumentAsItWas()
    {
        XmlDocumentNode document = ParseMutable(Order);
        string before = document.DocumentElement!.ToXmlString();
        Assert.ThrowsExactly<InvalidOperationException>(() => XmlSigner.Sign(document.DocumentElement!, [XmlSignatureReference.Element("missing")], XmlSignatureKey.FromRsa(s_rsa)));
        Assert.AreEqual(before, document.DocumentElement!.ToXmlString());
    }

    [TestMethod]
    public void AReferenceContainingTheSignatureMustBeEnveloped()
    {
        XmlDocumentNode document = ParseMutable(Order);
        string before = document.DocumentElement!.ToXmlString();
        Assert.ThrowsExactly<ArgumentException>(() => XmlSigner.Sign(document.DocumentElement!, [new XmlSignatureReference("")], XmlSignatureKey.FromRsa(s_rsa)));
        Assert.AreEqual(before, document.DocumentElement!.ToXmlString());
        Assert.ThrowsExactly<ArgumentException>(() => XmlSigner.Sign(document.DocumentElement!, [new XmlSignatureReference("") { Enveloped = true, InclusiveNamespacePrefixes = ["x"], CanonicalizationMethod = XmlCanonicalizationMethod.Canonical10 }], XmlSignatureKey.FromRsa(s_rsa)));
    }

    [TestMethod]
    public void DocumentsWithoutWhatTheSignatureNeedsAreInvalidOrRefused()
    {
        string xml = SignWithDotNet(Order, s => Configure("with comments", s));
        using StxDocument withoutComments = StxDocument.Parse(xml, new XmlDocumentOptions { PreserveWhitespace = true, CommentHandling = XmlCommentHandling.Skip });
        Assert.IsTrue(XmlSignatureVerifier.TryFindSignature(withoutComments, out XmlElement signature));
        XmlSignatureVerificationResult result = XmlSignatureVerifier.Verify(signature, XmlSignatureKey.FromRsa(s_rsa));
        Assert.IsFalse(result.IsValid, "SignedInfo with comments, document without: invalid, not an exception");

        using StxDocument withoutWhitespace = StxDocument.Parse(xml);
        Assert.IsTrue(XmlSignatureVerifier.TryFindSignature(withoutWhitespace, out XmlElement other));
        Assert.ThrowsExactly<ArgumentException>(() => XmlSignatureVerifier.Verify(other, XmlSignatureKey.FromRsa(s_rsa)));
    }

    [TestMethod]
    public void KeyInfoContentCanBeReused()
    {
        var keyName = new XmlElementNode("ds:KeyName", "partner");
        keyName.SetAttribute("xmlns:ds", XmlSignatureAlgorithms.Namespace);
        var options = new XmlSignatureOptions { KeyInfo = keyName };
        foreach (int _ in new[] { 1, 2 })
        {
            XmlDocumentNode document = ParseMutable(Order);
            XmlSigner.SignDocument(document, XmlSignatureKey.FromRsa(s_rsa), options);
            Assert.Contains("<ds:KeyName", document.DocumentElement!.ToXmlString());
        }
    }

    [TestMethod]
    public void TheSignatureCanBeInsideASignedElement()
    {
        XmlDocumentNode document = ParseMutable(Order);
        XmlElementNode item = document.DocumentElement!.Elements().First();
        XmlSigner.Sign(item, [XmlSignatureReference.Element("i1", enveloped: true)], XmlSignatureKey.FromRsa(s_rsa));
        string xml = document.DocumentElement!.ToXmlString();
        Assert.IsTrue(DotNetAccepts(xml, s_rsa), xml);
        XmlSignatureVerificationResult result = WeVerify(xml, XmlSignatureKey.FromRsa(s_rsa));
        Assert.IsTrue(result.IsValid, result.Error);
    }
}
