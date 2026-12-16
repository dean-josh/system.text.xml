using System.Collections.Generic;
using System.IO;
using XmlNext.Text.Xml.Nodes;

namespace XmlNext.Text.Xml.Security;

/// <summary>
/// Canonical forms of XML documents and document subsets (an element's subtree): Canonical XML 1.0 and 1.1 and Exclusive
/// XML Canonicalization 1.0, with or without comments. The canonical form is UTF-8.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>A read-only <see cref="XmlDocument"/> must have been parsed with <see cref="XmlDocumentOptions.PreserveWhitespace"/>
/// (and its comments for the methods with comments): the canonical form includes them. The string and byte overloads
/// parse that way.</item>
/// <item>An element is canonicalized as a document subset: its ancestors' namespaces are in scope (inclusive methods
/// render them on it), and their xml:* attributes are inherited (Canonical XML 1.0: all; 1.1: xml:lang, xml:space and
/// xml:base, joined).</item>
/// <item>DOCTYPEs are not processed (the parser refuses them by default), so DTD default attributes and entities are not
/// part of the canonical form.</item>
/// </list>
/// </remarks>
public static class XmlCanonicalizer
{
    private static readonly (XmlCanonicalizationMethod Method, string Uri)[] s_algorithms =
    [
        (XmlCanonicalizationMethod.Canonical10, "http://www.w3.org/TR/2001/REC-xml-c14n-20010315"),
        (XmlCanonicalizationMethod.Canonical10WithComments, "http://www.w3.org/TR/2001/REC-xml-c14n-20010315#WithComments"),
        (XmlCanonicalizationMethod.Canonical11, "http://www.w3.org/2006/12/xml-c14n11"),
        (XmlCanonicalizationMethod.Canonical11WithComments, "http://www.w3.org/2006/12/xml-c14n11#WithComments"),
        (XmlCanonicalizationMethod.Exclusive10, "http://www.w3.org/2001/10/xml-exc-c14n#"),
        (XmlCanonicalizationMethod.Exclusive10WithComments, "http://www.w3.org/2001/10/xml-exc-c14n#WithComments"),
    ];

    /// <summary>The algorithm URI of a method (the <c>Algorithm</c> of XML signatures' <c>CanonicalizationMethod</c> and <c>Transform</c>).</summary>
    public static string GetAlgorithm(XmlCanonicalizationMethod method)
    {
        foreach ((XmlCanonicalizationMethod candidate, string uri) in s_algorithms)
        {
            if (candidate == method)
            {
                return uri;
            }
        }

        throw new ArgumentOutOfRangeException(nameof(method));
    }

    /// <summary>The method of an algorithm URI.</summary>
    public static bool TryGetMethod(string algorithm, out XmlCanonicalizationMethod method)
    {
        foreach ((XmlCanonicalizationMethod candidate, string uri) in s_algorithms)
        {
            if (uri == algorithm)
            {
                method = candidate;
                return true;
            }
        }

        method = default;
        return false;
    }

    /// <summary>The canonical form of a document.</summary>
    /// <param name="document">A document parsed with whitespace (<see cref="XmlDocumentOptions.PreserveWhitespace"/>).</param>
    /// <param name="method">The canonicalization method.</param>
    /// <param name="inclusiveNamespacePrefixes">Exclusive canonicalization only: the prefixes rendered as by the inclusive methods (<c>#default</c> for the default namespace).</param>
    /// <exception cref="InvalidOperationException">The document was parsed without its whitespace, processing instructions, or (with comments) comments.</exception>
    public static byte[] Canonicalize(XmlDocument document, XmlCanonicalizationMethod method = XmlCanonicalizationMethod.Canonical10, IEnumerable<string>? inclusiveNamespacePrefixes = null)
    {
        ThrowIfNull(document, nameof(document));
        var output = new ByteBuffer();
        ReadOnlyDomWalker.WriteDocument(new CanonicalWriter(output, method, inclusiveNamespacePrefixes), document, exclude: null);
        return output.ToArray();
    }

    /// <summary>The canonical form of an element's subtree, as a document subset (see the remarks of <see cref="XmlCanonicalizer"/>).</summary>
    /// <exception cref="InvalidOperationException">The element's document was parsed without its whitespace, processing instructions, or (with comments) comments.</exception>
    public static byte[] Canonicalize(XmlElement element, XmlCanonicalizationMethod method = XmlCanonicalizationMethod.Canonical10, IEnumerable<string>? inclusiveNamespacePrefixes = null)
    {
        if (element.NodeKind != XmlNodeKind.Element)
        {
            throw new ArgumentException("The node is not an element.", nameof(element));
        }

        var output = new ByteBuffer();
        Write(output, element, method, inclusiveNamespacePrefixes, exclude: null);
        return output.ToArray();
    }

    /// <summary>
    /// The canonical form of a mutable document (<see cref="XmlDocumentNode"/>), or of an element's subtree
    /// (<see cref="XmlElementNode"/>) as a document subset.
    /// </summary>
    public static byte[] Canonicalize(XmlNode node, XmlCanonicalizationMethod method = XmlCanonicalizationMethod.Canonical10, IEnumerable<string>? inclusiveNamespacePrefixes = null)
    {
        ThrowIfNull(node, nameof(node));
        var output = new ByteBuffer();
        var writer = new CanonicalWriter(output, method, inclusiveNamespacePrefixes);
        switch (node)
        {
            case XmlDocumentNode document:
                MutableDomWalker.WriteDocument(writer, document, exclude: null);
                break;
            case XmlElementNode element:
                MutableDomWalker.WriteSubset(writer, element, exclude: null);
                break;
            default:
                throw new ArgumentException("The node is neither a document nor an element.", nameof(node));
        }

        return output.ToArray();
    }

    /// <summary>The canonical form of a document in UTF-8 (or with an encoding declaration or byte order mark).</summary>
    public static byte[] Canonicalize(ReadOnlyMemory<byte> xml, XmlCanonicalizationMethod method = XmlCanonicalizationMethod.Canonical10, IEnumerable<string>? inclusiveNamespacePrefixes = null)
    {
        using XmlDocument document = XmlDocument.Parse(xml, ParseOptions);
        return Canonicalize(document, method, inclusiveNamespacePrefixes);
    }

    /// <summary>The canonical form of a document.</summary>
    public static byte[] Canonicalize(string xml, XmlCanonicalizationMethod method = XmlCanonicalizationMethod.Canonical10, IEnumerable<string>? inclusiveNamespacePrefixes = null)
    {
        ThrowIfNull(xml, nameof(xml));
        using XmlDocument document = XmlDocument.Parse(xml, ParseOptions);
        return Canonicalize(document, method, inclusiveNamespacePrefixes);
    }

    /// <summary>Writes the canonical form of a document to a stream.</summary>
    public static void Canonicalize(XmlDocument document, Stream output, XmlCanonicalizationMethod method = XmlCanonicalizationMethod.Canonical10, IEnumerable<string>? inclusiveNamespacePrefixes = null)
    {
        ThrowIfNull(output, nameof(output));
        byte[] bytes = Canonicalize(document, method, inclusiveNamespacePrefixes);
        output.Write(bytes, 0, bytes.Length);
    }

    /// <summary>The options canonicalization parses with: whitespace, comments and processing instructions kept.</summary>
    internal static XmlDocumentOptions ParseOptions => new()
    {
        PreserveWhitespace = true,
        CommentHandling = XmlCommentHandling.Allow,
        ReadProcessingInstructions = true,
    };

    /// <summary>An element's subtree as a document subset, without the elements <paramref name="exclude"/> selects (XML signatures' enveloped transform).</summary>
    internal static void Write(ByteBuffer output, XmlElement element, XmlCanonicalizationMethod method, IEnumerable<string>? inclusiveNamespacePrefixes, Func<XmlElement, bool>? exclude) =>
        ReadOnlyDomWalker.WriteSubset(new CanonicalWriter(output, method, inclusiveNamespacePrefixes), element, exclude);

    /// <summary>A mutable document, or an element's subtree as a document subset, without the elements <paramref name="exclude"/> selects.</summary>
    internal static void Write(ByteBuffer output, XmlNode node, XmlCanonicalizationMethod method, IEnumerable<string>? inclusiveNamespacePrefixes, Func<XmlElementNode, bool>? exclude)
    {
        var writer = new CanonicalWriter(output, method, inclusiveNamespacePrefixes);
        switch (node)
        {
            case XmlDocumentNode document:
                MutableDomWalker.WriteDocument(writer, document, exclude);
                break;
            case XmlElementNode element:
                MutableDomWalker.WriteSubset(writer, element, exclude);
                break;
            default:
                throw new ArgumentException("The node is neither a document nor an element.", nameof(node));
        }
    }

    /// <summary>A whole document, without the elements <paramref name="exclude"/> selects.</summary>
    internal static void Write(ByteBuffer output, XmlDocument document, XmlCanonicalizationMethod method, IEnumerable<string>? inclusiveNamespacePrefixes, Func<XmlElement, bool>? exclude) =>
        ReadOnlyDomWalker.WriteDocument(new CanonicalWriter(output, method, inclusiveNamespacePrefixes), document, exclude);

    private static void ThrowIfNull(object? value, string name)
    {
        if (value is null)
        {
            throw new ArgumentNullException(name);
        }
    }
}
