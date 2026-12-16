using System.Collections.Generic;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace XmlNext.Text.Xml.Security;

/// <summary>The outcome of checking an XML signature.</summary>
public sealed class XmlSignatureVerificationResult
{
    internal XmlSignatureVerificationResult(string? error, IReadOnlyList<XmlElement> signedElements, IReadOnlyList<string> references, string? signatureAlgorithm)
    {
        Error = error;
        SignedElements = signedElements;
        References = references;
        SignatureAlgorithm = signatureAlgorithm;
    }

    /// <summary>Gets whether the signature is valid: SignedInfo is signed by the key, and every reference's digest matches.</summary>
    public bool IsValid => Error is null;

    /// <summary>Gets why the signature is not valid, or null.</summary>
    public string? Error { get; }

    /// <summary>
    /// Gets the elements the signature covers (the document element for <c>URI=""</c>), in reference order. Check that
    /// the elements the application uses are among them: a valid signature over other elements says nothing about them
    /// (signature wrapping).
    /// </summary>
    public IReadOnlyList<XmlElement> SignedElements { get; }

    /// <summary>Gets the references' URIs.</summary>
    public IReadOnlyList<string> References { get; }

    /// <summary>Gets the signature algorithm, or null when SignedInfo could not be read.</summary>
    public string? SignatureAlgorithm { get; }
}

/// <summary>
/// Checks XML signatures (<c>ds:Signature</c>) in XmlNext.Text.Xml documents: same-document references (<c>URI=""</c>,
/// <c>URI="#id"</c>), the enveloped-signature and canonicalization transforms, RSA, ECDSA and HMAC.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>The key is the caller's: a certificate in the signature's KeyInfo (<see cref="GetCertificates"/>) is not trusted
/// by itself; validate it (chain, issuer, usage) before passing its key.</item>
/// <item>Other transforms (XPath, XSLT, base64...), external references and duplicate Ids make the signature invalid, as do
/// SHA-1 algorithms unless <see cref="XmlSignatureVerificationOptions.AllowSha1"/> is set.</item>
/// <item>The document must have been parsed with <see cref="XmlDocumentOptions.PreserveWhitespace"/>.</item>
/// </list>
/// </remarks>
public static class XmlSignatureVerifier
{
    private const string ExclusiveNamespace = "http://www.w3.org/2001/10/xml-exc-c14n#";

    /// <summary>The first <c>ds:Signature</c> element of the document (in document order), if any.</summary>
    public static bool TryFindSignature(XmlDocument document, out XmlElement signature)
    {
        if (document is null)
        {
            throw new ArgumentNullException(nameof(document));
        }

        XmlElement root = document.RootElement;
        if (IsDs(root, "Signature"))
        {
            signature = root;
            return true;
        }

        foreach (XmlElement element in root.EnumerateDescendants())
        {
            if (IsDs(element, "Signature"))
            {
                signature = element;
                return true;
            }
        }

        signature = default;
        return false;
    }

    /// <summary>The certificates in the signature's <c>KeyInfo/X509Data</c> (not trusted: validate before use).</summary>
    public static IReadOnlyList<X509Certificate2> GetCertificates(XmlElement signature)
    {
        var certificates = new List<X509Certificate2>();
        foreach (XmlElement keyInfo in Children(signature, "KeyInfo"))
        {
            foreach (XmlElement data in Children(keyInfo, "X509Data"))
            {
                foreach (XmlElement certificate in Children(data, "X509Certificate"))
                {
                    // Bytes a peer sent: only X.509 certificates are loaded (never PFX or PKCS#7), and malformed ones are skipped.
                    if (certificate.TryGetBytesFromBase64(out byte[]? raw))
                    {
                        try
                        {
#if NET9_0_OR_GREATER
                            certificates.Add(X509CertificateLoader.LoadCertificate(raw));
#else
                            if (X509Certificate2.GetCertContentType(raw) == X509ContentType.Cert)
                            {
                                certificates.Add(new X509Certificate2(raw));
                            }
#endif
                        }
                        catch (CryptographicException)
                        {
                        }
                    }
                }
            }
        }

        return certificates;
    }

    /// <summary>Checks a signature with a key the caller trusts.</summary>
    /// <exception cref="ArgumentException">The element is not a ds:Signature, or its document was parsed without its whitespace.</exception>
    public static XmlSignatureVerificationResult Verify(XmlElement signature, XmlSignatureKey key, XmlSignatureVerificationOptions? options = null)
    {
        if (key is null)
        {
            throw new ArgumentNullException(nameof(key));
        }

        if (signature.NodeKind != XmlNodeKind.Element || !IsDs(signature, "Signature"))
        {
            throw new ArgumentException("The element is not a ds:Signature element.", nameof(signature));
        }

        if (!signature.Document.PreservesWhitespace || !signature.Document.KeepsProcessingInstructions)
        {
            throw new ArgumentException("The document was parsed without its whitespace or processing instructions: signatures need XmlDocumentOptions.PreserveWhitespace = true.", nameof(signature));
        }

        try
        {
            return VerifyCore(signature, key, options ?? new XmlSignatureVerificationOptions());
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            // What the canonicalizer refuses (an undeclared prefix, a PrefixList on an inclusive method...) is an invalid
            // signature, not the caller's error.
            return new XmlSignatureVerificationResult(ex.Message, [], [], null);
        }
    }

    private static XmlSignatureVerificationResult VerifyCore(XmlElement signature, XmlSignatureKey key, XmlSignatureVerificationOptions options)
    {

        var signedElements = new List<XmlElement>();
        var references = new List<string>();
        string? algorithm = null;
        XmlSignatureVerificationResult Fail(string error) => new(error, [], references, algorithm);

        // SignedInfo, SignatureValue, KeyInfo?, Object*: SignedInfo first.
        List<XmlElement> parts = ElementChildren(signature);
        if (parts.Count < 2 || !IsDs(parts[0], "SignedInfo") || !IsDs(parts[1], "SignatureValue"))
        {
            return Fail("The Signature element does not start with SignedInfo and SignatureValue.");
        }

        XmlElement signedInfo = parts[0];
        List<XmlElement> info = ElementChildren(signedInfo);
        if (info.Count < 3 || !IsDs(info[0], "CanonicalizationMethod") || !IsDs(info[1], "SignatureMethod"))
        {
            return Fail("SignedInfo does not have CanonicalizationMethod, SignatureMethod and a Reference.");
        }

        if (!XmlCanonicalizer.TryGetMethod(info[0].GetAttribute("Algorithm") ?? string.Empty, out XmlCanonicalizationMethod canonicalization))
        {
            return Fail($"The canonicalization method '{info[0].GetAttribute("Algorithm")}' is not supported.");
        }

        if (XmlSigner.Comments(canonicalization, withComments: true) == canonicalization && !signature.Document.KeepsComments)
        {
            return Fail("SignedInfo is canonicalized with comments, and the document was parsed without them (XmlDocumentOptions.CommentHandling).");
        }

        algorithm = info[1].GetAttribute("Algorithm") ?? string.Empty;
        if (!XmlSignatureAlgorithms.TryGetSignature(algorithm, out _, out HashAlgorithmName signatureHash))
        {
            return Fail($"The signature method '{algorithm}' is not supported.");
        }

        if (signatureHash == HashAlgorithmName.SHA1 && !options.AllowSha1)
        {
            return Fail($"The signature method '{algorithm}' uses SHA-1, which is not allowed (XmlSignatureVerificationOptions.AllowSha1).");
        }

        if (ElementChildren(info[1]).Count > 0)
        {
            return Fail("SignatureMethod has parameters (such as HMACOutputLength), which are not supported.");
        }

        if (info.Count - 2 > options.MaxReferences)
        {
            return Fail($"The signature has more than {options.MaxReferences} references.");
        }

        if (!parts[1].TryGetBytesFromBase64(out byte[]? signatureValue))
        {
            return Fail("SignatureValue is not base64.");
        }

        // SignedInfo is checked first: references are digested only for a signature the key made.
        var buffer = new ByteBuffer();
        XmlCanonicalizer.Write(buffer, signedInfo, canonicalization, PrefixList(info[0]), exclude: null);
        if (!key.Verify(algorithm, buffer.Written.Array!, buffer.Length, signatureValue, out string? keyError))
        {
            return Fail(keyError ?? "The signature value does not match SignedInfo.");
        }

        XmlDocument document = signature.Document;
        for (int i = 2; i < info.Count; i++)
        {
            XmlElement reference = info[i];
            if (!IsDs(reference, "Reference"))
            {
                return Fail($"SignedInfo has an unexpected element '{reference.Name}'.");
            }

            if (reference.GetAttribute("URI") is not { } uri)
            {
                return Fail("A reference has no URI (its target is the application's to say, which is not supported).");
            }

            references.Add(uri);
            if (Check(reference, uri, signature, document, options, buffer, out XmlElement signed) is { } error)
            {
                return Fail(error);
            }

            signedElements.Add(signed);
        }

        return new XmlSignatureVerificationResult(null, signedElements, references, algorithm);
    }

    /// <summary>Digests a reference and compares it with its DigestValue; returns why it does not match, or null.</summary>
    private static string? Check(XmlElement reference, string uri, XmlElement signature, XmlDocument document, XmlSignatureVerificationOptions options, ByteBuffer buffer, out XmlElement signed)
    {
        signed = default;
        List<XmlElement> children = ElementChildren(reference);
        int index = 0;
        bool enveloped = false;
        XmlCanonicalizationMethod method = XmlCanonicalizationMethod.Canonical10; // a node set's default (XML-DSig 4.4.3.2)
        IEnumerable<string>? prefixes = null;
        if (index < children.Count && IsDs(children[index], "Transforms"))
        {
            List<XmlElement> transforms = ElementChildren(children[index++]);
            for (int t = 0; t < transforms.Count; t++)
            {
                string algorithm = IsDs(transforms[t], "Transform") ? transforms[t].GetAttribute("Algorithm") ?? string.Empty : string.Empty;
                if (algorithm == XmlSignatureAlgorithms.EnvelopedSignatureTransform && t == 0 && !enveloped)
                {
                    enveloped = true;
                }
                else if (t == transforms.Count - 1 && XmlCanonicalizer.TryGetMethod(algorithm, out XmlCanonicalizationMethod transformMethod))
                {
                    method = XmlSigner.Comments(transformMethod, withComments: false); // same-document references have no comments
                    prefixes = PrefixList(transforms[t]);
                }
                else
                {
                    return $"The reference '{uri}' has a transform that is not supported here ('{algorithm}'): only enveloped-signature, then one canonicalization.";
                }
            }
        }

        if (index + 1 >= children.Count || !IsDs(children[index], "DigestMethod") || !IsDs(children[index + 1], "DigestValue"))
        {
            return $"The reference '{uri}' does not have DigestMethod and DigestValue.";
        }

        string digestAlgorithm = children[index].GetAttribute("Algorithm") ?? string.Empty;
        if (!XmlSignatureAlgorithms.TryGetDigest(digestAlgorithm, out HashAlgorithmName hash))
        {
            return $"The digest method '{digestAlgorithm}' is not supported.";
        }

        if (hash == HashAlgorithmName.SHA1 && !options.AllowSha1)
        {
            return $"The reference '{uri}' uses SHA-1, which is not allowed (XmlSignatureVerificationOptions.AllowSha1).";
        }

        if (!children[index + 1].TryGetBytesFromBase64(out byte[]? expected))
        {
            return $"The DigestValue of '{uri}' is not base64.";
        }

        Func<XmlElement, bool>? exclude = enveloped ? e => e.Index == signature.Index : null;
        buffer.Clear();
        if (uri.Length == 0)
        {
            signed = document.RootElement;
            XmlCanonicalizer.Write(buffer, document, method, prefixes, exclude);
        }
        else if (uri[0] == '#' && uri.Length > 1)
        {
            if (FindById(document, uri.Substring(1), out signed) is { } error)
            {
                return error;
            }

            XmlCanonicalizer.Write(buffer, signed, method, prefixes, exclude);
        }
        else
        {
            return $"The reference '{uri}' is not a same-document reference (\"\" or \"#id\").";
        }

        byte[] actual = XmlSignatureAlgorithms.Hash(hash, buffer.Written.Array!, buffer.Length);
        return XmlSignatureAlgorithms.FixedTimeEquals(actual, expected) ? null : $"The digest of '{uri}' does not match.";
    }

    /// <summary>The element with the Id; an error when none or several have it (several would let a signature cover another element than the one used).</summary>
    private static string? FindById(XmlDocument document, string id, out XmlElement found)
    {
        found = default;
        int count = 0;
        XmlElement root = document.RootElement;
        if (XmlSignatureIds.HasId(root, id))
        {
            found = root;
            count++;
        }

        foreach (XmlElement element in root.EnumerateDescendants())
        {
            if (XmlSignatureIds.HasId(element, id))
            {
                found = element;
                count++;
            }
        }

        return count switch
        {
            0 => $"No element has the Id '{id}'.",
            1 => null,
            _ => $"More than one element has the Id '{id}'.",
        };
    }

    private static IEnumerable<string>? PrefixList(XmlElement transform)
    {
        foreach (XmlElement child in ElementChildren(transform))
        {
            if (child.LocalName == "InclusiveNamespaces" && child.NamespaceUri == ExclusiveNamespace)
            {
                return (child.GetAttribute("PrefixList") ?? string.Empty).Split([' ', '\t', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries);
            }
        }

        return null;
    }

    private static bool IsDs(XmlElement element, string localName) =>
        element.NodeKind == XmlNodeKind.Element && element.LocalName == localName && element.NamespaceUri == XmlSignatureAlgorithms.Namespace;

    private static List<XmlElement> ElementChildren(XmlElement element)
    {
        var result = new List<XmlElement>();
        foreach (XmlElement child in element.EnumerateElements())
        {
            result.Add(child);
        }

        return result;
    }

    private static IEnumerable<XmlElement> Children(XmlElement element, string localName)
    {
        foreach (XmlElement child in element.EnumerateElements())
        {
            if (IsDs(child, localName))
            {
                yield return child;
            }
        }
    }
}
