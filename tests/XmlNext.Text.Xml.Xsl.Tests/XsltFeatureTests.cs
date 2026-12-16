using XmlNext.Text.Xml.Nodes;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using static XmlNext.Text.Xml.Xsl.Tests.XsltHelpers;
using StxDocument = XmlNext.Text.Xml.XmlDocument;
using XsltArgumentList = System.Xml.Xsl.XsltArgumentList;

namespace XmlNext.Text.Xml.Xsl.Tests;

/// <summary>Imports, documents, parameters, extension objects, messages, output methods and errors.</summary>
[TestClass]
public class XsltFeatureTests
{
    private const string Input = "<doc><item n=\"2\">b</item><item n=\"1\">a</item></doc>";

    [TestMethod]
    public void ImportsIncludesAndApplyImports()
    {
        var files = new Files
        {
            ["http://example.org/xsl/base.xsl"] = Stylesheet("""
                <xsl:template match="item"><base><xsl:value-of select="."/></base></xsl:template>
                <xsl:template match="doc"><imported-doc><xsl:apply-templates/></imported-doc></xsl:template>
                <xsl:variable name="who" select="'base'"/>
                """),
            ["http://example.org/xsl/lib/helpers.xsl"] = Stylesheet("""
                <xsl:template name="stamp"><stamp who="{$who}"/></xsl:template>
                """),
        };
        string main = Stylesheet("""
            <xsl:import href="base.xsl"/>
            <xsl:include href="lib/helpers.xsl"/>
            <xsl:variable name="who" select="'main'"/>
            <xsl:template match="item[@n='1']"><wrapped><xsl:apply-imports/></wrapped></xsl:template>
            <xsl:template match="/"><r><xsl:apply-templates/><xsl:call-template name="stamp"/></r></xsl:template>
            """);

        string expected = Theirs(main, Input, files: files);
        AssertSameXml(expected, Ours(main, Input, files: files));
        StringAssert.Contains(expected, "main", "the importing stylesheet's variable wins");
    }

    [TestMethod]
    public void ImportsNeedAResolver()
    {
        string main = Stylesheet("<xsl:import href=\"base.xsl\"/>");
        var error = Assert.ThrowsExactly<XsltException>(() => XsltStylesheet.Load(main, new XsltOptions { BaseUri = new Uri(BaseUri) }));
        StringAssert.Contains(error.Message, "ResolveDocument");
    }

    [TestMethod]
    public void DocumentFunction()
    {
        var files = new Files { ["http://example.org/xsl/data.xml"] = "<data><v>42</v><v>7</v></data>" };
        string xslt = Stylesheet("""
            <xsl:template match="/"><r><xsl:value-of select="sum(document('data.xml')//v)"/>|<xsl:value-of select="count(document('')/*/xsl:template)"/>|<xsl:value-of select="count(document('data.xml') | document('data.xml'))"/></r></xsl:template>
            """);
        files[BaseUri] = xslt; // XslCompiledTransform reads document('') through the resolver

        AssertSameXml(Theirs(xslt, Input, files: files, documentFunction: true), Ours(xslt, Input, files: files, documentFunction: true));
        var error = Assert.ThrowsExactly<XsltException>(() => Ours(xslt, Input, files: files));
        StringAssert.Contains(error.Message, "EnableDocumentFunction");
    }

    [TestMethod]
    public void GlobalParameters()
    {
        string xslt = Stylesheet("""
            <xsl:param name="title" select="'default'"/><xsl:param name="count" select="0"/><xsl:param name="flag" select="false()"/><xsl:param name="p:named" xmlns:p="urn:p"/>
            <xsl:template match="/"><r t="{$title}" c="{$count * 2}" f="{$flag}" n="{$p:named}" xmlns:p="urn:p"/></xsl:template>
            """);
        var theirs = new XsltArgumentList();
        theirs.AddParam("title", "", "Hello");
        theirs.AddParam("count", "", 21);
        theirs.AddParam("flag", "", true);
        theirs.AddParam("named", "urn:p", "ns");
        var ours = new XsltArguments().AddParameter("title", "Hello").AddParameter("count", 21).AddParameter("flag", true).AddParameter("named", "urn:p", "ns");
        AssertSameXml(Theirs(xslt, Input, theirs), Ours(xslt, Input, ours));
        AssertSameXml(Theirs(xslt, Input), Ours(xslt, Input), "defaults");
    }

    [TestMethod]
    public void NodeParameters()
    {
        string xslt = Stylesheet("""
            <xsl:param name="other"/>
            <xsl:template match="/"><r><xsl:value-of select="count($other//x)"/>|<xsl:copy-of select="$other/*"/></r></xsl:template>
            """);
        using StxDocument other = StxDocument.Parse("<o><x/><x>t</x></o>");
        string fromReadOnly = Ours(xslt, Input, new XsltArguments().AddParameter("other", other));
        string fromMutable = Ours(xslt, Input, new XsltArguments().AddParameter("other", XmlDocumentNode.Parse("<o><x/><x>t</x></o>")));
        AssertSameXml("<r>2|<o><x/><x>t</x></o></r>", fromReadOnly);
        AssertSameXml(fromReadOnly, fromMutable);
    }

    public sealed class Extensions
    {
        public string Shout(string text) => text.ToUpperInvariant() + "!";

        public double Twice(double value) => value * 2;

        public bool IsLong(string text, double length) => text.Length > length;

        public string Join(string a, string b) => a + "+" + b;
    }

    [TestMethod]
    public void ExtensionObjects()
    {
        string xslt = Stylesheet("""
            <xsl:template match="/"><r><xsl:value-of select="e:Shout(//item[1])"/>|<xsl:value-of select="e:Twice(21)"/>|<xsl:value-of select="e:IsLong('abc', 2)"/>|<xsl:value-of select="e:Join('a', string(count(//item)))"/>|<xsl:value-of select="function-available('e:Shout')"/></r></xsl:template>
            """, " xmlns:e=\"urn:ext\" exclude-result-prefixes=\"e\"");
        var theirs = new XsltArgumentList();
        theirs.AddExtensionObject("urn:ext", new Extensions());
        string expected = Theirs(xslt, Input, theirs);
        AssertSameXml(expected, Ours(xslt, Input, new XsltArguments().AddExtensionObject("urn:ext", new Extensions())));
        Assert.AreEqual("<r>B!|42|true|a+2|true</r>", Strip(expected));

        var error = Assert.ThrowsExactly<XsltException>(() => Ours(xslt, Input));
        StringAssert.Contains(error.Message, "urn:ext");
    }

    private static string Strip(string xml) => System.Text.RegularExpressions.Regex.Replace(xml, @"^<\?xml[^>]*\?>", string.Empty);

    [TestMethod]
    public void Messages()
    {
        string xslt = Stylesheet("""
            <xsl:template match="item"><xsl:message>item <xsl:value-of select="@n"/></xsl:message></xsl:template>
            <xsl:template match="/"><r><xsl:apply-templates select="//item"/><xsl:if test="count(//item) &gt; 5"><xsl:message terminate="yes">too many</xsl:message></xsl:if></r></xsl:template>
            """);
        var messages = new List<string>();
        Ours(xslt, Input, new XsltArguments { OnMessage = messages.Add });
        CollectionAssert.AreEqual(new[] { "item 2", "item 1" }, messages);

        string stop = Stylesheet("<xsl:template match=\"/\"><xsl:message terminate=\"yes\">stop <b/></xsl:message></xsl:template>");
        var error = Assert.ThrowsExactly<XsltException>(() => Ours(stop, Input));
        StringAssert.Contains(error.Message, "stop <b />");
    }

    [TestMethod]
    public void TextOutput()
    {
        string xslt = Stylesheet("""
            <xsl:output method="text"/>
            <xsl:template match="item"><xsl:value-of select="@n"/>: <xsl:value-of select="."/> &amp; &lt;more&gt;<xsl:text>&#10;</xsl:text></xsl:template>
            """);
        CompareText(xslt, Input);
    }

    [TestMethod]
    public void HtmlOutput()
    {
        string xslt = Stylesheet("""
            <xsl:output method="html" indent="no"/>
            <xsl:template match="/"><html><body><p class="x &amp; y">a &lt; b</p><br/><input type="checkbox" checked="checked"/><script>if (a &lt; b) {}</script><img src="pic.png" alt="&quot;q&quot;"/></body></html></xsl:template>
            """);
        CompareText(xslt, Input);
    }

    [TestMethod]
    public void XmlOutputSettings()
    {
        string xslt = Stylesheet("""
            <xsl:output omit-xml-declaration="yes" cdata-section-elements="code" doctype-system="doc.dtd"/>
            <xsl:template match="/"><doc><code>if (a &lt; b &amp;&amp; c) ]]&gt; end</code><plain>a &lt; b</plain></doc></xsl:template>
            """);
        string ours = Ours(xslt, Input);
        Assert.AreEqual("<!DOCTYPE doc SYSTEM \"doc.dtd\"><doc><code><![CDATA[if (a < b && c) ]]]]><![CDATA[> end]]></code><plain>a &lt; b</plain></doc>", ours);
        AssertSameXml(Theirs(xslt, Input), ours);
    }

    [TestMethod]
    public void SimplifiedStylesheet()
    {
        string xslt = "<out xsl:version=\"1.0\" xmlns:xsl=\"http://www.w3.org/1999/XSL/Transform\"><xsl:for-each select=\"//item\"><i><xsl:value-of select=\".\"/></i></xsl:for-each></out>";
        Compare(xslt, Input);
    }

    [TestMethod]
    public void StreamsWritersAndDocuments()
    {
        string xslt = Stylesheet("<xsl:output encoding=\"iso-8859-1\"/><xsl:template match=\"/\"><r>é€<xsl:value-of select=\"count(//item)\"/></r></xsl:template>");
        XsltStylesheet stylesheet = XsltStylesheet.Load(xslt);
        using StxDocument input = StxDocument.Parse(Input);

        using var stream = new MemoryStream();
        stylesheet.Transform(input, stream);
        string latin1 = Encoding.Latin1.GetString(stream.ToArray());
        Assert.AreEqual("<?xml version=\"1.0\" encoding=\"iso-8859-1\"?><r>é&#8364;2</r>", latin1);

        XmlDocumentNode document = stylesheet.TransformToDocument(input);
        Assert.AreEqual("2", document.DocumentElement!.GetText().Substring(2));

        var buffer = new System.Buffers.ArrayBufferWriter<byte>();
        using (var writer = new Utf8XmlWriter(buffer))
        {
            stylesheet.Transform(input, writer);
        }

        StringAssert.Contains(Encoding.UTF8.GetString(buffer.WrittenSpan), "<r>é€2</r>");

        XsltStylesheet fragment = XsltStylesheet.Load(Stylesheet("<xsl:template match=\"/\"><a/><b/></xsl:template>"));
        Assert.ThrowsExactly<XsltException>(() => fragment.TransformToDocument(input));
    }

    [TestMethod]
    public void ErrorsAreReportedWithTheirLine()
    {
        var undefined = Assert.ThrowsExactly<XsltException>(() => XsltStylesheet.Load(Stylesheet("\n<xsl:template match=\"/\"><xsl:value-of select=\"$nope\"/></xsl:template>")));
        StringAssert.Contains(undefined.Message, "nope");
        Assert.AreEqual(1L, undefined.LineNumber);

        Assert.ThrowsExactly<XsltException>(() => XsltStylesheet.Load(Stylesheet("<xsl:template match=\"/\"><xsl:call-template name=\"missing\"/></xsl:template>")));
        Assert.ThrowsExactly<XsltException>(() => XsltStylesheet.Load(Stylesheet("<xsl:template match=\"a[\"/>")));
        Assert.ThrowsExactly<XsltException>(() => XsltStylesheet.Load(Stylesheet("<xsl:template match=\"/\"><xsl:bogus/></xsl:template>")));
        Assert.ThrowsExactly<XsltException>(() => XsltStylesheet.Load("<notxsl/>"));
    }

    [TestMethod]
    public void ForwardsCompatibleStylesheetsUseFallback()
    {
        string xslt = """
            <xsl:stylesheet version="3.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform">
              <xsl:template match="/"><r><xsl:future-thing><xsl:fallback>fallback</xsl:fallback></xsl:future-thing></r></xsl:template>
            </xsl:stylesheet>
            """;
        AssertSameXml("<r>fallback</r>", Ours(xslt, Input));
    }

    /// <summary>case-order (XslCompiledTransform throws IndexOutOfRangeException in XmlCollation.CreateSortKey for it on .NET 10/11).</summary>
    [TestMethod]
    public void CaseOrder()
    {
        const string words = "<w><i>b</i><i>a</i><i>B</i><i>A</i><i>ab</i><i>Ab</i></w>";
        string Sorted(string caseOrder) => Ours(
            Stylesheet($"<xsl:output method=\"text\"/><xsl:template match=\"/\"><xsl:for-each select=\"//i\"><xsl:sort select=\".\" case-order=\"{caseOrder}\"/><xsl:value-of select=\".\"/>,</xsl:for-each></xsl:template>"),
            words);

        Assert.AreEqual("A,a,Ab,ab,B,b,", Sorted("upper-first"));
        Assert.AreEqual("a,A,ab,Ab,b,B,", Sorted("lower-first"));
    }

    [TestMethod]
    public void DeepRecursionIsAnError()
    {
        string xslt = Stylesheet("<xsl:template match=\"/\" name=\"loop\"><xsl:call-template name=\"loop\"/></xsl:template>");
        XsltStylesheet stylesheet = XsltStylesheet.Load(xslt, new XsltOptions { MaxDepth = 200 });
        using StxDocument input = StxDocument.Parse(Input);
        var error = Assert.ThrowsExactly<XsltException>(() => stylesheet.TransformToString(input));
        StringAssert.Contains(error.Message, "200");
    }

    [TestMethod]
    public void StylesheetsRunOnSeveralThreads()
    {
        string xslt = Stylesheet("<xsl:key name=\"k\" match=\"item\" use=\"@n\"/><xsl:template match=\"/\"><r><xsl:value-of select=\"key('k', '1')\"/><xsl:value-of select=\"count(//item)\"/></r></xsl:template>");
        XsltStylesheet stylesheet = XsltStylesheet.Load(xslt);
        Parallel.For(0, 64, _ =>
        {
            using StxDocument input = StxDocument.Parse(Input);
            Assert.AreEqual("<?xml version=\"1.0\" encoding=\"utf-16\"?><r>a2</r>", stylesheet.TransformToString(input));
        });
    }
}
