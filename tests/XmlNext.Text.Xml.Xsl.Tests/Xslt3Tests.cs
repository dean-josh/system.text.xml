using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using static XmlNext.Text.Xml.Xsl.Tests.XsltHelpers;

namespace XmlNext.Text.Xml.Xsl.Tests;

/// <summary>XSLT 2.0/3.0 stylesheets (on the XPath 3.1 engine): expected results from the XSLT 3.0 recommendation.</summary>
[TestClass]
public class Xslt3Tests
{
    private const string Items = "<items><i c=\"a\" n=\"3\">x</i><i c=\"b\" n=\"1\">y</i><i c=\"a\" n=\"2\">z</i></items>";

    private static string Sheet(string body, string extra = "") =>
        "<xsl:stylesheet version=\"3.0\" xmlns:xsl=\"http://www.w3.org/1999/XSL/Transform\" xmlns:xs=\"http://www.w3.org/2001/XMLSchema\" " +
        "xmlns:f=\"urn:f\" exclude-result-prefixes=\"xs f\"" + extra + ">" + body + "</xsl:stylesheet>";

    private static string Run(string body, string input = "<doc/>", XsltArguments? arguments = null, Files? files = null) =>
        Ours(Sheet(body), input, arguments, files, documentFunction: files is not null);

    private static void Check(string expected, string body, string input = "<doc/>") => AssertSameXml(expected, Run(body, input));

    private static string Text(string body, string input = "<doc/>") => Run("<xsl:output method=\"text\"/>" + body, input);

    [TestMethod]
    public void FunctionsWithTypes()
    {
        Check("<r>49 120</r>",
            "<xsl:function name=\"f:square\" as=\"xs:integer\"><xsl:param name=\"n\" as=\"xs:integer\"/><xsl:sequence select=\"$n * $n\"/></xsl:function>" +
            "<xsl:function name=\"f:fact\" as=\"xs:integer\"><xsl:param name=\"n\" as=\"xs:integer\"/>" +
            "<xsl:sequence select=\"if ($n le 1) then 1 else $n * f:fact($n - 1)\"/></xsl:function>" +
            "<xsl:template match=\"/\"><r><xsl:value-of select=\"f:square(7), f:fact(5)\"/></r></xsl:template>");

        // The function conversion rules: an untyped attribute becomes the declared xs:integer.
        Check("<r>4</r>",
            "<xsl:function name=\"f:twice\"><xsl:param name=\"n\" as=\"xs:integer\"/><xsl:sequence select=\"$n * 2\"/></xsl:function>" +
            "<xsl:template match=\"/\"><r><xsl:value-of select=\"f:twice(/doc/@n)\"/></r></xsl:template>", "<doc n=\"2\"/>");
    }

    [TestMethod]
    public void FunctionsCanReturnNodes()
    {
        Check("<r x=\"1\"><b>t</b></r>",
            "<xsl:function name=\"f:attr\"><xsl:attribute name=\"x\" select=\"1\"/></xsl:function>" +
            "<xsl:function name=\"f:element\" as=\"element()\"><b>t</b></xsl:function>" +
            "<xsl:template match=\"/\"><r><xsl:sequence select=\"f:attr(), f:element()\"/></r></xsl:template>");
        Check("<r>true</r>",
            "<xsl:function name=\"f:element\" as=\"element()\"><b>t</b></xsl:function>" +
            "<xsl:template match=\"/\"><r><xsl:value-of select=\"f:element() instance of element(b)\"/></r></xsl:template>");
    }

    [TestMethod]
    public void GroupBy()
    {
        Check("<r><g k=\"a\" n=\"2\">xz</g><g k=\"b\" n=\"1\">y</g></r>",
            "<xsl:template match=\"/\"><r><xsl:for-each-group select=\"//i\" group-by=\"@c\">" +
            "<g k=\"{current-grouping-key()}\" n=\"{count(current-group())}\"><xsl:value-of select=\"current-group()\" separator=\"\"/></g>" +
            "</xsl:for-each-group></r></xsl:template>", Items);

        // Groups sorted by size, descending.
        Check("<r><g k=\"a\"/><g k=\"b\"/></r>",
            "<xsl:template match=\"/\"><r><xsl:for-each-group select=\"//i\" group-by=\"@c\"><xsl:sort select=\"count(current-group())\" order=\"descending\"/>" +
            "<g k=\"{current-grouping-key()}\"/></xsl:for-each-group></r></xsl:template>", Items);
    }

    [TestMethod]
    public void GroupAdjacentAndStartingWith()
    {
        Check("<r><run>1 1</run><run>2</run><run>1</run></r>",
            "<xsl:template match=\"/\"><r><xsl:for-each-group select=\"(1, 1, 2, 1)\" group-adjacent=\".\"><run><xsl:value-of select=\"current-group()\"/></run></xsl:for-each-group></r></xsl:template>");

        Check("<r><section title=\"A\"><p>1</p><p>2</p></section><section title=\"B\"><p>3</p></section></r>",
            "<xsl:template match=\"/\"><r><xsl:for-each-group select=\"body/*\" group-starting-with=\"h\">" +
            "<section title=\"{.}\"><xsl:copy-of select=\"current-group()[not(self::h)]\"/></section></xsl:for-each-group></r></xsl:template>",
            "<body><h>A</h><p>1</p><p>2</p><h>B</h><p>3</p></body>");

        Check("<r><line>a b</line><line>c</line></r>",
            "<xsl:template match=\"/\"><r><xsl:for-each-group select=\"t/*\" group-ending-with=\"br\">" +
            "<line><xsl:value-of select=\"current-group()[not(self::br)]\"/></line></xsl:for-each-group></r></xsl:template>",
            "<t><w>a</w><w>b</w><br/><w>c</w></t>");
    }

    [TestMethod]
    public void AnalyzeString()
    {
        Check("<r><d y=\"2024\" m=\"03\"/>, <d y=\"1999\" m=\"12\"/>.</r>",
            "<xsl:template match=\"/\"><r><xsl:analyze-string select=\"'2024-03, 1999-12.'\" regex=\"(\\d{{4}})-(\\d{{2}})\">" +
            "<xsl:matching-substring><d y=\"{regex-group(1)}\" m=\"{regex-group(2)}\"/></xsl:matching-substring>" +
            "<xsl:non-matching-substring><xsl:value-of select=\".\"/></xsl:non-matching-substring></xsl:analyze-string></r></xsl:template>");
    }

    [TestMethod]
    public void SequencesAndVariables()
    {
        Check("<r>1 2 3|6|x|3</r>",
            "<xsl:template match=\"/\"><xsl:variable name=\"v\" as=\"xs:integer*\" select=\"1 to 3\"/>" +
            "<xsl:variable name=\"tree\"><a><b>x</b></a></xsl:variable>" +
            "<xsl:variable name=\"seq\" as=\"element()*\"><a/><b/><c/></xsl:variable>" +
            "<r><xsl:sequence select=\"$v\"/>|<xsl:value-of select=\"sum($v)\"/>|<xsl:value-of select=\"$tree/a/b\"/>|<xsl:value-of select=\"count($seq)\"/></r></xsl:template>");

        Check("<r>a-b-c</r>", "<xsl:template match=\"/\"><r><xsl:value-of select=\"'a', 'b', 'c'\" separator=\"-\"/></r></xsl:template>");
        Check("<r>1 2</r>", "<xsl:template match=\"/\"><r><xsl:sequence select=\"1, 2\"/></r></xsl:template>");
        Check("<r>2</r>", "<xsl:template match=\"/\"><r><xsl:variable name=\"m\" select=\"map{'a': [1, 2]}\"/><xsl:value-of select=\"$m?a?2\"/></r></xsl:template>");
    }

    [TestMethod]
    public void PatternsAndPriorities()
    {
        const string input = "<doc><a x=\"1\"><b>1</b></a><a><b>2</b></a><c id=\"k\">3</c></doc>";
        Check("<r><first/><b2/><c/><id/></r>",
            "<xsl:template match=\"/\"><r><xsl:apply-templates select=\"//a/b, //c, //@id\"/></r></xsl:template>" +
            "<xsl:template match=\"a[@x='1']/b\"><first/></xsl:template>" +
            "<xsl:template match=\"b\"><b2/></xsl:template>" +
            "<xsl:template match=\"//c\"><c/></xsl:template>" +
            "<xsl:template match=\"@id\"><id/></xsl:template>", input);

        // Equal priority: the later rule wins.
        Check("<r>second</r>",
            "<xsl:template match=\"/\"><r><xsl:apply-templates select=\"//c\"/></r></xsl:template>" +
            "<xsl:template match=\"c\">first</xsl:template><xsl:template match=\"c\">second</xsl:template>", input);
    }

    [TestMethod]
    public void NextMatchAndTunnelParameters()
    {
        Check("<r><outer><inner>1</inner></outer></r>",
            "<xsl:template match=\"/\"><r><xsl:apply-templates select=\"doc\"/></r></xsl:template>" +
            "<xsl:template match=\"doc\" priority=\"2\"><outer><xsl:next-match/></outer></xsl:template>" +
            "<xsl:template match=\"doc\"><inner>1</inner></xsl:template>");

        Check("<r>deep</r>",
            "<xsl:template match=\"/\"><r><xsl:apply-templates select=\"doc\"><xsl:with-param name=\"t\" select=\"'deep'\" tunnel=\"yes\"/></xsl:apply-templates></r></xsl:template>" +
            "<xsl:template match=\"doc\"><xsl:apply-templates select=\"a\"/></xsl:template>" +
            "<xsl:template match=\"a\"><xsl:param name=\"t\" tunnel=\"yes\"/><xsl:value-of select=\"$t\"/></xsl:template>", "<doc><a/></doc>");
    }

    [TestMethod]
    public void ModesOnNoMatch()
    {
        Check("<doc><a>1</a><b>changed</b></doc>",
            "<xsl:mode on-no-match=\"shallow-copy\"/><xsl:template match=\"b\"><b>changed</b></xsl:template>", "<doc><a>1</a><b>2</b></doc>");
        Check("<r>1</r>",
            "<xsl:mode name=\"m\" on-no-match=\"deep-skip\"/><xsl:template match=\"/\"><r><xsl:apply-templates select=\"doc\" mode=\"m\"/><xsl:apply-templates select=\"doc/a\"/></r></xsl:template>",
            "<doc><a>1</a></doc>");
    }

    [TestMethod]
    public void SortsAndParameters()
    {
        Check("<r>3,2,1,</r>",
            "<xsl:template match=\"/\"><r><xsl:apply-templates select=\"//i\" mode=\"n\"><xsl:sort select=\"@n\" data-type=\"number\" order=\"descending\"/><xsl:with-param name=\"sep\" select=\"','\"/></xsl:apply-templates></r></xsl:template>" +
            "<xsl:template match=\"i\" mode=\"n\"><xsl:param name=\"sep\" as=\"xs:string\"/><xsl:value-of select=\"@n\"/><xsl:value-of select=\"$sep\"/></xsl:template>", Items);
        Check("<r>1 2 3</r>", "<xsl:template match=\"/\"><r><xsl:perform-sort select=\"(3, 1, 2)\"><xsl:sort select=\".\"/></xsl:perform-sort></r></xsl:template>");
    }

    [TestMethod]
    public void KeysNumbersAndFormats()
    {
        Check("<r>y</r>",
            "<xsl:key name=\"byC\" match=\"i\" use=\"@c\"/><xsl:template match=\"/\"><r><xsl:value-of select=\"key('byC', 'b')\"/></r></xsl:template>", Items);
        Check("<r>iv 1,234.5 1.234,50</r>",
            "<xsl:decimal-format name=\"de\" decimal-separator=\",\" grouping-separator=\".\"/>" +
            "<xsl:template match=\"/\"><r><xsl:number value=\"4\" format=\"i\"/><xsl:text> </xsl:text><xsl:value-of select=\"format-number(1234.5, '#,##0.0')\"/>" +
            "<xsl:text> </xsl:text><xsl:value-of select=\"format-number(1234.5, '#.##0,00', 'de')\"/></r></xsl:template>");
        Check("<r>1.2.2</r>",
            "<xsl:template match=\"/\"><r><xsl:apply-templates select=\"(//c)[last()]\"/></r></xsl:template>" +
            "<xsl:template match=\"c\"><xsl:number level=\"multiple\" count=\"s|c\" format=\"1.1\"/></xsl:template>",
            "<doc><s><s/><s><c/><c/></s></s></doc>");
    }

    [TestMethod]
    public void ConstructedNodes()
    {
        Check("<r><p:x xmlns:p=\"urn:p\" a=\"1\"/><!--c--><?pi d?>t</r>",
            "<xsl:template match=\"/\"><r><xsl:element name=\"p:x\" namespace=\"urn:p\"><xsl:attribute name=\"a\">1</xsl:attribute></xsl:element>" +
            "<xsl:comment>c</xsl:comment><xsl:processing-instruction name=\"pi\">d</xsl:processing-instruction><xsl:text>t</xsl:text></r></xsl:template>");
        Check("<doc><a>1</a></doc>", "<xsl:template match=\"/\"><xsl:copy-of select=\"doc\"/></xsl:template>", "<doc><a>1</a></doc>");
        Check("<doc kind=\"copy\"/>", "<xsl:template match=\"doc\"><xsl:copy><xsl:attribute name=\"kind\">copy</xsl:attribute></xsl:copy></xsl:template>");
    }

    [TestMethod]
    public void GlobalsAndArguments()
    {
        var arguments = new XsltArguments().AddParameter("p", 5);
        AssertSameXml("<r>10 2</r>", Run(
            "<xsl:param name=\"p\" as=\"xs:integer\" select=\"1\"/><xsl:variable name=\"twice\" select=\"$p * 2\"/><xsl:variable name=\"count\" select=\"count(//i)\"/>" +
            "<xsl:template match=\"/\"><r><xsl:value-of select=\"$twice, $count\"/></r></xsl:template>", "<x><i/><i/></x>", arguments));
    }

    [TestMethod]
    public void DocumentsAndSecondaryResults()
    {
        var files = new Files { ["http://example.org/xsl/other.xml"] = "<o>other</o>" };
        AssertSameXml("<r>other true false</r>", Run(
            "<xsl:template match=\"/\"><r><xsl:value-of select=\"doc('other.xml')/o, doc-available('other.xml'), doc-available('missing.xml')\"/></r></xsl:template>", files: files));

        var written = new Dictionary<string, MemoryStream>();
        var arguments = new XsltArguments { OpenResultDocument = href => written[href] = new KeepOpenStream() };
        string main = Run("<xsl:template match=\"/\"><main/><xsl:result-document href=\"a.xml\" method=\"xml\" omit-xml-declaration=\"yes\"><side>1</side></xsl:result-document></xsl:template>", arguments: arguments);
        AssertSameXml("<main/>", main);
        Assert.AreEqual("<side>1</side>", Encoding.UTF8.GetString(written["a.xml"].ToArray()).Trim().TrimStart('﻿'));
    }

    private sealed class KeepOpenStream : MemoryStream
    {
        protected override void Dispose(bool disposing)
        {
            // Keep the bytes readable after the transformation disposes the stream.
        }
    }

    [TestMethod]
    public void CharacterMaps()
    {
        Assert.AreEqual("<r><![a]></r>", Run(
            "<xsl:output omit-xml-declaration=\"yes\" use-character-maps=\"m\"/><xsl:character-map name=\"m\"><xsl:output-character character=\"«\" string=\"&lt;![\"/>" +
            "<xsl:output-character character=\"»\" string=\"]&gt;\"/></xsl:character-map>" +
            "<xsl:template match=\"/\"><r>«a»</r></xsl:template>").Trim());
    }

    [TestMethod]
    public void TextOutputAndMessages()
    {
        Assert.AreEqual("a,b", Text("<xsl:template match=\"/\"><xsl:value-of select=\"tokenize('a b')\" separator=\",\"/></xsl:template>"));

        var messages = new List<string>();
        var arguments = new XsltArguments { OnMessage = messages.Add };
        Run("<xsl:template match=\"/\"><xsl:message select=\"'hello', 1\"/><r/></xsl:template>", arguments: arguments);
        CollectionAssert.AreEqual(new[] { "hello 1" }, messages);

        var stop = Assert.ThrowsExactly<XsltException>(() => Run("<xsl:template match=\"/\"><xsl:message terminate=\"yes\" error-code=\"f:E1\">stop</xsl:message></xsl:template>"));
        Assert.AreEqual("Q{urn:f}E1", stop.ErrorCode);
    }

    [TestMethod]
    public void Errors()
    {
        XsltException Fails(string body) => Assert.ThrowsExactly<XsltException>(() => Run(body));

        Assert.AreEqual("XPTY0004", Fails(
            "<xsl:function name=\"f:n\" as=\"xs:integer\"><xsl:sequence select=\"'x'\"/></xsl:function><xsl:template match=\"/\"><r><xsl:value-of select=\"f:n()\"/></r></xsl:template>").ErrorCode);
        Assert.AreEqual("XTSE0690", Assert.ThrowsExactly<XsltException>(() => XsltStylesheet.Load(Sheet(
            "<xsl:template match=\"/\"><xsl:call-template name=\"t\"/></xsl:template><xsl:template name=\"t\"><xsl:param name=\"p\" required=\"yes\"/></xsl:template>"))).ErrorCode);
        Assert.AreEqual("XTDE0700", Fails(
            "<xsl:template match=\"/\"><xsl:apply-templates select=\"doc\"/></xsl:template><xsl:template match=\"doc\"><xsl:param name=\"p\" required=\"yes\"/></xsl:template>").ErrorCode);
        Assert.AreEqual("XTTE0570", Fails(
            "<xsl:template match=\"/\"><xsl:variable name=\"v\" as=\"xs:integer\" select=\"'x'\"/><xsl:value-of select=\"$v\"/></xsl:template>").ErrorCode);
        // A function in a non-reserved namespace may be an extension function: its absence is an error only when it is called.
        Assert.AreEqual("XPST0017", Fails("<xsl:template match=\"/\"><xsl:value-of select=\"f:missing()\"/></xsl:template>").ErrorCode);
        Assert.AreEqual("XPST0017", Assert.ThrowsExactly<XsltException>(() => XsltStylesheet.Load(Sheet("<xsl:template match=\"/\"><xsl:value-of select=\"fn:missing()\"/></xsl:template>", " xmlns:fn=\"http://www.w3.org/2005/xpath-functions\""))).ErrorCode);
        Assert.AreEqual("XTSE0010", Assert.ThrowsExactly<XsltException>(() => XsltStylesheet.Load(Sheet("<xsl:template match=\"/\"><xsl:bogus/></xsl:template>"))).ErrorCode);
        Assert.AreEqual("XTDE1150", Fails("<xsl:template match=\"/\"><xsl:analyze-string select=\"'a'\" regex=\"x*\"><xsl:matching-substring/></xsl:analyze-string></xsl:template>").ErrorCode);
        Assert.AreEqual("XTDE0640", Fails("<xsl:variable name=\"a\" select=\"$b\"/><xsl:variable name=\"b\" select=\"$a\"/><xsl:template match=\"/\"><xsl:value-of select=\"$a\"/></xsl:template>").ErrorCode);
    }

    [TestMethod]
    public void ClosuresKeepTheVariablesTheyUse()
    {
        // The function item outlives the template that made it, and is called inside a stylesheet function.
        Check("<r>12 30</r>",
            "<xsl:function name=\"f:apply\"><xsl:param name=\"g\"/><xsl:param name=\"x\"/><xsl:variable name=\"factor\" select=\"100\"/><xsl:sequence select=\"$g($x)\"/></xsl:function>" +
            "<xsl:variable name=\"scale\" select=\"10\"/>" +
            "<xsl:template match=\"/\"><xsl:variable name=\"factor\" select=\"3\"/><r><xsl:value-of select=\"f:apply(function($n) { $n * $factor }, 4), f:apply(function($n) { $n * $scale }, 3)\"/></r></xsl:template>");
    }

    [TestMethod]
    public void Version1StylesheetsKeepTheXPath1Engine()
    {
        // In XSLT 1.0, 1 div 0 is Infinity and an integer prints without a type; the node-set's first node is its string.
        Assert.AreEqual("Infinity|x", Ours(
            "<xsl:stylesheet version=\"1.0\" xmlns:xsl=\"http://www.w3.org/1999/XSL/Transform\"><xsl:output method=\"text\"/>" +
            "<xsl:template match=\"/\"><xsl:value-of select=\"1 div 0\"/>|<xsl:value-of select=\"//i\"/></xsl:template></xsl:stylesheet>", Items));
        Assert.AreEqual("x y z", Text("<xsl:template match=\"/\"><xsl:value-of select=\"//i\"/></xsl:template>", Items));
    }
}
