using System.Collections.Generic;
using System.IO;
using XmlNext.Text.Xml.Nodes;
using XmlNext.Text.Xml.XPath;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using static XmlNext.Text.Xml.Xsl.Tests.XsltHelpers;

namespace XmlNext.Text.Xml.Xsl.Tests;

/// <summary>XSLT 3.0 follow-ups: merge focus, raw secondary results, xsl:evaluate with stylesheet functions, extension objects in 2.0+ stylesheets.</summary>
[TestClass]
public class Xslt3ExtensionTests
{
    private const string Items = "<items><i c=\"a\" n=\"3\">x</i><i c=\"b\" n=\"1\">y</i><i c=\"a\" n=\"2\">z</i></items>";

    private static string Sheet(string body, string extra = "") =>
        "<xsl:stylesheet version=\"3.0\" xmlns:xsl=\"http://www.w3.org/1999/XSL/Transform\" xmlns:xs=\"http://www.w3.org/2001/XMLSchema\" " +
        "xmlns:f=\"urn:f\" xmlns:e=\"urn:ext\" exclude-result-prefixes=\"xs f e\"" + extra + ">" + body + "</xsl:stylesheet>";

    private static string Run(string body, XsltArguments? arguments = null, string input = Items) => Ours(Sheet(body), input, arguments);

    private static void Check(string expected, string body, XsltArguments? arguments = null, string input = Items) => AssertSameXml(expected, Run(body, arguments, input));

    private sealed class KeepOpenStream : MemoryStream
    {
        protected override void Dispose(bool disposing)
        {
        }
    }

    [TestMethod]
    public void MergeActionFocus()
    {
        Check("<r><g p=\"1\" l=\"3\" c=\"y\"/><g p=\"2\" l=\"3\" c=\"z\"/><g p=\"3\" l=\"3\" c=\"x\"/></r>",
            "<xsl:template match=\"/\"><r><xsl:merge><xsl:merge-source select=\"//i\" sort-before-merge=\"yes\"><xsl:merge-key select=\"xs:integer(@n)\"/></xsl:merge-source>" +
            "<xsl:merge-action><g p=\"{position()}\" l=\"{last()}\" c=\"{current()}\"/></xsl:merge-action></xsl:merge></r></xsl:template>");

        // Composite keys are several xsl:merge-key elements; one key of several items is XTTE1020.
        Check("<r><k>a 2</k><k>a 3</k><k>b 1</k></r>",
            "<xsl:template match=\"/\"><r><xsl:merge><xsl:merge-source select=\"//i\" sort-before-merge=\"yes\"><xsl:merge-key select=\"string(@c)\"/><xsl:merge-key select=\"xs:integer(@n)\"/></xsl:merge-source>" +
            "<xsl:merge-action><k><xsl:value-of select=\"current-merge-key()\"/></k></xsl:merge-action></xsl:merge></r></xsl:template>");
        var several = Assert.ThrowsExactly<XsltException>(() => Run(
            "<xsl:template match=\"/\"><r><xsl:merge><xsl:merge-source select=\"/items\"><xsl:merge-key select=\"i\"/></xsl:merge-source>" +
            "<xsl:merge-action/></xsl:merge></r></xsl:template>"));
        Assert.AreEqual("XTTE1020", several.ErrorCode);
        StringAssert.Contains(several.Message, "xsl:merge-key");
    }

    [TestMethod]
    public void RawSecondaryResults()
    {
        var written = new Dictionary<string, MemoryStream>();
        var arguments = new XsltArguments { OpenResultDocument = href => written[href] = new KeepOpenStream() };
        Check("<main/>",
            "<xsl:template match=\"/\"><main/><xsl:result-document href=\"a.json\" method=\"json\"><xsl:sequence select=\"map{'n': count(//i)}\"/></xsl:result-document>" +
            "<xsl:result-document href=\"b.txt\" method=\"adaptive\"><xsl:sequence select=\"'s'\"/></xsl:result-document></xsl:template>", arguments);
        Assert.AreEqual("{\"n\":3}", Encoding.UTF8.GetString(written["a.json"].ToArray()).TrimStart('﻿'));
        Assert.AreEqual("\"s\"", Encoding.UTF8.GetString(written["b.txt"].ToArray()).TrimStart('﻿'));

        // A named output definition with the json method.
        written.Clear();
        Check("<main/>",
            "<xsl:output name=\"j\" method=\"json\"/><xsl:template match=\"/\"><main/><xsl:result-document href=\"c.json\" format=\"j\"><xsl:sequence select=\"array{1, 2}\"/></xsl:result-document></xsl:template>", arguments);
        Assert.AreEqual("[1,2]", Encoding.UTF8.GetString(written["c.json"].ToArray()).TrimStart('﻿'));
    }

    [TestMethod]
    public void EvaluateCallsStylesheetFunctions()
    {
        Check("<r>12 true</r>",
            "<xsl:function name=\"f:twice\" as=\"xs:integer\"><xsl:param name=\"v\" as=\"xs:integer\"/><xsl:sequence select=\"$v * 2\"/></xsl:function>" +
            "<xsl:template match=\"/\"><r><xsl:evaluate xpath=\"'f:twice($p), function-available(''f:twice'', 1)'\"><xsl:with-param name=\"p\" select=\"6\"/></xsl:evaluate></r></xsl:template>");
    }

    public sealed class Extensions
    {
        public string Shout(string text) => text.ToUpperInvariant() + "!";

        public long Add(long a, long b) => a + b;

        public decimal Half(decimal value) => value / 2;

        public int Length(string text) => text.Length;

        public int? Next(int? value) => value + 1;

        public IEnumerable<string> Split(string text) => text.Split(' ');

        public Dictionary<string, int> Counts(XPathSequence items)
        {
            var counts = new Dictionary<string, int>();
            foreach (XPathItem item in items)
            {
                string key = item.StringValue;
                counts[key] = counts.TryGetValue(key, out int n) ? n + 1 : 1;
            }

            return counts;
        }

        public string Root(XmlElementNode element) => element.Name + ":" + element.ChildNodes.Count;

        public DateTimeOffset NextDay(DateTimeOffset value) => value.AddDays(1);

        public void Nothing()
        {
        }

        public string Fail() => throw new InvalidOperationException("boom");
    }

    [TestMethod]
    public void ExtensionObjects()
    {
        var arguments = new XsltArguments().AddExtensionObject("urn:ext", new Extensions());
        Check("<r>X!|5|1.5|3|a,b|2|items:3|2026-01-02T00:00:00Z|true false</r>",
            "<xsl:template match=\"/\"><r><xsl:value-of select=\"e:Shout(//i[1])\"/>|<xsl:value-of select=\"e:Add(2, 3)\"/>|<xsl:value-of select=\"e:Half(3)\"/>|" +
            "<xsl:value-of select=\"e:Length('abc')\"/>|<xsl:value-of select=\"string-join(e:Split('a b'), ',')\"/>|<xsl:value-of select=\"e:Counts(//i/@c)?a\"/>|" +
            "<xsl:value-of select=\"e:Root(/items)\"/>|<xsl:value-of select=\"e:NextDay(xs:dateTime('2026-01-01T00:00:00Z'))\"/>|" +
            "<xsl:value-of select=\"function-available('e:Shout', 1), function-available('e:Shout', 2)\"/><xsl:sequence select=\"e:Nothing()\"/></r></xsl:template>",
            arguments);

        // Optional values: an empty sequence is null for a nullable parameter, and a null result is the empty sequence.
        Check("<r>0 3</r>", "<xsl:template match=\"/\"><r><xsl:value-of select=\"count(e:Next(())), e:Next(2)\"/></r></xsl:template>", arguments);

        // Guarded by function-available(), a call without an extension object is never made.
        Check("<r>none</r>",
            "<xsl:template match=\"/\"><r><xsl:value-of select=\"if (function-available('e:Shout')) then e:Shout('a') else 'none'\"/></r></xsl:template>");

        Assert.AreEqual("XPST0017", Assert.ThrowsExactly<XsltException>(() => Run("<xsl:template match=\"/\"><r><xsl:value-of select=\"e:Shout('a')\"/></r></xsl:template>")).ErrorCode);
        Assert.AreEqual("XPST0017", Assert.ThrowsExactly<XsltException>(() => Run("<xsl:template match=\"/\"><r><xsl:value-of select=\"e:Missing('a')\"/></r></xsl:template>", arguments)).ErrorCode);
        Assert.AreEqual("XTDE1420", Assert.ThrowsExactly<XsltException>(() => Run("<xsl:template match=\"/\"><r><xsl:value-of select=\"e:Add('x', 1)\"/></r></xsl:template>", arguments)).ErrorCode);
        var failure = Assert.ThrowsExactly<XsltException>(() => Run("<xsl:template match=\"/\"><r><xsl:value-of select=\"e:Fail()\"/></r></xsl:template>", arguments));
        StringAssert.Contains(failure.Message, "boom");
        Assert.AreEqual("XTDE1420", failure.ErrorCode);
        Assert.IsInstanceOfType<InvalidOperationException>(failure.InnerException);
    }
}
