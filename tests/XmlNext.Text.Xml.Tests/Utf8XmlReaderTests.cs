using System.Text;
using XmlNext.Text.Xml;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Tests;

[TestClass]
public class Utf8XmlReaderTests
{
    private static List<string> ReadAll(string xml, XmlReaderOptions options = default)
    {
        byte[] data = Encoding.UTF8.GetBytes(xml);
        var reader = new Utf8XmlReader(data, options);
        var tokens = new List<string>();
        while (reader.Read())
        {
            tokens.Add(Describe(ref reader));
        }

        return tokens;
    }

    private static string Describe(ref Utf8XmlReader reader) => reader.TokenType switch
    {
        XmlTokenType.StartElement => "<" + reader.GetName() + (reader.IsEmptyElement ? "/" : ""),
        XmlTokenType.EndElement => "</" + reader.GetName(),
        XmlTokenType.Attribute => "@" + reader.GetName() + "=" + reader.GetString(),
        XmlTokenType.ProcessingInstruction or XmlTokenType.XmlDeclaration => "?" + reader.GetName() + ":" + reader.GetString(),
        _ => reader.TokenType + ":" + reader.GetString(),
    };

    [TestMethod]
    public void ReadsElementsAttributesAndText()
    {
        List<string> tokens = ReadAll("""<root id="1" name='x'><child>hello</child><empty/></root>""");
        Assert.AreSequenceEqual(
        [
            "<root", "@id=1", "@name=x", "<child", "Text:hello", "</child", "<empty/", "</empty", "</root",
        ], tokens.ToList());
    }

    [TestMethod]
    public void ExpandsEntityAndCharacterReferences()
    {
        List<string> tokens = ReadAll("""<a t="&lt;&quot;&#65;">x &amp; &#x41;&#66;</a>""");
        Assert.AreSequenceEqual(["<a", """@t=<"A""", "Text:x & AB", "</a"], tokens.ToList());
    }

    [TestMethod]
    public void NormalizesAttributeWhitespaceAndLineEndings()
    {
        List<string> tokens = ReadAll("<a v=\"a&#9;b\tc\">line1\r\nline2\rline3</a>");
        Assert.AreSequenceEqual(["<a", "@v=a\tb c", "Text:line1\nline2\nline3", "</a"], tokens.ToList());
    }

    [TestMethod]
    public void ReadsCDataAndSkipsCommentsByDefault()
    {
        List<string> tokens = ReadAll("<!-- top --><a><!-- c --><![CDATA[<raw> & stuff]]></a>");
        Assert.AreSequenceEqual(["<a", "CData:<raw> & stuff", "</a"], tokens.ToList());
    }

    [TestMethod]
    public void ReportsCommentsAndProcessingInstructionsWhenEnabled()
    {
        var options = new XmlReaderOptions { CommentHandling = XmlCommentHandling.Allow, ReadProcessingInstructions = true };
        List<string> tokens = ReadAll("""<?xml version="1.0"?><a><!--c--><?pi data?></a>""", options);
        Assert.AreSequenceEqual(["?xml:version=\"1.0\"", "<a", "Comment:c", "?pi:data", "</a"], tokens.ToList());
    }

    [TestMethod]
    public void SkipsWhitespaceUnlessPreserved()
    {
        Assert.AreSequenceEqual(["<a", "<b/", "</b", "</a"], (ReadAll("<a>\n  <b/>\n</a>")).ToList());
        Assert.AreSequenceEqual(["<a", "Whitespace:\n  ", "<b/", "</b", "Whitespace:\n", "</a"], (ReadAll("<a>\n  <b/>\n</a>", new XmlReaderOptions { PreserveWhitespace = true })).ToList());
    }

    [TestMethod]
    public void SkipsUtf8Bom()
    {
        byte[] data = [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("<a/>")];
        var reader = new Utf8XmlReader(data);
        Assert.IsTrue(reader.Read());
        Assert.AreEqual(XmlTokenType.StartElement, reader.TokenType);
    }

    [TestMethod]
    public void ResolvesNamespaces()
    {
        byte[] data = Encoding.UTF8.GetBytes("""<r xmlns="urn:d" xmlns:p="urn:p"><p:c p:a="1" b="2"/></r>""");
        var reader = new Utf8XmlReader(data);
        Assert.IsTrue(reader.Read());
        Assert.AreEqual("urn:d", reader.GetNamespaceUri());
        while (reader.Read() && reader.TokenType != XmlTokenType.StartElement) { }
        Assert.AreEqual("c", reader.GetLocalName());
        Assert.AreEqual("urn:p", reader.GetNamespaceUri());
        Assert.IsTrue(reader.Read());
        Assert.AreEqual("urn:p", reader.GetNamespaceUri()); // p:a
        Assert.IsTrue(reader.Read());
        Assert.AreEqual("", reader.GetNamespaceUri()); // unprefixed attribute: no namespace
    }

    [TestMethod]
    [DataRow("<a><b></a>")]
    [DataRow("<a></a><b/>")]
    [DataRow("<a>")]
    [DataRow("text<a/>")]
    [DataRow("<a x='1' x='2'/>")]
    [DataRow("<a>&unknown;</a>")]
    [DataRow("<a>]]></a>")]
    [DataRow("<p:a/>")]
    [DataRow("<a><!-- a -- b --></a>")]
    [DataRow("<!DOCTYPE a><a/>")]
    [DataRow("")]
    public void RejectsMalformedXml(string xml)
    {
        Assert.ThrowsExactly<XmlException>(() => ReadAll(xml));
    }

    [TestMethod]
    public void AllowsSkippingDocumentType()
    {
        var options = new XmlReaderOptions { DocumentTypeHandling = XmlDocumentTypeHandling.Skip };
        Assert.AreSequenceEqual(["<a/", "</a"], (ReadAll("""<!DOCTYPE a [<!ENTITY e "x">]><a/>""", options)).ToList());
    }

    [TestMethod]
    public void EnforcesMaxDepth()
    {
        var options = new XmlReaderOptions { MaxDepth = 2 };
        Assert.ThrowsExactly<XmlException>(() => ReadAll("<a><b><c/></b></a>", options));
    }

    [TestMethod]
    public void ReportsLineInformation()
    {
        var ex = Assert.ThrowsExactly<XmlException>(() => ReadAll("<a>\n<b></c></a>"));
        Assert.AreEqual(1, ex.LineNumber);
        Assert.AreEqual(3, ex.BytePositionInLine);
    }

    [TestMethod]
    public void ReportsDepth()
    {
        byte[] data = Encoding.UTF8.GetBytes("<a x='1'><b>t</b></a>");
        var reader = new Utf8XmlReader(data);
        var depths = new List<int>();
        while (reader.Read())
        {
            depths.Add(reader.CurrentDepth);
        }

        // <a  @x  <b  text  </b  </a
        Assert.AreSequenceEqual([0, 1, 1, 2, 1, 0], depths.ToList());
    }

    [TestMethod]
    public void ReadContentAsStringConcatenatesTextAndCData()
    {
        byte[] data = Encoding.UTF8.GetBytes("<a x='1'>one <![CDATA[two]]><!--c--> three</a>");
        var reader = new Utf8XmlReader(data);
        reader.Read();
        Assert.AreEqual("one two three", reader.ReadContentAsString());
        Assert.AreEqual(XmlTokenType.EndElement, reader.TokenType);
        Assert.IsFalse(reader.Read());
    }

    [TestMethod]
    public void ReadContentAsStringRejectsChildElements()
    {
        byte[] data = Encoding.UTF8.GetBytes("<a>x<b/></a>");
        var reader = new Utf8XmlReader(data);
        reader.Read();
        try
        {
            reader.ReadContentAsString();
            Assert.Fail("Expected an exception.");
        }
        catch (XmlException)
        {
        }
    }

    [TestMethod]
    public void SkipMovesToMatchingEndElement()
    {
        byte[] data = Encoding.UTF8.GetBytes("<r><a x='1'><b><a/></b></a><c/></r>");
        var reader = new Utf8XmlReader(data);
        reader.Read(); // <r
        reader.Read(); // <a
        reader.Skip();
        Assert.AreEqual(XmlTokenType.EndElement, reader.TokenType);
        Assert.AreEqual("a", reader.GetName());
        Assert.AreEqual(1, reader.CurrentDepth);
        reader.Read();
        Assert.AreEqual("c", reader.GetName());
    }

    [TestMethod]
    public void TryGetAttributeDoesNotMoveTheReader()
    {
        byte[] data = Encoding.UTF8.GetBytes("<a first='1' second='two &amp; more'/>");
        var reader = new Utf8XmlReader(data);
        reader.Read();
        Assert.IsTrue(reader.TryGetAttribute("second", out string? value));
        Assert.AreEqual("two & more", value);
        Assert.IsFalse(reader.TryGetAttribute("third", out _));
        Assert.IsTrue(reader.Read());
        Assert.AreEqual("first", reader.GetName());
    }

    [TestMethod]
    public void ParsesTypedValues()
    {
        byte[] data = Encoding.UTF8.GetBytes("<a i='42' d='1.5E3' b='true' g='0f8fad5b-d9cb-469f-a165-70867728950e' n='INF'>  -7  </a>");
        var reader = new Utf8XmlReader(data);
        reader.Read();
        reader.Read(); Assert.AreEqual(42, reader.GetInt32());
        reader.Read(); Assert.AreEqual(1500d, reader.GetDouble());
        reader.Read(); Assert.IsTrue(reader.GetBoolean());
        reader.Read(); Assert.AreEqual(Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e"), reader.GetGuid());
        reader.Read(); Assert.AreEqual(double.PositiveInfinity, reader.GetDouble());
        reader.Read(); Assert.AreEqual(-7L, reader.GetInt64());
    }

    [TestMethod]
    public void CopiedReaderCanLookAheadIndependently()
    {
        byte[] data = Encoding.UTF8.GetBytes("<r><a/><b/></r>");
        var reader = new Utf8XmlReader(data);
        reader.Read();
        Utf8XmlReader lookAhead = reader;
        while (lookAhead.Read()) { }
        Assert.IsTrue(reader.Read());
        Assert.AreEqual("a", reader.GetName());
        reader.Read(); // </a
        reader.Read();
        Assert.AreEqual("b", reader.GetName());
    }

    public static IEnumerable<object[]> ChunkSizes() => Enumerable.Range(1, 12).Select(i => new object[] { i });

    [TestMethod]
    [DynamicData(nameof(ChunkSizes))]
    public void ReadsPartialDataAcrossBuffers(int chunkSize)
    {
        const string xml = "<?xml version=\"1.0\"?>\n<root xmlns:p=\"urn:p\" a=\"1\">\n  <p:item k='v &amp; w'>text &lt; more</p:item>\n  <!-- note -->\n  <empty/>\n  <![CDATA[cdata]]>\n</root>\n";
        List<string> expected = ReadAll(xml);
        Assert.AreSequenceEqual(expected, [.. (ReadChunked(Encoding.UTF8.GetBytes(xml), chunkSize))]);
    }

    private static List<string> ReadChunked(byte[] data, int chunkSize)
    {
        var tokens = new List<string>();
        var state = new XmlReaderState();
        int offset = 0;
        int available = Math.Min(chunkSize, data.Length);
        while (true)
        {
            bool isFinal = offset + available >= data.Length;
            var reader = new Utf8XmlReader(data.AsSpan(offset, available), isFinal, state);
            while (reader.Read())
            {
                tokens.Add(Describe(ref reader));
            }

            if (isFinal)
            {
                return tokens;
            }

            int consumed = (int)reader.BytesConsumed;
            state = reader.CurrentState;
            offset += consumed;
            available = Math.Min(available - consumed + chunkSize, data.Length - offset);
        }
    }
}
