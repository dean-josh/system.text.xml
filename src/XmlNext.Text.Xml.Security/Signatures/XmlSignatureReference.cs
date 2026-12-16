using System.Collections.Generic;

namespace XmlNext.Text.Xml.Security;

/// <summary>What a signature signs: the whole document (<c>URI=""</c>) or an element by its Id (<c>URI="#id"</c>), and how.</summary>
public sealed class XmlSignatureReference
{
    /// <summary>Creates a reference.</summary>
    /// <param name="uri">"" for the whole document, or "#id" for the element with that Id (an <c>Id</c>, <c>ID</c>, <c>id</c> or <c>wsu:Id</c> attribute).</param>
    public XmlSignatureReference(string uri)
    {
        if (uri is null || (uri.Length > 0 && (uri[0] != '#' || uri.Length == 1)))
        {
            throw new ArgumentException("A reference is \"\" (the document) or \"#id\" (an element of it).", nameof(uri));
        }

        Uri = uri;
    }

    /// <summary>A reference to the whole document, with the enveloped-signature transform.</summary>
    public static XmlSignatureReference Document() => new(string.Empty) { Enveloped = true };

    /// <summary>A reference to the element with the Id <paramref name="id"/>.</summary>
    public static XmlSignatureReference Element(string id, bool enveloped = false) => new("#" + id) { Enveloped = enveloped };

    /// <summary>Gets the reference's URI ("" or "#id").</summary>
    public string Uri { get; }

    /// <summary>
    /// Gets or sets whether the signature is left out of what is signed (the enveloped-signature transform). Needed when
    /// the signature is inside what the reference signs, which is always so for the document: signing refuses otherwise.
    /// </summary>
    public bool Enveloped { get; set; }

    /// <summary>Gets or sets the canonicalization transform (default: Exclusive XML Canonicalization).</summary>
    public XmlCanonicalizationMethod CanonicalizationMethod { get; set; } = XmlCanonicalizationMethod.Exclusive10;

    /// <summary>Gets or sets the InclusiveNamespaces PrefixList of an exclusive canonicalization transform.</summary>
    public IList<string>? InclusiveNamespacePrefixes { get; set; }

    /// <summary>Gets or sets the digest algorithm (default: SHA-256).</summary>
    public string DigestAlgorithm { get; set; } = XmlSignatureAlgorithms.Sha256;
}

/// <summary>How a signature is written.</summary>
public sealed class XmlSignatureOptions
{
    /// <summary>Gets or sets the canonicalization of SignedInfo (default: Exclusive XML Canonicalization).</summary>
    public XmlCanonicalizationMethod CanonicalizationMethod { get; set; } = XmlCanonicalizationMethod.Exclusive10;

    /// <summary>Gets or sets the InclusiveNamespaces PrefixList of an exclusive SignedInfo canonicalization.</summary>
    public IList<string>? InclusiveNamespacePrefixes { get; set; }

    /// <summary>Gets or sets the prefix of the signature's elements (default "ds"; "" declares the namespace as the default).</summary>
    public string Prefix { get; set; } = "ds";

    /// <summary>
    /// Gets or sets whether the key's certificate is written in KeyInfo (<c>X509Data/X509Certificate</c>; default true).
    /// Ignored when <see cref="KeyInfo"/> is set.
    /// </summary>
    public bool IncludeCertificate { get; set; } = true;

    /// <summary>
    /// Gets or sets the content of KeyInfo, written instead of the certificate (a WS-Security SecurityTokenReference, a
    /// KeyName...). It is added to the signature as it is.
    /// </summary>
    public Nodes.XmlElementNode? KeyInfo { get; set; }

    /// <summary>Gets or sets the Id of the Signature element, or null.</summary>
    public string? Id { get; set; }
}

/// <summary>How signatures are checked.</summary>
public sealed class XmlSignatureVerificationOptions
{
    /// <summary>
    /// Gets or sets whether SHA-1 (rsa-sha1, ecdsa-sha1, hmac-sha1 signatures and sha1 digests) is accepted (default false;
    /// WCF's Basic256 algorithm suite uses it).
    /// </summary>
    public bool AllowSha1 { get; set; }

    /// <summary>Gets or sets the most references a signature may have (default 32).</summary>
    public int MaxReferences { get; set; } = 32;
}
