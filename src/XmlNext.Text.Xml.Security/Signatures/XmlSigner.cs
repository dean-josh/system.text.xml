using System.Collections.Generic;
using XmlNext.Text.Xml.Nodes;

namespace XmlNext.Text.Xml.Security;

/// <summary>
/// Signs XmlNext.Text.Xml documents (the mutable DOM): writes an XML signature (<c>ds:Signature</c>) over the document or
/// elements of it.
/// </summary>
public static class XmlSigner
{
    /// <summary>
    /// Signs the whole document with an enveloped signature (<c>URI=""</c>), appended to the document element (or to
    /// <paramref name="parent"/>).
    /// </summary>
    /// <returns>The Signature element.</returns>
    public static XmlElementNode SignDocument(XmlDocumentNode document, XmlSignatureKey key, XmlSignatureOptions? options = null, XmlElementNode? parent = null)
    {
        if (document is null)
        {
            throw new ArgumentNullException(nameof(document));
        }

        XmlElementNode target = parent ?? document.DocumentElement ?? throw new ArgumentException("The document has no document element.", nameof(document));
        return Sign(target, [XmlSignatureReference.Document()], key, options);
    }

    /// <summary>Signs the references (the document, or its elements by Id) with a signature appended to <paramref name="parent"/>.</summary>
    /// <returns>The Signature element.</returns>
    /// <exception cref="InvalidOperationException">A referenced Id is not found, or not unique.</exception>
    public static XmlElementNode Sign(XmlElementNode parent, IEnumerable<XmlSignatureReference> references, XmlSignatureKey key, XmlSignatureOptions? options = null)
    {
        if (parent is null || references is null || key is null)
        {
            throw new ArgumentNullException(parent is null ? nameof(parent) : references is null ? nameof(references) : nameof(key));
        }

        options ??= new XmlSignatureOptions();
        var list = new List<XmlSignatureReference>(references);
        if (list.Count == 0)
        {
            throw new ArgumentException("A signature needs at least one reference.", nameof(references));
        }

        string prefix = options.Prefix ?? string.Empty;
        string p = prefix.Length == 0 ? string.Empty : prefix + ":";
        var signature = new XmlElementNode(p + "Signature");
        signature.SetAttribute(prefix.Length == 0 ? "xmlns" : "xmlns:" + prefix, XmlSignatureAlgorithms.Namespace);
        if (options.Id is not null)
        {
            signature.SetAttribute("Id", options.Id);
        }

        XmlElementNode signedInfo = signature.AddElement(p + "SignedInfo");
        XmlElementNode canonicalization = signedInfo.AddElement(p + "CanonicalizationMethod");
        canonicalization.SetAttribute("Algorithm", XmlCanonicalizer.GetAlgorithm(options.CanonicalizationMethod));
        AddPrefixList(canonicalization, options.InclusiveNamespacePrefixes, options.CanonicalizationMethod);
        signedInfo.AddElement(p + "SignatureMethod").SetAttribute("Algorithm", key.SignatureAlgorithm);

        var digests = new List<XmlElementNode>();
        foreach (XmlSignatureReference reference in list)
        {
            if (!XmlSignatureAlgorithms.TryGetDigest(reference.DigestAlgorithm, out _))
            {
                throw new ArgumentException($"'{reference.DigestAlgorithm}' is not a supported digest algorithm.", nameof(references));
            }

            XmlElementNode element = signedInfo.AddElement(p + "Reference");
            element.SetAttribute("URI", reference.Uri);
            XmlElementNode transforms = element.AddElement(p + "Transforms");
            if (reference.Enveloped)
            {
                transforms.AddElement(p + "Transform").SetAttribute("Algorithm", XmlSignatureAlgorithms.EnvelopedSignatureTransform);
            }

            XmlElementNode transform = transforms.AddElement(p + "Transform");
            transform.SetAttribute("Algorithm", XmlCanonicalizer.GetAlgorithm(reference.CanonicalizationMethod));
            AddPrefixList(transform, reference.InclusiveNamespacePrefixes, reference.CanonicalizationMethod);
            element.AddElement(p + "DigestMethod").SetAttribute("Algorithm", reference.DigestAlgorithm);
            digests.Add(element.AddElement(p + "DigestValue", string.Empty));
        }

        XmlElementNode signatureValue = signature.AddElement(p + "SignatureValue", string.Empty);
        if (options.KeyInfo is { } keyInfoContent)
        {
            signature.AddElement(p + "KeyInfo").Add(keyInfoContent.DeepClone());
        }
        else if (options.IncludeCertificate && key.Certificate is { } certificate)
        {
            signature.AddElement(p + "KeyInfo").AddElement(p + "X509Data").AddElement(p + "X509Certificate", Convert.ToBase64String(certificate.RawData));
        }

        // The signature is in place before anything is digested: what it signs is canonicalized in its final context.
        parent.Add(signature);
        try
        {
            var buffer = new ByteBuffer();
            for (int i = 0; i < list.Count; i++)
            {
                XmlSignatureReference reference = list[i];
                XmlNode target = Resolve(parent, reference.Uri);
                if (!reference.Enveloped && Contains(target, signature))
                {
                    throw new ArgumentException($"The reference '{reference.Uri}' contains the signature: it needs the enveloped-signature transform (Enveloped = true).", nameof(references));
                }

                buffer.Clear();
                Func<XmlElementNode, bool>? exclude = reference.Enveloped ? e => ReferenceEquals(e, signature) : null;
                XmlCanonicalizer.Write(buffer, target, Comments(reference.CanonicalizationMethod, withComments: false), reference.InclusiveNamespacePrefixes, exclude);
                XmlSignatureAlgorithms.TryGetDigest(reference.DigestAlgorithm, out System.Security.Cryptography.HashAlgorithmName hash);
                SetText(digests[i], Convert.ToBase64String(XmlSignatureAlgorithms.Hash(hash, buffer.Written.Array!, buffer.Length)));
            }

            buffer.Clear();
            XmlCanonicalizer.Write(buffer, signedInfo, options.CanonicalizationMethod, options.InclusiveNamespacePrefixes, exclude: null);
            SetText(signatureValue, Convert.ToBase64String(key.Sign(buffer.Written.Array!, buffer.Length)));
        }
        catch
        {
            parent.ChildNodes.Remove(signature);
            throw;
        }

        return signature;
    }

    private static bool Contains(XmlNode ancestor, XmlNode node)
    {
        for (XmlNode? current = node; current is not null; current = current.Parent)
        {
            if (ReferenceEquals(current, ancestor))
            {
                return true;
            }
        }

        return false;
    }

    private static void AddPrefixList(XmlElementNode transform, IList<string>? prefixes, XmlCanonicalizationMethod method)
    {
        if (prefixes is { Count: > 0 })
        {
            if (method is not (XmlCanonicalizationMethod.Exclusive10 or XmlCanonicalizationMethod.Exclusive10WithComments))
            {
                throw new ArgumentException("Inclusive namespace prefixes apply to exclusive canonicalization only.");
            }

            XmlElementNode list = transform.AddElement("ec:InclusiveNamespaces");
            list.SetAttribute("xmlns:ec", "http://www.w3.org/2001/10/xml-exc-c14n#");
            list.SetAttribute("PrefixList", string.Join(" ", prefixes));
        }
    }

    private static void SetText(XmlElementNode element, string text)
    {
        element.ChildNodes.Clear();
        element.Add(new XmlTextNode(text));
    }

    /// <summary>The same method without comments: same-document references never include comments (XML-DSig 4.4.3.3).</summary>
    internal static XmlCanonicalizationMethod Comments(XmlCanonicalizationMethod method, bool withComments) => method switch
    {
        XmlCanonicalizationMethod.Canonical10 or XmlCanonicalizationMethod.Canonical10WithComments => withComments ? XmlCanonicalizationMethod.Canonical10WithComments : XmlCanonicalizationMethod.Canonical10,
        XmlCanonicalizationMethod.Canonical11 or XmlCanonicalizationMethod.Canonical11WithComments => withComments ? XmlCanonicalizationMethod.Canonical11WithComments : XmlCanonicalizationMethod.Canonical11,
        _ => withComments ? XmlCanonicalizationMethod.Exclusive10WithComments : XmlCanonicalizationMethod.Exclusive10,
    };

    /// <summary>The document (the topmost node) for "", or the element with the Id for "#id".</summary>
    private static XmlNode Resolve(XmlElementNode anyElement, string uri)
    {
        XmlNode root = anyElement;
        while (root.Parent is { } parent)
        {
            root = parent;
        }

        if (uri.Length == 0)
        {
            return root;
        }

        string id = uri.Substring(1);
        XmlElementNode? found = null;
        foreach (XmlElementNode element in Elements(root))
        {
            if (XmlSignatureIds.HasId(element, id))
            {
                if (found is not null)
                {
                    throw new InvalidOperationException($"More than one element has the Id '{id}'.");
                }

                found = element;
            }
        }

        return found ?? throw new InvalidOperationException($"No element has the Id '{id}'.");
    }

    private static IEnumerable<XmlElementNode> Elements(XmlNode node)
    {
        var stack = new Stack<XmlNode>();
        stack.Push(node);
        while (stack.Count > 0)
        {
            XmlNode current = stack.Pop();
            XmlNodeCollection? children = current switch
            {
                XmlElementNode element => element.ChildNodes,
                XmlDocumentNode document => document.ChildNodes,
                _ => null,
            };

            if (current is XmlElementNode yielded)
            {
                yield return yielded;
            }

            if (children is not null)
            {
                for (int i = children.Count - 1; i >= 0; i--)
                {
                    stack.Push(children[i]);
                }
            }
        }
    }
}

/// <summary>The Id attributes references find elements by: <c>Id</c>, <c>ID</c>, <c>id</c> and WS-Security's <c>wsu:Id</c>.</summary>
internal static class XmlSignatureIds
{
    internal const string WsuNamespace = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-utility-1.0.xsd";

    public static bool HasId(XmlElementNode element, string id)
    {
        foreach (KeyValuePair<string, string> attribute in element.Attributes)
        {
            if (attribute.Value != id)
            {
                continue;
            }

            int colon = attribute.Key.IndexOf(':');
            string localName = colon < 0 ? attribute.Key : attribute.Key.Substring(colon + 1);
            if (colon < 0 ? localName is "Id" or "ID" or "id" : localName == "Id" && element.LookupNamespace(attribute.Key.Substring(0, colon)) == WsuNamespace)
            {
                return true;
            }
        }

        return false;
    }

    public static bool HasId(XmlElement element, string id)
    {
        foreach (XmlAttribute attribute in element.EnumerateAttributes())
        {
            string localName = attribute.LocalName;
            string prefix = attribute.Prefix;
            if ((prefix.Length == 0 ? localName is "Id" or "ID" or "id" : localName == "Id" && attribute.NamespaceUri == WsuNamespace) && attribute.ValueEquals(id))
            {
                return true;
            }
        }

        return false;
    }
}
