using System.Security.Cryptography.Xml;
using XmlNext.Text.Xml.Nodes;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using StxDocument = XmlNext.Text.Xml.XmlDocument;
using StxElement = XmlNext.Text.Xml.XmlElement;
using SystemXmlDocument = System.Xml.XmlDocument;
using SystemXmlElement = System.Xml.XmlElement;

namespace XmlNext.Text.Xml.Security.Tests;

/// <summary>
/// Canonical XML 1.0, 1.1 and Exclusive C14N, compared with .NET's transforms (System.Security.Cryptography.Xml, on the
/// System.Xml DOM) for documents and element subsets, on both of XmlNext.Text.Xml's DOMs; 1.1 (which .NET does not have)
/// against the W3C rules.
/// </summary>
[TestClass]
public class CanonicalizationTests
{
    /// <summary>The documents, with LF line endings whatever the checkout (System.Xml's LoadXml keeps CR LF in text).</summary>
    public static IEnumerable<object[]> Documents() => RawDocuments().Select(d => new object[] { ((string)d[0]).Replace("\r\n", "\n") });

    private static IEnumerable<object[]> RawDocuments()
    {
        // Comments and processing instructions around the document element, whitespace between them.
        yield return ["""
            <?xml version="1.0"?>

            <?xml-stylesheet   href="doc.xsl"
               type="text/xsl"   ?>

            <!-- Comment 1 -->
            <doc>Hello, world!<!-- Comment 2 --></doc>

            <?pi-without-data     ?>

            <!-- Comment 3 -->
            """];

        // Whitespace in content, CDATA, character and entity references.
        yield return ["""
            <doc>
               <clean>   </clean>
               <dirty>   A   B   </dirty>
               <mixed>
                  A
                  <clean>   </clean>
                  B
                  <dirty>   A   B   </dirty>
                  C
               </mixed>
               <text>First line&#x0d;&#10;Second line</text>
               <value>&#x32;</value>
               <compute><![CDATA[value>"0" && value<"10" ?"valid":"error"]]></compute>
               <compute expr='value>"0" &amp;&amp; value&lt;"10" ?"valid":"error"'>valid</compute>
               <norm attr=' &apos;   &#x20;&#13;&#xa;&#9;   &apos; '/>
               <amp>&amp; &lt; &gt; &quot;</amp>
            </doc>
            """];

        // Start and end tags: attribute order, namespaces, superfluous and undeclared namespaces.
        yield return ["""
            <doc xmlns:a="http://www.w3.org" xmlns:b="http://www.ietf.org">
               <e1   />
               <e2   ></e2>
               <e3   name = "elem3"   id="elem3"   />
               <e4   name="elem4"   id="elem4"   ></e4>
               <e5 a:attr="out" b:attr="sorted" attr2="all" attr="I'm"
                  xmlns:b="http://www.ietf.org"
                  xmlns:a="http://www.w3.org"
                  xmlns="http://example.org/"/>
               <e6 xmlns="" xmlns:a="http://www.w3.org">
                  <e7 xmlns="http://www.ietf.org">
                     <e8 xmlns="" xmlns:a="http://www.w3.org">
                        <e9 xmlns="" xmlns:a="http://www.ietf.org"/>
                     </e8>
                  </e7>
               </e6>
            </doc>
            """];

        // Default namespaces and prefixes nested, xml:* attributes, a prefix used only by an attribute.
        yield return ["""
            <root xmlns="urn:a" xmlns:p="urn:p" xml:lang="en">
              <child p:attr="1" xml:space="preserve">
                <inner xmlns="urn:b"><deep xmlns=""/><p:x/></inner>
                <q:y xmlns:q="urn:q" q:z="2" z="3"/>
              </child>
              <sib xmlns:unused="urn:unused">text</sib>
            </root>
            """];

        // Non-ASCII text and names (UTF-8 output), a tab in text.
        yield return ["<doc xmlns:é=\"urn:é\"><é:café prix=\"€\">Ünïcödé\ttext — ✓</é:café></doc>"];
    }

    private static readonly XmlCanonicalizationMethod[] s_methods =
    [
        XmlCanonicalizationMethod.Canonical10, XmlCanonicalizationMethod.Canonical10WithComments,
        XmlCanonicalizationMethod.Exclusive10, XmlCanonicalizationMethod.Exclusive10WithComments,
    ];

    private static Transform DotNetTransform(XmlCanonicalizationMethod method, string? prefixes = null) => method switch
    {
        XmlCanonicalizationMethod.Canonical10 or XmlCanonicalizationMethod.Canonical11 => new XmlDsigC14NTransform(false),
        XmlCanonicalizationMethod.Canonical10WithComments or XmlCanonicalizationMethod.Canonical11WithComments => new XmlDsigC14NTransform(true),
        XmlCanonicalizationMethod.Exclusive10 => new XmlDsigExcC14NTransform(false, prefixes),
        _ => new XmlDsigExcC14NTransform(true, prefixes),
    };

    private static SystemXmlDocument LoadSystemXml(string xml)
    {
        var document = new SystemXmlDocument { PreserveWhitespace = true, XmlResolver = null };
        document.LoadXml(xml);
        return document;
    }

    /// <summary>.NET's canonical form of a System.Xml document.</summary>
    private static string DotNet(SystemXmlDocument document, XmlCanonicalizationMethod method, string? prefixes = null)
    {
        Transform transform = DotNetTransform(method, prefixes);
        transform.LoadInput(document);
        using var stream = (Stream)transform.GetOutput(typeof(Stream));
        return new StreamReader(stream, Encoding.UTF8).ReadToEnd();
    }

    /// <summary>
    /// .NET's canonical form of an element's subtree as a document subset: the element alone in a document, with the
    /// namespaces of its ancestors declared on it (as SignedXml prepares a same-document reference).
    /// </summary>
    private static string DotNetSubset(SystemXmlElement element, XmlCanonicalizationMethod method, string? prefixes = null)
    {
        var document = new SystemXmlDocument { PreserveWhitespace = true, XmlResolver = null };
        var copy = (SystemXmlElement)document.ImportNode(element, deep: true);
        for (System.Xml.XmlNode? ancestor = element.ParentNode; ancestor is SystemXmlElement parent; ancestor = parent.ParentNode)
        {
            foreach (System.Xml.XmlAttribute attribute in parent.Attributes)
            {
                // The nearest declaration of each prefix wins: the element's own, then its parent's, and so on.
                if ((attribute.Name == "xmlns" || attribute.Prefix == "xmlns") && !copy.HasAttribute(attribute.Name))
                {
                    copy.SetAttribute(attribute.Name, attribute.Value);
                }
            }
        }

        document.AppendChild(copy);
        return DotNet(document, method, prefixes);
    }

    private static string Utf8(byte[] bytes) => Encoding.UTF8.GetString(bytes);

    private static StxDocument ParseReadOnly(string xml) => StxDocument.Parse(xml, new XmlDocumentOptions { PreserveWhitespace = true });

    private static XmlDocumentNode ParseMutable(string xml) => XmlDocumentNode.Parse(xml, new XmlDocumentOptions { PreserveWhitespace = true });

    [TestMethod]
    [DynamicData(nameof(Documents))]
    public void DocumentsAreCanonicalizedAsDotNetDoes(string xml)
    {
        SystemXmlDocument reference = LoadSystemXml(xml);
        foreach (XmlCanonicalizationMethod method in s_methods)
        {
            string expected = DotNet(reference, method);
            Assert.AreEqual(expected, Utf8(XmlCanonicalizer.Canonicalize(xml, method)), $"{method}, from the text");
            using (StxDocument document = ParseReadOnly(xml))
            {
                Assert.AreEqual(expected, Utf8(XmlCanonicalizer.Canonicalize(document, method)), $"{method}, read-only DOM");
            }

            Assert.AreEqual(expected, Utf8(XmlCanonicalizer.Canonicalize(ParseMutable(xml), method)), $"{method}, mutable DOM");
        }

        // A whole document has no ancestors: 1.1 is 1.0.
        Assert.AreEqual(DotNet(reference, XmlCanonicalizationMethod.Canonical10), Utf8(XmlCanonicalizer.Canonicalize(xml, XmlCanonicalizationMethod.Canonical11)));
        Assert.AreEqual(DotNet(reference, XmlCanonicalizationMethod.Canonical10WithComments), Utf8(XmlCanonicalizer.Canonicalize(xml, XmlCanonicalizationMethod.Canonical11WithComments)));
    }

    [TestMethod]
    [DynamicData(nameof(Documents))]
    public void ElementsAreCanonicalizedAsDocumentSubsets(string xml)
    {
        SystemXmlDocument reference = LoadSystemXml(xml);
        using StxDocument document = ParseReadOnly(xml);
        XmlDocumentNode mutable = ParseMutable(xml);
        var referenceElements = reference.DocumentElement!.SelectNodes("descendant-or-self::*")!.Cast<SystemXmlElement>().ToList();
        var elements = new List<StxElement> { document.RootElement };
        elements.AddRange(document.RootElement.EnumerateDescendants());
        var mutableElements = new List<XmlElementNode> { mutable.DocumentElement! };
        mutableElements.AddRange(Descendants(mutable.DocumentElement!));
        Assert.HasCount(referenceElements.Count, elements);
        Assert.HasCount(referenceElements.Count, mutableElements);

        for (int i = 0; i < elements.Count; i++)
        {
            if (HasXmlAttributeOnAncestor(referenceElements[i]))
            {
                continue; // .NET does not inherit xml:* attributes into a subset (see the xml:* test)
            }

            foreach (XmlCanonicalizationMethod method in s_methods)
            {
                string expected = DotNetSubset(referenceElements[i], method);
                Assert.AreEqual(expected, Utf8(XmlCanonicalizer.Canonicalize(elements[i], method)), $"{method}, <{referenceElements[i].Name}>, read-only DOM");
                Assert.AreEqual(expected, Utf8(XmlCanonicalizer.Canonicalize(mutableElements[i], method)), $"{method}, <{referenceElements[i].Name}>, mutable DOM");
            }
        }

        static bool HasXmlAttributeOnAncestor(SystemXmlElement element)
        {
            for (System.Xml.XmlNode? node = element.ParentNode; node is SystemXmlElement parent; node = parent.ParentNode)
            {
                if (parent.Attributes.Cast<System.Xml.XmlAttribute>().Any(a => a.Prefix == "xml"))
                {
                    return true;
                }
            }

            return false;
        }
    }

    private static IEnumerable<XmlElementNode> Descendants(XmlElementNode element)
    {
        foreach (XmlNode child in element.ChildNodes)
        {
            if (child is XmlElementNode childElement)
            {
                yield return childElement;
                foreach (XmlElementNode descendant in Descendants(childElement))
                {
                    yield return descendant;
                }
            }
        }
    }

    [TestMethod]
    public void InclusiveNamespacePrefixesAreRenderedInclusively()
    {
        const string xml = """<a:root xmlns:a="urn:a" xmlns:b="urn:b" xmlns="urn:d"><a:child b:x="1"><n:n xmlns:n="urn:n"/></a:child><plain/></a:root>""";
        SystemXmlDocument reference = LoadSystemXml(xml);
        using StxDocument document = ParseReadOnly(xml);
        StxElement child = document.RootElement.EnumerateElements().First();
        SystemXmlElement referenceChild = (SystemXmlElement)reference.DocumentElement!.FirstChild!;
        foreach (string prefixes in new[] { "b", "#default", "b #default", "unknown a" })
        {
            string[] list = prefixes.Split(' ');
            Assert.AreEqual(DotNet(reference, XmlCanonicalizationMethod.Exclusive10, prefixes), Utf8(XmlCanonicalizer.Canonicalize(document, XmlCanonicalizationMethod.Exclusive10, list)), prefixes);
            Assert.AreEqual(DotNetSubset(referenceChild, XmlCanonicalizationMethod.Exclusive10, prefixes), Utf8(XmlCanonicalizer.Canonicalize(child, XmlCanonicalizationMethod.Exclusive10, list)), prefixes + ", subset");
        }

        Assert.ThrowsExactly<ArgumentException>(() => XmlCanonicalizer.Canonicalize(document, XmlCanonicalizationMethod.Canonical10, ["b"]));
    }

    [TestMethod]
    public void SubsetsInheritXmlAttributesAsTheMethodSays()
    {
        const string xml = """<a xml:lang="en" xml:space="preserve" xml:id="top" xml:base="http://example.org/x/y/"><b xml:base="z/"><c xml:lang="fr" attr="1"/></b></a>""";
        using StxDocument document = ParseReadOnly(xml);
        StxElement c = document.RootElement.EnumerateDescendants("c").Single();

        // 1.0: the nearest of every xml:* attribute; the apex's own wins.
        Assert.AreEqual("""<c attr="1" xml:base="z/" xml:id="top" xml:lang="fr" xml:space="preserve"></c>""", Utf8(XmlCanonicalizer.Canonicalize(c, XmlCanonicalizationMethod.Canonical10)));

        // 1.1: xml:id is not inherited, xml:base is joined from the outermost.
        Assert.AreEqual("""<c attr="1" xml:base="http://example.org/x/y/z/" xml:lang="fr" xml:space="preserve"></c>""", Utf8(XmlCanonicalizer.Canonicalize(c, XmlCanonicalizationMethod.Canonical11)));

        // Exclusive: nothing is inherited.
        Assert.AreEqual("""<c attr="1" xml:lang="fr"></c>""", Utf8(XmlCanonicalizer.Canonicalize(c, XmlCanonicalizationMethod.Exclusive10)));
    }

    [TestMethod]
    [DataRow("http://a/b/c/d;p?q", "g", "http://a/b/c/g")]
    [DataRow("http://a/b/c/d;p?q", "./g", "http://a/b/c/g")]
    [DataRow("http://a/b/c/d;p?q", "g/", "http://a/b/c/g/")]
    [DataRow("http://a/b/c/d;p?q", "/g", "http://a/g")]
    [DataRow("http://a/b/c/d;p?q", "//g", "http://g")]
    [DataRow("http://a/b/c/d;p?q", "?y", "http://a/b/c/d;p?y")]
    [DataRow("http://a/b/c/d;p?q", "#s", "http://a/b/c/d;p?q#s")]
    [DataRow("http://a/b/c/d;p?q", "../g", "http://a/b/g")]
    [DataRow("http://a/b/c/d;p?q", "../../g", "http://a/g")]
    [DataRow("http://a/b/c/d;p?q", "g:h", "g:h")]
    [DataRow("http://a/b/c/d;p?q", "", "http://a/b/c/d;p?q")]
    [DataRow("../x/", "../y/", "../y/")]
    [DataRow("a/", "b/", "a/b/")]
    public void XmlBaseIsJoinedAsRfc3986Says(string baseUri, string reference, string expected) =>
        Assert.AreEqual(expected, CanonicalWriter.JoinUri(baseUri, reference));

    [TestMethod]
    public void DocumentsWithoutTheirWhitespaceAreRefused()
    {
        using StxDocument withoutWhitespace = StxDocument.Parse("<a> <b/> </a>");
        Assert.ThrowsExactly<InvalidOperationException>(() => XmlCanonicalizer.Canonicalize(withoutWhitespace));
        using StxDocument withoutComments = StxDocument.Parse("<a><!--c--></a>", new XmlDocumentOptions { PreserveWhitespace = true, CommentHandling = XmlCommentHandling.Skip });
        Assert.AreEqual("<a></a>", Utf8(XmlCanonicalizer.Canonicalize(withoutComments)));
        Assert.ThrowsExactly<InvalidOperationException>(() => XmlCanonicalizer.Canonicalize(withoutComments, XmlCanonicalizationMethod.Canonical10WithComments));
    }

    [TestMethod]
    public void LineEndingsAreNormalizedEverywhere()
    {
        // Text, attribute values, comments and processing instruction data: CR LF and CR are LF; a reference stays a CR.
        const string xml = "<?pi a\r\nb\rc?><r a=\"x\r\ny\">t\r\nu\rv&#13;<!--c\r\nd--><![CDATA[e\r\nf]]></r>";
        const string expected = "<?pi a\nb\nc?>\n<r a=\"x y\">t\nu\nv&#xD;<!--c\nd-->e\nf</r>";
        Assert.AreEqual(expected, Utf8(XmlCanonicalizer.Canonicalize(xml, XmlCanonicalizationMethod.Canonical10WithComments)));
        Assert.AreEqual(expected, Utf8(XmlCanonicalizer.Canonicalize(ParseMutable(xml), XmlCanonicalizationMethod.Canonical10WithComments)));
    }

    [TestMethod]
    public void UndeclaredPrefixesAreRefused()
    {
        var element = new XmlElementNode("p:x");
        Assert.ThrowsExactly<InvalidOperationException>(() => XmlCanonicalizer.Canonicalize(new XmlDocumentNode(element)));
        var attribute = new XmlElementNode("y");
        attribute.SetAttribute("q:a", "1");
        Assert.ThrowsExactly<InvalidOperationException>(() => XmlCanonicalizer.Canonicalize(new XmlDocumentNode(attribute)));
        Assert.AreEqual("<a></a>", Utf8(XmlCanonicalizer.Canonicalize("<a/>", XmlCanonicalizationMethod.Canonical10, [])), "an empty prefix list is allowed with every method");
    }

    [TestMethod]
    public void AlgorithmsHaveTheirW3CNames()
    {
        foreach (XmlCanonicalizationMethod method in Enum.GetValues<XmlCanonicalizationMethod>())
        {
            Assert.IsTrue(XmlCanonicalizer.TryGetMethod(XmlCanonicalizer.GetAlgorithm(method), out XmlCanonicalizationMethod back));
            Assert.AreEqual(method, back);
        }

        Assert.AreEqual(SignedXml.XmlDsigExcC14NTransformUrl, XmlCanonicalizer.GetAlgorithm(XmlCanonicalizationMethod.Exclusive10));
        Assert.AreEqual(SignedXml.XmlDsigC14NWithCommentsTransformUrl, XmlCanonicalizer.GetAlgorithm(XmlCanonicalizationMethod.Canonical10WithComments));
        Assert.IsFalse(XmlCanonicalizer.TryGetMethod("urn:unknown", out _));
    }

    [TestMethod]
    public void DocumentsBuiltInCodeAreCanonical()
    {
        var root = new XmlElementNode("p:order");
        root.SetAttribute("xmlns:p", "urn:orders");
        root.SetAttribute("id", "7");
        root.SetAttribute("a", "x\"y");
        XmlElementNode line = root.AddElement("p:line", "a < b & c > d");
        line.SetAttribute("xmlns:q", "urn:unused");
        Assert.AreEqual(
            """<p:order xmlns:p="urn:orders" a="x&quot;y" id="7"><p:line xmlns:q="urn:unused">a &lt; b &amp; c &gt; d</p:line></p:order>""",
            Utf8(XmlCanonicalizer.Canonicalize(new XmlDocumentNode(root))));
        Assert.AreEqual(
            """<p:line xmlns:p="urn:orders">a &lt; b &amp; c &gt; d</p:line>""",
            Utf8(XmlCanonicalizer.Canonicalize(line, XmlCanonicalizationMethod.Exclusive10)));
    }
}
