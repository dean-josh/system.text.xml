using Microsoft.VisualStudio.TestTools.UnitTesting;
using static XmlNext.Text.Xml.Xsl.Tests.XsltHelpers;

namespace XmlNext.Text.Xml.Xsl.Tests;

/// <summary>XSLT 3.0 data instructions: xsl:map, the json and adaptive output methods, accumulators, xsl:merge, xsl:source-document.</summary>
[TestClass]
public class Xslt3DataTests
{
    private const string Items = "<items><i c=\"a\" n=\"3\">x</i><i c=\"b\" n=\"1\">y</i><i c=\"a\" n=\"2\">z</i></items>";

    private static string Run(string body, string input = Items, Files? files = null) => Ours(
        "<xsl:stylesheet version=\"3.0\" xmlns:xsl=\"http://www.w3.org/1999/XSL/Transform\" xmlns:xs=\"http://www.w3.org/2001/XMLSchema\" " +
        "xmlns:map=\"http://www.w3.org/2005/xpath-functions/map\" exclude-result-prefixes=\"xs map\">" +
        body + "</xsl:stylesheet>", input, files: files, documentFunction: files is not null);

    private static void Check(string expected, string body, string input = Items, Files? files = null) => AssertSameXml(expected, Run(body, input, files));

    [TestMethod]
    public void MapAndMapEntry()
    {
        Check("<r>4 1 3</r>",
            "<xsl:template match=\"/\" expand-text=\"yes\"><xsl:variable name=\"m\" as=\"map(*)\"><xsl:map><xsl:map-entry key=\"'a'\" select=\"1\"/>" +
            "<xsl:for-each select=\"//i\"><xsl:map-entry key=\"string(.)\" select=\"xs:integer(@n)\"/></xsl:for-each></xsl:map></xsl:variable>" +
            "<r>{map:size($m)} {$m?y} {$m?x}</r></xsl:template>");

        // The content of xsl:map-entry is a sequence, not a tree.
        Check("<r>2</r>",
            "<xsl:template match=\"/\" expand-text=\"yes\"><xsl:variable name=\"m\" as=\"map(*)\"><xsl:map><xsl:map-entry key=\"'k'\"><xsl:sequence select=\"1, 2\"/></xsl:map-entry></xsl:map></xsl:variable>" +
            "<r>{count($m?k)}</r></xsl:template>");

        var duplicate = Assert.ThrowsExactly<XsltException>(() => Run(
            "<xsl:template match=\"/\"><xsl:variable name=\"m\" as=\"map(*)\"><xsl:map><xsl:map-entry key=\"'a'\" select=\"1\"/><xsl:map-entry key=\"'a'\" select=\"2\"/></xsl:map></xsl:variable>" +
            "<r><xsl:value-of select=\"map:size($m)\"/></r></xsl:template>"));
        Assert.AreEqual("XTDE3365", duplicate.ErrorCode);
    }

    [TestMethod]
    public void JsonOutput()
    {
        Assert.AreEqual("{\"n\":3}", Run(
            "<xsl:output method=\"json\"/><xsl:template match=\"/\"><xsl:sequence select=\"map{'n': count(//i)}\"/></xsl:template>"));
        Assert.AreEqual("[\"x\",\"y\",\"z\"]", Run(
            "<xsl:output method=\"json\"/><xsl:template match=\"/\"><xsl:sequence select=\"array{//i ! string()}\"/></xsl:template>"));

        string adaptive = Run("<xsl:output method=\"adaptive\"/><xsl:template match=\"/\"><xsl:sequence select=\"1, 'a'\"/></xsl:template>");
        StringAssert.Contains(adaptive, "\"a\"");

        XsltStylesheet json = XsltStylesheet.Load(
            "<xsl:stylesheet version=\"3.0\" xmlns:xsl=\"http://www.w3.org/1999/XSL/Transform\"><xsl:output method=\"json\"/>" +
            "<xsl:template match=\"/\"><xsl:sequence select=\"1\"/></xsl:template></xsl:stylesheet>");
        Assert.AreEqual(XsltOutputMethod.Json, json.OutputSettings.Method);
        using XmlDocument input = XmlDocument.Parse(Items);
        var noTree = Assert.ThrowsExactly<XsltException>(() => json.TransformToDocument(input));
        Assert.AreEqual("SENR0001", noTree.ErrorCode);
    }

    [TestMethod]
    public void Accumulators()
    {
        Check("<r><v>1</v><v>2</v><v>3</v><t>3</t></r>",
            "<xsl:accumulator name=\"count\" initial-value=\"0\" as=\"xs:integer\"><xsl:accumulator-rule match=\"i\" select=\"$value + 1\"/></xsl:accumulator>" +
            "<xsl:template match=\"/\" expand-text=\"yes\"><r><xsl:for-each select=\"//i\"><v>{accumulator-before('count')}</v></xsl:for-each>" +
            "<t>{accumulator-after('count')}</t></r></xsl:template>");

        // Start and end phases: the depth before and after each element.
        Check("<r><v>2-1</v><v>2-1</v><v>2-1</v></r>",
            "<xsl:accumulator name=\"depth\" initial-value=\"0\"><xsl:accumulator-rule match=\"*\" select=\"$value + 1\"/>" +
            "<xsl:accumulator-rule match=\"*\" phase=\"end\" select=\"$value - 1\"/></xsl:accumulator>" +
            "<xsl:template match=\"/\" expand-text=\"yes\"><r><xsl:for-each select=\"//i\"><v>{accumulator-before('depth')}-{accumulator-after('depth')}</v></xsl:for-each></r></xsl:template>");

        // Of several matching rules the last wins (priorities play no part); the initial value has the root as focus.
        Check("<r>10</r>",
            "<xsl:accumulator name=\"a\" initial-value=\"0\"><xsl:accumulator-rule match=\"i\" select=\"$value + 4\"/>" +
            "<xsl:accumulator-rule match=\"i[@c = 'a']\" select=\"$value + 3\"/></xsl:accumulator>" +
            "<xsl:template match=\"/\" expand-text=\"yes\"><r>{accumulator-after('a')}</r></xsl:template>");
        Check("<r>3</r>",
            "<xsl:accumulator name=\"n\" initial-value=\"let $c := count(//i) return $c\"/>" +
            "<xsl:template match=\"/\" expand-text=\"yes\"><r>{accumulator-before('n')}</r></xsl:template>");

        var recursive = Assert.ThrowsExactly<XsltException>(() => Run(
            "<xsl:accumulator name=\"r\" initial-value=\"0\"><xsl:accumulator-rule match=\"i\" select=\"accumulator-before('r') + 1\"/></xsl:accumulator>" +
            "<xsl:template match=\"/\"><r><xsl:value-of select=\"accumulator-after('r')\"/></r></xsl:template>"));
        Assert.AreEqual("XTDE3400", recursive.ErrorCode);
    }

    [TestMethod]
    public void Merge()
    {
        Check("<r><k n=\"1\">y</k><k n=\"2\">z</k><k n=\"3\">x</k></r>",
            "<xsl:template match=\"/\" expand-text=\"yes\"><r><xsl:merge>" +
            "<xsl:merge-source name=\"a\" select=\"//i[@c = 'a']\" sort-before-merge=\"yes\"><xsl:merge-key select=\"xs:integer(@n)\"/></xsl:merge-source>" +
            "<xsl:merge-source name=\"b\" select=\"//i[@c = 'b']\"><xsl:merge-key select=\"xs:integer(@n)\"/></xsl:merge-source>" +
            "<xsl:merge-action><k n=\"{current-merge-key()}\">{current-merge-group()}</k></xsl:merge-action></xsl:merge></r></xsl:template>");

        Check("<r><g k=\"1\" a=\"1\" b=\"1\"/><g k=\"2\" a=\"0\" b=\"1\"/><g k=\"3\" a=\"1\" b=\"0\"/></r>",
            "<xsl:template match=\"/\"><r><xsl:merge>" +
            "<xsl:merge-source name=\"a\" select=\"//a\"><xsl:merge-key select=\"xs:integer(@k)\"/></xsl:merge-source>" +
            "<xsl:merge-source name=\"b\" select=\"//b\"><xsl:merge-key select=\"xs:integer(@k)\"/></xsl:merge-source>" +
            "<xsl:merge-action><g k=\"{current-merge-key()}\" a=\"{count(current-merge-group('a'))}\" b=\"{count(current-merge-group('b'))}\"/></xsl:merge-action>" +
            "</xsl:merge></r></xsl:template>",
            "<d><a k=\"1\"/><a k=\"3\"/><b k=\"1\"/><b k=\"2\"/></d>");

        var unknown = Assert.ThrowsExactly<XsltException>(() => Run(
            "<xsl:template match=\"/\"><r><xsl:merge><xsl:merge-source name=\"a\" select=\"//i\"><xsl:merge-key select=\"string(.)\"/></xsl:merge-source>" +
            "<xsl:merge-action><xsl:value-of select=\"count(current-merge-group('z'))\"/></xsl:merge-action></xsl:merge></r></xsl:template>"));
        Assert.AreEqual("XTDE3490", unknown.ErrorCode);
    }

    [TestMethod]
    public void SourceDocument()
    {
        var files = new Files { ["http://example.org/xsl/other.xml"] = "<o><v>1</v><v>2</v></o>" };
        Check("<r>2</r>",
            "<xsl:template match=\"/\"><xsl:source-document href=\"other.xml\"><r><xsl:value-of select=\"count(/o/v)\"/></r></xsl:source-document></xsl:template>",
            files: files);

        var streaming = Assert.ThrowsExactly<XsltException>(() => Run(
            "<xsl:template match=\"/\"><xsl:source-document href=\"other.xml\" streamable=\"yes\"><r/></xsl:source-document></xsl:template>", files: files));
        Assert.AreEqual("XTSE3430", streaming.ErrorCode);
    }
}
