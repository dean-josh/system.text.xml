using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using XmlNext.Text.Xml.Nodes;
using XmlNext.Text.Xml.Security;

namespace XmlNext.Text.Xml.Soap.Security;

/// <summary>How a WS-Security signature refers to the signing certificate.</summary>
public enum WsTokenReference
{
    /// <summary>The certificate is in the message (<c>wsse:BinarySecurityToken</c>), referred to by its wsu:Id.</summary>
    BinarySecurityToken,

    /// <summary>The issuer and serial number (<c>ds:X509IssuerSerial</c>) of a certificate the receiver has.</summary>
    IssuerSerial,

    /// <summary>The SHA-1 thumbprint (<c>wsse:KeyIdentifier</c>, ThumbprintSHA1) of a certificate the receiver has.</summary>
    Thumbprint,

    /// <summary>The Subject Key Identifier (<c>wsse:KeyIdentifier</c>, X509SubjectKeyIdentifier) of a certificate the receiver has.</summary>
    SubjectKeyIdentifier,
}

/// <summary>How an envelope is signed (<see cref="WsSecuritySignature.Sign(ReadOnlySpan{byte}, WsSignatureOptions)"/>).</summary>
public sealed class WsSignatureOptions
{
    /// <summary>Creates options for a certificate with its private key (RSA or ECDSA).</summary>
    public WsSignatureOptions(X509Certificate2 certificate)
    {
        Certificate = certificate ?? throw new ArgumentNullException(nameof(certificate));
        if (!certificate.HasPrivateKey)
        {
            throw new ArgumentException("Signing needs the certificate's private key.", nameof(certificate));
        }
    }

    /// <summary>Gets the signing certificate.</summary>
    public X509Certificate2 Certificate { get; }

    /// <summary>Gets or sets how the signature refers to the certificate (default: a BinarySecurityToken in the message).</summary>
    public WsTokenReference TokenReference { get; set; } = WsTokenReference.BinarySecurityToken;

    /// <summary>Gets or sets whether the wsu:Timestamp is signed (added when the Security header has none; default true).</summary>
    public bool SignTimestamp { get; set; } = true;

    /// <summary>Gets or sets the lifetime of a timestamp the signer adds (default 5 minutes).</summary>
    public TimeSpan TimestampLifetime { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Gets or sets whether every header block (other than the Security headers) is signed (default true, as WCF signs its
    /// headers): message contract headers and WS-Addressing headers then cannot be changed on the way.
    /// </summary>
    public bool SignAllHeaders { get; set; } = true;

    /// <summary>Gets the header blocks signed besides the timestamp (by local name and namespace) when <see cref="SignAllHeaders"/> is false, when the envelope has them.</summary>
    public IList<(string LocalName, string Namespace)> SignedHeaders { get; } = new List<(string LocalName, string Namespace)>();

    /// <summary>Gets or sets the signature algorithm (default: rsa-sha256 or ecdsa-sha256, by the key).</summary>
    public string? SignatureAlgorithm { get; set; }

    /// <summary>Gets or sets the digest algorithm (default: SHA-256).</summary>
    public string DigestAlgorithm { get; set; } = XmlSignatureAlgorithms.Sha256;

    /// <summary>Gets or sets the clock (UTC) used for the timestamp; default <see cref="DateTime.UtcNow"/>.</summary>
    public Func<DateTime>? UtcNow { get; set; }
}

/// <summary>How a signed envelope is checked (<see cref="WsSecuritySignature.Verify(ReadOnlyMemory{byte}, WsSignatureVerificationOptions)"/>).</summary>
public sealed class WsSignatureVerificationOptions
{
    /// <summary>
    /// Gets the certificates the receiver trusts: a token reference (issuer and serial, thumbprint, SKI) must name one of
    /// them, and a certificate in the message is accepted when it is one of them (or <see cref="ValidateCertificate"/> accepts it).
    /// </summary>
    public IList<X509Certificate2> TrustedCertificates { get; } = new List<X509Certificate2>();

    /// <summary>
    /// Gets or sets the check of a certificate sent in the message (a BinarySecurityToken) that is not one of
    /// <see cref="TrustedCertificates"/>: chain, issuer, usage. Without it, only trusted certificates are accepted.
    /// </summary>
    public Func<X509Certificate2, bool>? ValidateCertificate { get; set; }

    /// <summary>Gets or sets whether the Body must be signed (default true).</summary>
    public bool RequireSignedBody { get; set; } = true;

    /// <summary>Gets or sets whether a wsu:Timestamp must be present and signed (default true).</summary>
    public bool RequireSignedTimestamp { get; set; } = true;

    /// <summary>
    /// Gets or sets whether every header block present (other than the Security headers) must be signed (default true): a
    /// header the application reads, such as a message contract header or WS-Addressing's, is then never unsigned. Set it
    /// to false for partners that sign only the Body and Timestamp, and list the headers that must be signed in
    /// <see cref="RequiredSignedHeaders"/>.
    /// </summary>
    public bool RequireSignedHeaders { get; set; } = true;

    /// <summary>Gets the header blocks that must be present and signed (by local name and namespace).</summary>
    public IList<(string LocalName, string Namespace)> RequiredSignedHeaders { get; } = new List<(string LocalName, string Namespace)>();

    /// <summary>Gets or sets whether SHA-1 algorithms are accepted (default false; WCF's Basic256 suite uses them).</summary>
    public bool AllowSha1 { get; set; }

    /// <summary>Gets or sets the clock skew allowed for the timestamp (default 5 minutes).</summary>
    public TimeSpan ClockSkew { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Gets or sets the clock (UTC); default <see cref="DateTime.UtcNow"/>.</summary>
    public Func<DateTime>? UtcNow { get; set; }
}

/// <summary>The outcome of checking a signed envelope.</summary>
public sealed class WsSignatureVerificationResult
{
    internal WsSignatureVerificationResult(string? error, X509Certificate2? certificate, IReadOnlyList<string> signedParts)
    {
        Error = error;
        Certificate = certificate;
        SignedParts = signedParts;
    }

    /// <summary>Gets whether the envelope is signed by a trusted certificate, and every required part is signed (itself or as part of a signed ancestor).</summary>
    public bool IsValid => Error is null;

    /// <summary>Gets why the envelope is not valid, or null.</summary>
    public string? Error { get; }

    /// <summary>
    /// Gets the certificate that signed the envelope (when it was identified): one of the trusted certificates, or one
    /// loaded from the message (the caller may dispose it).
    /// </summary>
    public X509Certificate2? Certificate { get; }

    /// <summary>Gets the signed elements, as <c>{namespace}localName</c>.</summary>
    public IReadOnlyList<string> SignedParts { get; }
}

/// <summary>
/// WS-Security X.509 signatures (SOAP Message Security 1.0/1.1, X.509 Token Profile) of SOAP envelopes: the Body and the
/// Timestamp (and chosen headers) are signed with Exclusive C14N, from a certificate referred to by a BinarySecurityToken,
/// its issuer and serial number, its thumbprint or its Subject Key Identifier.
/// </summary>
public static class WsSecuritySignature
{
    /// <summary>The ValueType of an X.509 v3 certificate token.</summary>
    public const string X509v3 = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-x509-token-profile-1.0#X509v3";

    /// <summary>The ValueType of a Subject Key Identifier key identifier.</summary>
    public const string X509SubjectKeyIdentifier = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-x509-token-profile-1.0#X509SubjectKeyIdentifier";

    /// <summary>The ValueType of a SHA-1 thumbprint key identifier (SOAP Message Security 1.1).</summary>
    public const string ThumbprintSha1 = "http://docs.oasis-open.org/wss/oasis-wss-soap-message-security-1.1#ThumbprintSHA1";

    private static XmlDocumentOptions ParseOptions => new() { PreserveWhitespace = true, ReadProcessingInstructions = true };

    /// <summary>Signs an envelope; returns the signed envelope (UTF-8).</summary>
    /// <exception cref="ArgumentException">The XML is not a SOAP envelope, or a required part is missing.</exception>
    public static byte[] Sign(ReadOnlySpan<byte> envelope, WsSignatureOptions options) =>
        Encoding.UTF8.GetBytes(SignDocument(XmlDocumentNode.Parse(envelope, ParseOptions), options));

    /// <summary>Signs an envelope; returns the signed envelope.</summary>
    public static string Sign(string envelope, WsSignatureOptions options) =>
        SignDocument(XmlDocumentNode.Parse(envelope ?? throw new ArgumentNullException(nameof(envelope)), ParseOptions), options);

    private static string SignDocument(XmlDocumentNode document, WsSignatureOptions options)
    {
        if (options is null)
        {
            throw new ArgumentNullException(nameof(options));
        }

        XmlElementNode root = document.DocumentElement ?? throw new ArgumentException("The XML has no document element.");
        string soap = root.GetNamespaceUri();
        if (root.LocalName != "Envelope" || (soap != SoapNamespaces.Soap11Envelope && soap != SoapNamespaces.Soap12Envelope))
        {
            throw new ArgumentException("The XML is not a SOAP envelope.");
        }

        XmlElementNode body = Child(root, "Body", soap) ?? throw new ArgumentException("The envelope has no Body.");
        string soapPrefix = root.Prefix.Length == 0 ? string.Empty : root.Prefix + ":";
        XmlElementNode? header = Child(root, "Header", soap);
        if (header is null)
        {
            header = new XmlElementNode(soapPrefix + "Header");
            root.ChildNodes.Insert(root.ChildNodes.IndexOf(body), header);
        }

        XmlElementNode? security = Child(header, "Security", WsSecurityNamespaces.Wsse);
        if (security is null)
        {
            security = Element(header, "wsse:Security", "wsse", WsSecurityNamespaces.Wsse);
            string mustUnderstand = root.Prefix.Length == 0 ? "soapenv:mustUnderstand" : soapPrefix + "mustUnderstand";
            if (root.Prefix.Length == 0)
            {
                security.SetAttribute("xmlns:soapenv", soap);
            }

            security.SetAttribute(mustUnderstand, "1");
            header.ChildNodes.Insert(0, security);
        }

        var references = new List<XmlSignatureReference>();
        int tokenIndex = 0;
        if (options.SignTimestamp)
        {
            XmlElementNode? timestamp = Child(security, "Timestamp", WsSecurityNamespaces.Wsu);
            if (timestamp is null)
            {
                DateTime now = (options.UtcNow ?? (() => DateTime.UtcNow))();
                timestamp = Element(security, "wsu:Timestamp", "wsu", WsSecurityNamespaces.Wsu);
                timestamp.AddElement("wsu:Created", Format(now));
                timestamp.AddElement("wsu:Expires", Format(now + options.TimestampLifetime));
                security.ChildNodes.Insert(0, timestamp);
            }

            tokenIndex = security.ChildNodes.IndexOf(timestamp) + 1;
            references.Add(new XmlSignatureReference("#" + EnsureId(timestamp, "TS")) { DigestAlgorithm = options.DigestAlgorithm });
        }

        references.Add(new XmlSignatureReference("#" + EnsureId(body, "Body")) { DigestAlgorithm = options.DigestAlgorithm });
        if (options.SignAllHeaders)
        {
            foreach (XmlNode node in header.ChildNodes)
            {
                if (node is XmlElementNode block && !(block.LocalName == "Security" && block.GetNamespaceUri() == WsSecurityNamespaces.Wsse))
                {
                    references.Add(new XmlSignatureReference("#" + EnsureId(block, "H")) { DigestAlgorithm = options.DigestAlgorithm });
                }
            }
        }
        else
        {
            foreach ((string localName, string ns) in options.SignedHeaders)
            {
                if (Child(header, localName, ns) is { } signedHeader)
                {
                    references.Add(new XmlSignatureReference("#" + EnsureId(signedHeader, localName)) { DigestAlgorithm = options.DigestAlgorithm });
                }
            }
        }

        X509Certificate2 certificate = options.Certificate;
        var tokenReference = new XmlElementNode("wsse:SecurityTokenReference");
        tokenReference.SetAttribute("xmlns:wsse", WsSecurityNamespaces.Wsse);
        switch (options.TokenReference)
        {
            case WsTokenReference.BinarySecurityToken:
                XmlElementNode token = Element(security, "wsse:BinarySecurityToken", "wsse", WsSecurityNamespaces.Wsse);
                token.SetAttribute("ValueType", X509v3);
                token.SetAttribute("EncodingType", WsSecurityNamespaces.Base64Binary);
                token.Add(new XmlTextNode(Convert.ToBase64String(certificate.RawData)));
                security.ChildNodes.Insert(tokenIndex, token);
                XmlElementNode reference = tokenReference.AddElement("wsse:Reference");
                reference.SetAttribute("URI", "#" + EnsureId(token, "X509"));
                reference.SetAttribute("ValueType", X509v3);
                break;
            case WsTokenReference.IssuerSerial:
                XmlElementNode data = tokenReference.AddElement("ds:X509Data");
                data.SetAttribute("xmlns:ds", XmlSignatureAlgorithms.Namespace);
                XmlElementNode issuerSerial = data.AddElement("ds:X509IssuerSerial");
                issuerSerial.AddElement("ds:X509IssuerName", certificate.Issuer);
                issuerSerial.AddElement("ds:X509SerialNumber", SerialNumber(certificate).ToString(CultureInfo.InvariantCulture));
                break;
            case WsTokenReference.Thumbprint:
                KeyIdentifier(tokenReference, ThumbprintSha1, certificate.GetCertHash());
                break;
            case WsTokenReference.SubjectKeyIdentifier:
                KeyIdentifier(tokenReference, X509SubjectKeyIdentifier, SubjectKeyIdentifierOf(certificate)
                    ?? throw new ArgumentException("The certificate has no Subject Key Identifier extension.", nameof(options)));
                break;
        }

        XmlSignatureKey key = XmlSignatureKey.FromCertificate(certificate, options.SignatureAlgorithm);
        XmlSigner.Sign(security, references, key, new XmlSignatureOptions { KeyInfo = tokenReference, IncludeCertificate = false });
        return root.ToXmlString();
    }

    /// <summary>Checks a signed envelope (UTF-8).</summary>
    public static WsSignatureVerificationResult Verify(ReadOnlyMemory<byte> envelope, WsSignatureVerificationOptions options)
    {
        if (options is null)
        {
            throw new ArgumentNullException(nameof(options));
        }

        try
        {
            using XmlDocument document = XmlDocument.Parse(envelope, ParseOptions);
            return VerifyDocument(document, options);
        }
        catch (XmlException ex)
        {
            return Fail("The envelope is not well-formed XML: " + ex.Message);
        }
    }

    /// <summary>Checks a signed envelope.</summary>
    public static WsSignatureVerificationResult Verify(string envelope, WsSignatureVerificationOptions options) =>
        Verify(Encoding.UTF8.GetBytes(envelope ?? throw new ArgumentNullException(nameof(envelope))), options);

    private static WsSignatureVerificationResult Fail(string error, X509Certificate2? certificate = null) => new(error, certificate, []);

    private static WsSignatureVerificationResult VerifyDocument(XmlDocument document, WsSignatureVerificationOptions options)
    {
        XmlElement root = document.RootElement;
        string soap = root.NamespaceUri;
        if (root.LocalName != "Envelope" || (soap != SoapNamespaces.Soap11Envelope && soap != SoapNamespaces.Soap12Envelope))
        {
            return Fail("The XML is not a SOAP envelope.");
        }

        // One of each part the application reads, so that what is checked is what is read.
        if (Count(root, "Header", soap) > 1 || Count(root, "Body", soap) != 1)
        {
            return Fail("The envelope must have one Body and at most one Header.");
        }

        if (Child(root, "Header", soap) is not { } header)
        {
            return Fail("The envelope has no WS-Security header.");
        }

        if (Security(header, soap, out string? securityError) is not { } security)
        {
            return Fail(securityError ?? "The envelope has no WS-Security header.");
        }

        if (Count(security, "Signature", XmlSignatureAlgorithms.Namespace) > 1 || Count(security, "Timestamp", WsSecurityNamespaces.Wsu) > 1)
        {
            return Fail("The WS-Security header has more than one Signature or Timestamp.");
        }

        if (Child(security, "Signature", XmlSignatureAlgorithms.Namespace) is not { } signature)
        {
            return Fail("The WS-Security header has no signature.");
        }

        if (ResolveCertificate(security, signature, options, out string? error) is not { } certificate)
        {
            return Fail(error!);
        }

        XmlSignatureVerificationResult result;
        try
        {
            result = XmlSignatureVerifier.Verify(signature, XmlSignatureKey.FromCertificate(certificate), new XmlSignatureVerificationOptions { AllowSha1 = options.AllowSha1 });
        }
        catch (Exception ex) when (ex is ArgumentException or CryptographicException or NotSupportedException)
        {
            // A key type the signatures do not support (DSA), or what the message chose: invalid, not an exception.
            return Fail("The signature cannot be checked: " + ex.Message, certificate);
        }

        if (!result.IsValid)
        {
            return Fail(result.Error!, certificate);
        }

        // By identity: the element itself, or an ancestor (a whole-envelope signature, URI=""), is a signed element.
        bool IsSigned(XmlElement element)
        {
            for (XmlElement current = element; ; )
            {
                foreach (XmlElement signed in result.SignedElements)
                {
                    if (signed.Index == current.Index)
                    {
                        return true;
                    }
                }

                if (!current.TryGetParent(out current))
                {
                    return false;
                }
            }
        }

        // The parts the application reads must be the signed ones: the Body of this envelope, the timestamp of this header.
        if (options.RequireSignedBody && (Child(root, "Body", soap) is not { } body || !IsSigned(body)))
        {
            return Fail("The Body is not signed.", certificate);
        }

        XmlElement? timestamp = Child(security, "Timestamp", WsSecurityNamespaces.Wsu);
        if (options.RequireSignedTimestamp && (timestamp is not { } signedTimestamp || !IsSigned(signedTimestamp)))
        {
            return Fail("The Timestamp is missing or not signed.", certificate);
        }

        if (timestamp is { } present && CheckTimestamp(present, options) is { } timestampError)
        {
            return Fail(timestampError, certificate);
        }

        if (options.RequireSignedHeaders)
        {
            foreach (XmlElement block in header.EnumerateElements())
            {
                if (!(block.LocalName == "Security" && block.NamespaceUri == WsSecurityNamespaces.Wsse) && !IsSigned(block))
                {
                    return Fail($"The header {{{block.NamespaceUri}}}{block.LocalName} is not signed.", certificate);
                }
            }
        }

        foreach ((string localName, string ns) in options.RequiredSignedHeaders)
        {
            if (Count(header, localName, ns) != 1 || Child(header, localName, ns) is not { } required || !IsSigned(required))
            {
                return Fail($"The header {{{ns}}}{localName} is missing or not signed.", certificate);
            }
        }

        var parts = new List<string>();
        foreach (XmlElement signed in result.SignedElements)
        {
            parts.Add("{" + signed.NamespaceUri + "}" + signed.LocalName);
        }

        return new WsSignatureVerificationResult(null, certificate, parts);
    }

    /// <summary>The trusted certificate the signature's SecurityTokenReference (or KeyInfo) names.</summary>
    private static X509Certificate2? ResolveCertificate(XmlElement security, XmlElement signature, WsSignatureVerificationOptions options, out string? error)
    {
        error = null;
        XmlElement? keyInfo = Child(signature, "KeyInfo", XmlSignatureAlgorithms.Namespace);
        XmlElement? tokenReference = keyInfo is { } info ? Child(info, "SecurityTokenReference", WsSecurityNamespaces.Wsse) : null;
        if (tokenReference is { } str)
        {
            if (Child(str, "Reference", WsSecurityNamespaces.Wsse) is { } reference)
            {
                string uri = reference.GetAttribute("URI") ?? string.Empty;
                if (uri.Length < 2 || uri[0] != '#')
                {
                    error = $"The token reference '{uri}' is not to a token in the message.";
                    return null;
                }

                XmlElement? found = null;
                foreach (XmlElement token in security.EnumerateElements())
                {
                    if (token.LocalName == "BinarySecurityToken" && token.NamespaceUri == WsSecurityNamespaces.Wsse && WsuId(token) == uri.Substring(1))
                    {
                        if (found is not null)
                        {
                            error = $"More than one token has the Id '{uri.Substring(1)}'.";
                            return null;
                        }

                        found = token;
                    }
                }

                if (found is not { } binary || (binary.GetAttribute("ValueType") is { } valueType && valueType != X509v3) ||
                    !binary.TryGetBytesFromBase64(out byte[]? raw) || Load(raw) is not { } sent)
                {
                    error = $"The token '{uri}' is not an X.509 BinarySecurityToken of the Security header.";
                    return null;
                }

                X509Certificate2? accepted = Trust(sent, options, out error);
                if (!ReferenceEquals(accepted, sent))
                {
                    sent.Dispose();
                }

                return accepted;
            }

            if (Child(str, "X509Data", XmlSignatureAlgorithms.Namespace) is { } data && Child(data, "X509IssuerSerial", XmlSignatureAlgorithms.Namespace) is { } issuerSerial)
            {
                string issuer = Child(issuerSerial, "X509IssuerName", XmlSignatureAlgorithms.Namespace)?.GetString() ?? string.Empty;
                string serial = Child(issuerSerial, "X509SerialNumber", XmlSignatureAlgorithms.Namespace)?.GetString().Trim() ?? string.Empty;
                if (!BigInteger.TryParse(serial, NumberStyles.Integer, CultureInfo.InvariantCulture, out BigInteger number))
                {
                    error = "The X509SerialNumber is not a number.";
                    return null;
                }

                foreach (X509Certificate2 trusted in options.TrustedCertificates)
                {
                    if (SerialNumber(trusted) == number && SameName(trusted.IssuerName, issuer))
                    {
                        return trusted;
                    }
                }

                error = "No trusted certificate has the issuer and serial number of the token reference.";
                return null;
            }

            if (Child(str, "KeyIdentifier", WsSecurityNamespaces.Wsse) is { } identifier)
            {
                string valueType = identifier.GetAttribute("ValueType") ?? string.Empty;
                if (!identifier.TryGetBytesFromBase64(out byte[]? value) || (valueType != ThumbprintSha1 && valueType != X509SubjectKeyIdentifier))
                {
                    error = $"The key identifier type '{valueType}' is not supported.";
                    return null;
                }

                foreach (X509Certificate2 trusted in options.TrustedCertificates)
                {
                    byte[]? own = valueType == ThumbprintSha1 ? trusted.GetCertHash() : SubjectKeyIdentifierOf(trusted);
                    if (own is not null && XmlBytes.Equal(own, value))
                    {
                        return trusted;
                    }
                }

                error = "No trusted certificate has the key identifier of the token reference.";
                return null;
            }

            error = "The SecurityTokenReference is not supported (a Reference, X509IssuerSerial or KeyIdentifier).";
            return null;
        }

        // A certificate in KeyInfo itself (ds:X509Data), as some stacks send it.
        if (XmlSignatureVerifier.GetCertificates(signature) is { Count: > 0 } certificates)
        {
            X509Certificate2? accepted = Trust(certificates[0], options, out error);
            foreach (X509Certificate2 loaded in certificates)
            {
                if (!ReferenceEquals(loaded, accepted))
                {
                    loaded.Dispose();
                }
            }

            return accepted;
        }

        error = "The signature does not say which certificate signed it.";
        return null;
    }

    private static X509Certificate2? Trust(X509Certificate2 certificate, WsSignatureVerificationOptions options, out string? error)
    {
        error = null;
        foreach (X509Certificate2 trusted in options.TrustedCertificates)
        {
            if (XmlBytes.Equal(trusted.RawData, certificate.RawData))
            {
                return trusted;
            }
        }

        if (options.ValidateCertificate is { } validate && validate(certificate))
        {
            return certificate;
        }

        error = $"The certificate '{certificate.Subject}' is not trusted.";
        return null;
    }

    private static string? CheckTimestamp(XmlElement timestamp, WsSignatureVerificationOptions options)
    {
        DateTime now = Utc((options.UtcNow ?? (() => DateTime.UtcNow))());
        if (Child(timestamp, "Created", WsSecurityNamespaces.Wsu) is { } created)
        {
            if (Parse(created.GetString()) is not { } createdAt)
            {
                return "The Timestamp's Created is not a date.";
            }

            if (createdAt > now + options.ClockSkew)
            {
                return "The Timestamp was created in the future.";
            }
        }

        if (Child(timestamp, "Expires", WsSecurityNamespaces.Wsu) is { } expires)
        {
            if (Parse(expires.GetString()) is not { } expiresAt)
            {
                return "The Timestamp's Expires is not a date.";
            }

            if (expiresAt + options.ClockSkew < now)
            {
                return "The Timestamp has expired.";
            }
        }

        return null;
    }

    /// <summary>An xsd:dateTime (fraction and zone optional; no zone is UTC), as UTC.</summary>
    private static DateTime? Parse(string text) =>
        DateTime.TryParseExact(text.Trim(), "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK", CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime value) ? value : null;

    private static DateTime Utc(DateTime value) => value.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(value, DateTimeKind.Utc) : value.ToUniversalTime();

    private static string Format(DateTime utc) => Utc(utc).ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    private static X509Certificate2? Load(byte[] raw)
    {
        try
        {
#if NET9_0_OR_GREATER
            return X509CertificateLoader.LoadCertificate(raw);
#else
            return X509Certificate2.GetCertContentType(raw) == X509ContentType.Cert ? new X509Certificate2(raw) : null;
#endif
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    private static BigInteger SerialNumber(X509Certificate2 certificate) =>
        BigInteger.Parse("0" + certificate.SerialNumber, NumberStyles.HexNumber, CultureInfo.InvariantCulture);

    private static bool SameName(X500DistinguishedName name, string text)
    {
        if (string.Equals(name.Name, text, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        try
        {
            return string.Equals(name.Name, new X500DistinguishedName(text).Name, StringComparison.OrdinalIgnoreCase);
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    private static byte[]? SubjectKeyIdentifierOf(X509Certificate2 certificate)
    {
        foreach (X509Extension extension in certificate.Extensions)
        {
            if (extension is X509SubjectKeyIdentifierExtension ski && ski.SubjectKeyIdentifier is { } hex)
            {
                var bytes = new byte[hex.Length / 2];
                for (int i = 0; i < bytes.Length; i++)
                {
                    bytes[i] = byte.Parse(hex.Substring(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                }

                return bytes;
            }
        }

        return null;
    }

    private static void KeyIdentifier(XmlElementNode tokenReference, string valueType, byte[] value)
    {
        XmlElementNode identifier = tokenReference.AddElement("wsse:KeyIdentifier", Convert.ToBase64String(value));
        identifier.SetAttribute("ValueType", valueType);
        identifier.SetAttribute("EncodingType", WsSecurityNamespaces.Base64Binary);
    }

    /// <summary>A new element whose prefix is declared on it unless its future parent already binds it to the namespace.</summary>
    private static XmlElementNode Element(XmlElementNode parent, string name, string prefix, string ns)
    {
        var element = new XmlElementNode(name);
        if (parent.LookupNamespace(prefix) != ns)
        {
            element.SetAttribute("xmlns:" + prefix, ns);
        }

        return element;
    }

    /// <summary>The element's wsu:Id, added (with a new value) when it has none.</summary>
    private static string EnsureId(XmlElementNode element, string kind)
    {
        foreach (KeyValuePair<string, string> attribute in element.Attributes)
        {
            int colon = attribute.Key.IndexOf(':');
            if (colon > 0 && attribute.Key.Substring(colon + 1) == "Id" && element.LookupNamespace(attribute.Key.Substring(0, colon)) == WsSecurityNamespaces.Wsu)
            {
                return attribute.Value;
            }
        }

        // wsu, unless the element (or its content) already uses that prefix for another namespace.
        string prefix = "wsu";
        for (int i = 1; element.LookupNamespace(prefix) is { } bound && bound != WsSecurityNamespaces.Wsu; i++)
        {
            prefix = "wsu" + i.ToString(CultureInfo.InvariantCulture);
        }

        if (element.LookupNamespace(prefix) is null)
        {
            element.SetAttribute("xmlns:" + prefix, WsSecurityNamespaces.Wsu);
        }

        string id = kind + "-" + Guid.NewGuid().ToString("N");
        element.SetAttribute(prefix + ":Id", id);
        return id;
    }

    private static string? WsuId(XmlElement element) =>
        element.TryGetAttribute("Id", WsSecurityNamespaces.Wsu, out string? value) ? value : null;

    /// <summary>The Security header for this receiver: the one without an actor/role (at most one), else the only one.</summary>
    private static XmlElement? Security(XmlElement header, string soap, out string? error)
    {
        error = null;
        XmlElement? untargeted = null;
        XmlElement? targeted = null;
        int targetedCount = 0;
        foreach (XmlElement element in header.EnumerateElements())
        {
            if (element.LocalName != "Security" || element.NamespaceUri != WsSecurityNamespaces.Wsse)
            {
                continue;
            }

            if (element.TryGetAttribute(soap == SoapNamespaces.Soap11Envelope ? "actor" : "role", soap, out _))
            {
                targeted ??= element;
                targetedCount++;
            }
            else if (untargeted is not null)
            {
                error = "The envelope has more than one WS-Security header without an actor or role.";
                return null;
            }
            else
            {
                untargeted = element;
            }
        }

        if (untargeted is null && targetedCount > 1)
        {
            error = "The envelope has several WS-Security headers for other actors or roles, and none for this receiver.";
            return null;
        }

        return untargeted ?? targeted;
    }

    private static int Count(XmlElement parent, string localName, string ns)
    {
        int count = 0;
        foreach (XmlElement element in parent.EnumerateElements())
        {
            if (element.LocalName == localName && element.NamespaceUri == ns)
            {
                count++;
            }
        }

        return count;
    }

    private static XmlElementNode? Child(XmlElementNode parent, string localName, string ns)
    {
        foreach (XmlNode node in parent.ChildNodes)
        {
            if (node is XmlElementNode element && element.LocalName == localName && element.GetNamespaceUri() == ns)
            {
                return element;
            }
        }

        return null;
    }

    private static XmlElement? Child(XmlElement parent, string localName, string ns)
    {
        foreach (XmlElement element in parent.EnumerateElements())
        {
            if (element.LocalName == localName && element.NamespaceUri == ns)
            {
                return element;
            }
        }

        return null;
    }

    private static class XmlBytes
    {
        public static bool Equal(byte[] left, byte[] right)
        {
            if (left.Length != right.Length)
            {
                return false;
            }

            for (int i = 0; i < left.Length; i++)
            {
                if (left[i] != right[i])
                {
                    return false;
                }
            }

            return true;
        }
    }
}
