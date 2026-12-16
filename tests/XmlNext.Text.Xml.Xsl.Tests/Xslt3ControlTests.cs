using Microsoft.VisualStudio.TestTools.UnitTesting;
using static XmlNext.Text.Xml.Xsl.Tests.XsltHelpers;

namespace XmlNext.Text.Xml.Xsl.Tests;

/// <summary>XSLT 3.0 control instructions: text value templates, xsl:iterate, xsl:try, xsl:where-populated, xsl:on-empty, xsl:assert, xsl:evaluate.</summary>
[TestClass]
public class Xslt3ControlTests
{
    private const string Items = "<items><i c=\"a\" n=\"3\">x</i><i c=\"b\" n=\"1\">y</i><i c=\"a\" n=\"2\">z</i></items>";

    private static string Run(string body, string input = Items) => Ours(
        "<xsl:stylesheet version=\"3.0\" xmlns:xsl=\"http://www.w3.org/1999/XSL/Transform\" xmlns:xs=\"http://www.w3.org/2001/XMLSchema\" xmlns:err=\"http://www.w3.org/2005/xqt-errors\" exclude-result-prefixes=\"xs err\">" +
        body + "</xsl:stylesheet>", input);

    private static void Check(string expected, string body, string input = Items) => AssertSameXml(expected, Run(body, input));

    [TestMethod]
    public void TextValueTemplates()
    {
        Check("<r>3 items, first x; {a}; 1 2 3</r>",
            "<xsl:template match=\"/\" expand-text=\"yes\"><r>{count(//i)} items, first {//i[1]}; {{a}}; {1 to 3}</r></xsl:template>");
        Check("<r>2<s>{1+1}</s></r>",
            "<xsl:template match=\"/\"><r xsl:expand-text=\"yes\">{1+1}<s xsl:expand-text=\"no\">{1+1}</s></r></xsl:template>");
        Check("<r>a=x</r>", "<xsl:template match=\"/\" expand-text=\"yes\"><r><xsl:text>a={//i[1]}</xsl:text></r></xsl:template>");
    }

    [TestMethod]
    public void Iterate()
    {
        Check("<r><total>6</total></r>",
            "<xsl:template match=\"/\"><r><xsl:iterate select=\"//i\"><xsl:param name=\"total\" select=\"0\"/>" +
            "<xsl:on-completion><total><xsl:value-of select=\"$total\"/></total></xsl:on-completion>" +
            "<xsl:next-iteration><xsl:with-param name=\"total\" select=\"$total + @n\"/></xsl:next-iteration></xsl:iterate></r></xsl:template>");

        Check("<r><v>1</v><v>2</v><v>3</v>stop</r>",
            "<xsl:template match=\"/\"><r><xsl:iterate select=\"1 to 10\"><xsl:on-completion>never</xsl:on-completion>" +
            "<xsl:choose><xsl:when test=\". gt 3\"><xsl:break select=\"'stop'\"/></xsl:when><xsl:otherwise><v><xsl:value-of select=\".\"/></v></xsl:otherwise></xsl:choose>" +
            "</xsl:iterate></r></xsl:template>");
    }

    [TestMethod]
    public void TryAndCatch()
    {
        Check("<r>err:FOAR0001</r>",
            "<xsl:template match=\"/\" expand-text=\"yes\"><r><xsl:try select=\"1 div 0\"><xsl:catch>{$err:code}</xsl:catch></xsl:try></r></xsl:template>");
        Check("<r>any</r>",
            "<xsl:template match=\"/\"><r><xsl:try select=\"1 div 0\"><xsl:catch errors=\"err:XPTY0004\">type</xsl:catch><xsl:catch errors=\"*\">any</xsl:catch></xsl:try></r></xsl:template>");

        // The output of the failed part is discarded.
        Check("<r><caught>boom</caught></r>",
            "<xsl:template match=\"/\"><r><xsl:try><a/><xsl:sequence select=\"error(QName('urn:e', 'E1'), 'boom')\"/>" +
            "<xsl:catch><caught><xsl:value-of select=\"$err:description\"/></caught></xsl:catch></xsl:try></r></xsl:template>");

        Check("<r>urn:e</r>",
            "<xsl:template match=\"/\"><r><xsl:try select=\"error(QName('urn:e', 'e:E1'))\"><xsl:catch errors=\"Q{urn:e}E1\"><xsl:value-of select=\"namespace-uri-from-QName($err:code)\"/></xsl:catch></xsl:try></r></xsl:template>");

        var uncaught = Assert.ThrowsExactly<XsltException>(() => Run(
            "<xsl:template match=\"/\"><r><xsl:try select=\"1 div 0\"><xsl:catch errors=\"err:XPTY0004\">type</xsl:catch></xsl:try></r></xsl:template>"));
        Assert.AreEqual("FOAR0001", uncaught.ErrorCode);
    }

    [TestMethod]
    public void WherePopulatedAndOnEmpty()
    {
        Check("<r/>", "<xsl:template match=\"/\"><r><xsl:where-populated><list><xsl:copy-of select=\"//none\"/></list></xsl:where-populated></r></xsl:template>");
        Check("<r><list><i c=\"b\" n=\"1\">y</i></list></r>",
            "<xsl:template match=\"/\"><r><xsl:where-populated><list><xsl:copy-of select=\"//i[@c='b']\"/></list></xsl:where-populated></r></xsl:template>");

        Check("<r><empty/></r>", "<xsl:template match=\"/\"><r><xsl:copy-of select=\"//none\"/><xsl:on-empty><empty/></xsl:on-empty></r></xsl:template>");
        Check("<r><h/><i c=\"b\" n=\"1\">y</i></r>",
            "<xsl:template match=\"/\"><r><xsl:on-non-empty><h/></xsl:on-non-empty><xsl:copy-of select=\"//i[@c='b']\"/><xsl:on-empty><empty/></xsl:on-empty></r></xsl:template>");
        Check("<r/>", "<xsl:template match=\"/\"><r><xsl:on-non-empty><h/></xsl:on-non-empty><xsl:copy-of select=\"//none\"/></r></xsl:template>");

        // An element counts, even an empty one (only vacuous items do not).
        Check("<r><x/></r>", "<xsl:template match=\"/\"><r><x/><xsl:on-empty><empty/></xsl:on-empty></r></xsl:template>");
    }

    [TestMethod]
    public void AssertAndEvaluate()
    {
        var failed = Assert.ThrowsExactly<XsltException>(() => Run("<xsl:template match=\"/\"><xsl:assert test=\"count(//i) = 2\">three items</xsl:assert></xsl:template>"));
        Assert.AreEqual("XTMM9001", failed.ErrorCode);
        StringAssert.Contains(failed.Message, "three items");

        Check("<r>6</r>",
            "<xsl:template match=\"/\"><r><xsl:evaluate xpath=\"'count(//i) * $k'\" context-item=\".\"><xsl:with-param name=\"k\" select=\"2\"/></xsl:evaluate></r></xsl:template>");
    }
}
