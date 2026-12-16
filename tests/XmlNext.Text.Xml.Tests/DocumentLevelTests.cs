using System.Buffers;
using System.IO;
using System.Text;
using XmlNext.Text.Xml;
using XmlNext.Text.Xml.Nodes;
using XmlNext.Text.Xml.Serialization;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Tests;

[TestClass]
public class EncodingTests
{
    private static byte[] WithPreamble(Encoding encoding, string text) =>
        [.. encoding.GetPreamble(), .. encoding.GetBytes(text)];

    [TestMethod]
    public void DeserializesUtf16WithByteOrderMark()
    {
        byte[] data = WithPreamble(Encoding.Unicode, """<?xml version="1.0" encoding="utf-16"?><Person><Name>Åsa</Name><Age>1</Age></Person>""");
        Person person = XmlSerializer.Deserialize<Person>(data)!;
        Assert.AreEqual("Åsa", person.Name);

        using var stream = new MemoryStream(data);
        Assert.AreEqual("Åsa", XmlSerializer.Deserialize<Person>(stream)!.Name);
    }

    [TestMethod]
    public void ParsesUtf16BigEndianWithoutByteOrderMark()
    {
        byte[] data = Encoding.BigEndianUnicode.GetBytes("""<?xml version="1.0"?><a>x</a>""");
        Assert.AreEqual("utf-16BE", XmlEncoding.Detect(data).WebName);
        using XmlDocument doc = XmlDocument.Parse(data);
        Assert.AreEqual("x", doc.RootElement.GetString());
    }

    [TestMethod]
    public void ParsesDeclaredLatin1()
    {
        byte[] data = Encoding.Latin1.GetBytes("""<?xml version="1.0" encoding="ISO-8859-1"?><a>café</a>""");
        Assert.AreEqual("café", XmlNode.Parse(data).Text);
        Assert.AreEqual("café", Encoding.UTF8.GetString(XmlEncoding.ToUtf8(data)).Split('>')[2].Split('<')[0]);
    }

    [TestMethod]
    public void Utf8IsUsedAsIs()
    {
        byte[] data = Encoding.UTF8.GetBytes("""<?xml version="1.0" encoding="UTF-8"?><a/>""");
        AssertEx.IsType<UTF8Encoding>(XmlEncoding.Detect(data));
    }

    [TestMethod]
    public void RejectsContradictoryEncodings()
    {
        byte[] data = Encoding.UTF8.GetBytes("""<?xml version="1.0" encoding="utf-16"?><Person/>""");
        Assert.ThrowsExactly<XmlException>(() => XmlSerializer.Deserialize<Person>(data));

        // A string is already decoded, so the declared encoding is irrelevant (as in System.Xml).
        Assert.IsNotNull(XmlSerializer.Deserialize<Person>("""<?xml version="1.0" encoding="utf-16"?><Person/>"""));
    }

    [TestMethod]
    public void Utf8XmlReaderExplainsWideEncodings()
    {
        byte[] data = WithPreamble(Encoding.Unicode, "<a/>");
        var ex = Assert.ThrowsExactly<XmlException>(() =>
        {
            var reader = new Utf8XmlReader(data);
            reader.Read();
        });
        Assert.Contains("UTF-16", ex.Message);
    }

    [TestMethod]
    public void SerializesThroughTextReaderAndWriter()
    {
        var options = new XmlSerializerOptions { WriteXmlDeclaration = true };
        var writer = new StringWriter();
        XmlSerializer.Serialize(writer, new Person { Name = "T", Age = 2 }, options);
        string text = writer.ToString();
        Assert.StartsWith("""<?xml version="1.0" encoding="utf-16"?><Person>""", text);
        Assert.AreEqual("T", XmlSerializer.Deserialize<Person>(new StringReader(text))!.Name);
    }

    [TestMethod]
    public void WritesStandaloneDeclaration()
    {
        var options = new XmlSerializerOptions { WriteXmlDeclaration = true, XmlDeclarationStandalone = true };
        string xml = Encoding.UTF8.GetString(XmlSerializer.SerializeToUtf8Bytes(new Person { Name = "A" }, options));
        Assert.StartsWith("""<?xml version="1.0" encoding="utf-8" standalone="yes"?><Person>""", xml);
    }
}

[TestClass]
public class PrologTests
{
    [TestMethod]
    public void ReaderParsesDeclarationAndDocumentType()
    {
        byte[] data = Encoding.UTF8.GetBytes("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><!DOCTYPE note SYSTEM "note.dtd"><note/>""");
        var reader = new Utf8XmlReader(data, new XmlReaderOptions { ReadXmlDeclaration = true, DocumentTypeHandling = XmlDocumentTypeHandling.Allow });

        Assert.IsTrue(reader.Read());
        XmlDeclarationInfo declaration = reader.GetXmlDeclaration();
        Assert.AreEqual("1.0", declaration.Version);
        Assert.AreEqual("UTF-8", declaration.Encoding);
        Assert.IsTrue(declaration.Standalone);

        Assert.IsTrue(reader.Read());
        XmlDocumentTypeInfo doctype = reader.GetDocumentType();
        Assert.AreEqual("note", doctype.Name);
        Assert.IsNull(doctype.PublicId);
        Assert.AreEqual("note.dtd", doctype.SystemId);
    }

    [TestMethod]
    public void ReaderParsesPublicDocumentType()
    {
        byte[] data = Encoding.UTF8.GetBytes("""<!DOCTYPE html PUBLIC "-//W3C//DTD XHTML 1.0 Strict//EN" 'http://www.w3.org/TR/xhtml1/DTD/xhtml1-strict.dtd' [<!ENTITY x "y">]><html/>""");
        var reader = new Utf8XmlReader(data, new XmlReaderOptions { DocumentTypeHandling = XmlDocumentTypeHandling.Allow });
        Assert.IsTrue(reader.Read());
        XmlDocumentTypeInfo doctype = reader.GetDocumentType();
        Assert.AreEqual("html", doctype.Name);
        Assert.AreEqual("-//W3C//DTD XHTML 1.0 Strict//EN", doctype.PublicId);
        Assert.AreEqual("http://www.w3.org/TR/xhtml1/DTD/xhtml1-strict.dtd", doctype.SystemId);
        Assert.AreEqual("""<!ENTITY x "y">""", doctype.InternalSubset);
    }

    [TestMethod]
    [DataRow("""<?xml encoding="utf-8"?><a/>""")]
    [DataRow("""<?xml version="1.0" standalone="maybe"?><a/>""")]
    [DataRow("""<?xml version="1.0" standalone="yes" encoding="utf-8"?><a/>""")]
    [DataRow("""<?xml version="2.0"?><a/>""")]
    [DataRow("<!DOCTYPE a><!DOCTYPE a><a/>")]
    public void RejectsMalformedProlog(string xml)
    {
        byte[] data = Encoding.UTF8.GetBytes(xml);
        Assert.ThrowsExactly<XmlException>(() =>
        {
            var reader = new Utf8XmlReader(data, new XmlReaderOptions { DocumentTypeHandling = XmlDocumentTypeHandling.Skip });
            while (reader.Read())
            {
            }
        });
    }

    [TestMethod]
    public void ReaderHonorsXmlSpacePreserve()
    {
        byte[] data = Encoding.UTF8.GetBytes("""<a xml:space="preserve"> <b>  </b></a>""");
        var reader = new Utf8XmlReader(data);
        var tokens = new List<string>();
        while (reader.Read())
        {
            tokens.Add(reader.TokenType + (reader.TokenType == XmlTokenType.Whitespace ? ":[" + reader.GetString() + "]" : ""));
        }

        Assert.AreSequenceEqual(["StartElement", "Attribute", "Whitespace:[ ]", "StartElement", "Whitespace:[  ]", "EndElement", "EndElement"], tokens.ToList());
    }

    [TestMethod]
    public void WriterDoesNotIndentInsideXmlSpacePreserve()
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var w = new Utf8XmlWriter(buffer, new XmlWriterOptions { Indented = true, NewLine = "\n" }))
        {
            w.WriteStartElement("root");
            w.WriteStartElement("pre");
            w.WriteAttributeString("xml:space", "preserve");
            w.WriteStartElement("b");
            w.WriteEndElement();
            w.WriteEndElement();
            w.WriteStartElement("c");
            w.WriteEndElement();
            w.WriteEndElement();
        }

        Assert.AreEqual("<root>\n  <pre xml:space=\"preserve\"><b /></pre>\n  <c />\n</root>", Encoding.UTF8.GetString(buffer.WrittenSpan));
    }

    [TestMethod]
    public void WriterWritesDocumentType()
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var w = new Utf8XmlWriter(buffer))
        {
            w.WriteXmlDeclaration();
            w.WriteDocumentType("r", "-//X//Y", "r.dtd", null);
            w.WriteStartElement("r");
            w.WriteEndElement();
            Assert.ThrowsExactly<InvalidOperationException>(() => w.WriteDocumentType("r", null, null, null));
        }

        Assert.AreEqual("""<?xml version="1.0" encoding="utf-8"?><!DOCTYPE r PUBLIC "-//X//Y" "r.dtd"><r />""", Encoding.UTF8.GetString(buffer.WrittenSpan));
    }
}

[TestClass]
public class DocumentDomTests
{
    private const string Full =
        "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<!-- head -->\n<?xml-stylesheet href=\"s.xsl\"?>\n<root><!-- inner --><a>1</a></root>\n<!-- tail -->";

    [TestMethod]
    public void XmlDocumentKeepsPrologAndEpilog()
    {
        using XmlDocument doc = XmlDocument.Parse(Full);
        Assert.AreEqual("1.0", doc.Declaration!.Value.Version);
        Assert.AreEqual("utf-8", doc.Declaration!.Value.Encoding);
        Assert.AreSequenceEqual([XmlNodeKind.XmlDeclaration, XmlNodeKind.Comment, XmlNodeKind.ProcessingInstruction, XmlNodeKind.Element, XmlNodeKind.Comment], (doc.EnumerateChildren().Select(n => n.NodeKind).ToArray()).ToList());
        Assert.HasCount(2, doc.RootElement.EnumerateChildren()); // comments are kept by default

        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8XmlWriter(buffer))
        {
            doc.WriteTo(writer);
        }

        Assert.AreEqual("""<?xml version="1.0" encoding="utf-8"?><!-- head --><?xml-stylesheet href="s.xsl"?><root><!-- inner --><a>1</a></root><!-- tail -->""", Encoding.UTF8.GetString(buffer.WrittenSpan));
    }

    [TestMethod]
    public void XmlDocumentCanSkipComments()
    {
        using XmlDocument doc = XmlDocument.Parse(Full, new XmlDocumentOptions { CommentHandling = XmlCommentHandling.Skip });
        AssertEx.Single(doc.RootElement.EnumerateChildren());
        Assert.HasCount(3, doc.EnumerateChildren()); // declaration, PI, root
    }

    [TestMethod]
    public void XmlDocumentKeepsDocumentTypeWhenAllowed()
    {
        using XmlDocument doc = XmlDocument.Parse("<!DOCTYPE r [<!ELEMENT r ANY>]><r/>", new XmlDocumentOptions { DocumentTypeHandling = XmlDocumentTypeHandling.Allow });
        Assert.AreEqual("r", doc.DocumentType!.Value.Name);
        Assert.AreEqual("<!ELEMENT r ANY>", doc.DocumentType!.Value.InternalSubset);

        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8XmlWriter(buffer))
        {
            doc.WriteTo(writer);
        }

        Assert.AreEqual("<!DOCTYPE r [<!ELEMENT r ANY>]><r />", Encoding.UTF8.GetString(buffer.WrittenSpan));
    }

    [TestMethod]
    public void XmlDocumentNodeRoundTripsAndSavesWithWriterEncoding()
    {
        XmlDocumentNode doc = XmlDocumentNode.Parse(Full);
        Assert.AreEqual("utf-8", doc.Declaration!.Encoding);
        Assert.AreEqual(5, doc.ChildNodes.Count);
        Assert.AreEqual("root", doc.DocumentElement!.Name);

        var writer = new StringWriter();
        doc.Save(writer);
        Assert.AreEqual("""<?xml version="1.0" encoding="utf-16"?><!-- head --><?xml-stylesheet href="s.xsl"?><root><!-- inner --><a>1</a></root><!-- tail -->""", writer.ToString());
    }

    [TestMethod]
    public void XmlDocumentNodeCanBeBuilt()
    {
        var doc = new XmlDocumentNode(new XmlElementNode("r"))
        {
            Declaration = new XmlDeclarationNode(standalone: true),
            DocumentType = new XmlDocumentTypeNode("r", systemId: "r.dtd"),
        };

        Assert.AreEqual("""<?xml version="1.0" standalone="yes"?><!DOCTYPE r SYSTEM "r.dtd"><r />""", doc.ToXmlString());
        Assert.ThrowsExactly<InvalidOperationException>(() => doc.ChildNodes.Add(new XmlTextNode("x")));
        Assert.ThrowsExactly<InvalidOperationException>(() => doc.ChildNodes.Add(new XmlElementNode("second")));
        Assert.ThrowsExactly<InvalidOperationException>(() => doc.DocumentElement!.Add(new XmlDeclarationNode()));
        Assert.AreSame(doc, doc.DocumentElement!.Parent);
    }

    [TestMethod]
    public void SerializerReadsFromDocumentNode()
    {
        XmlDocumentNode doc = XmlDocumentNode.Parse("""<?xml version="1.0"?><!-- c --><Person><Name>D</Name><Age>4</Age></Person>""");
        Assert.AreEqual("D", XmlSerializer.Deserialize<Person>(doc)!.Name);
    }
}

// ---------------------------------------------------------------------- serializer: comments, mixed content, lists

public class Annotated
{
    public string? Name { get; set; }

    [XmlAnyElement]
    public List<XmlNode> Extras { get; set; } = [];
}

public class Paragraph
{
    [XmlAnyElement]
    [XmlText]
    public XmlNode[] Content { get; set; } = [];
}

public class Segments
{
    [XmlText]
    public string[] Parts { get; set; } = [];

    public string? Mid { get; set; }
}

public class Tagged
{
    [XmlAttribute]
    public int[] Ids { get; set; } = [];

    [XmlAttribute("tags")]
    public List<string> Tags { get; set; } = [];
}

[TestClass]
public class SerializerDocumentFeatureTests
{
    [TestMethod]
    public void CapturesCommentsWhenAllowed()
    {
        const string xml = "<Annotated><!-- c1 --><Name>n</Name><x/></Annotated>";
        var options = new XmlSerializerOptions { ReadCommentHandling = XmlCommentHandling.Allow };
        Annotated value = XmlSerializer.Deserialize<Annotated>(xml, options)!;
        Assert.AreEqual("n", value.Name);
        Assert.HasCount(2, value.Extras);
        Assert.AreEqual(" c1 ", AssertEx.IsType<XmlCommentNode>(value.Extras[0]).Value);
        AssertEx.IsType<XmlElementNode>(value.Extras[1]);
        Assert.AreEqual("<Annotated><Name>n</Name><!-- c1 --><x /></Annotated>", XmlSerializer.Serialize(value));

        AssertEx.Single(XmlSerializer.Deserialize<Annotated>(xml)!.Extras); // default: comments skipped
        Assert.ThrowsExactly<XmlException>(() => XmlSerializer.Deserialize<Annotated>(xml, new XmlSerializerOptions { ReadCommentHandling = XmlCommentHandling.Disallow }));
    }

    [TestMethod]
    public void MixedContentRoundTripsInOrder()
    {
        const string xml = "<Paragraph>Hello <b>world</b>!</Paragraph>";
        Paragraph value = XmlSerializer.Deserialize<Paragraph>(xml)!;
        Assert.HasCount(3, value.Content);
        Assert.AreEqual("Hello ", AssertEx.IsType<XmlTextNode>(value.Content[0]).Value);
        Assert.AreEqual("b", AssertEx.IsType<XmlElementNode>(value.Content[1]).Name);
        Assert.AreEqual(xml, XmlSerializer.Serialize(value));
    }

    [TestMethod]
    public void XmlTextOnStringArrayCollectsSegments()
    {
        Segments value = XmlSerializer.Deserialize<Segments>("<Segments>a<Mid>m</Mid>b</Segments>")!;
        Assert.AreSequenceEqual(["a", "b"], value.Parts.ToList());
        Assert.AreEqual("m", value.Mid);
        Assert.AreEqual("<Segments>ab<Mid>m</Mid></Segments>", XmlSerializer.Serialize(value));
    }

    [TestMethod]
    public void AttributeListsAreWhitespaceSeparated()
    {
        var value = new Tagged { Ids = [1, 2, 3], Tags = { "a", "b" } };
        string xml = XmlSerializer.Serialize(value);
        Assert.AreEqual("""<Tagged Ids="1 2 3" tags="a b" />""", xml);

        Tagged back = XmlSerializer.Deserialize<Tagged>("<Tagged Ids=\" 4\n5 \" tags=\"x\"/>")!;
        Assert.AreSequenceEqual([4, 5], back.Ids.ToList());
        Assert.AreSequenceEqual(["x"], back.Tags.ToList());
    }
}
