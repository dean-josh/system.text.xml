using System.Text;
using XmlNext.Text.Xml.Nodes;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Sxml = System.Xml;
using Sxs = System.Xml.Serialization;

namespace XmlNext.Text.Xml.Tests;

// The DOMs and System.Xml's: Parse(XmlReader), WriteTo(XmlWriter), and the To…/From… conversions. Expected results come
// from System.Xml's own XmlDocument and LINQ to XML loading the same text.

[TestClass]
public class SystemXmlDomInteropTests
{
    // No whitespace outside the document element (System.Xml's DOMs keep it, ours do not); declarations come first on each
    // element (conversions from System.Xml write declarations before the other attributes).
    private const string Body =
        "<!-- before --><?pi first?>" +
        "<o:Order xmlns:o=\"urn:orders\" xmlns=\"urn:default\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\" id=\"7\" o:kind=\"rush\">" +
        "<Customer xml:lang=\"en\">Ann &amp; &lt;Co&gt;</Customer>" +
        "<Lines>\n  <Line sku=\"A\" xsi:type=\"o:Special\">2</Line>\n  <Line sku=\"B\"/>\n</Lines>" +
        "<Note><![CDATA[a <b> c]]> and text <!-- inside --><?pi inside?></Note>" +
        "<Mixed>text <b>bold</b> tail</Mixed>" +
        "<Kept xml:space=\"preserve\"> <x/> </Kept>" +
        "<Plain xmlns=\"\"><Deep o:attr=\"v\"/></Plain>" +
        "</o:Order><!-- after -->";

    private const string Xml = "<?xml version=\"1.0\" encoding=\"utf-8\" standalone=\"yes\"?>" + Body;

    private static readonly XmlDocumentOptions s_keepAll = new()
    {
        CommentHandling = XmlCommentHandling.Allow,
        PreserveWhitespace = true,
        ReadProcessingInstructions = true,
        DocumentTypeHandling = XmlDocumentTypeHandling.Allow,
    };

    private static Sxml.XmlDocument LoadSystemXml(string xml)
    {
        var document = new Sxml.XmlDocument { PreserveWhitespace = true, XmlResolver = null };
        document.LoadXml(xml);
        return document;
    }

    private static string WriteWith(Action<Sxml.XmlWriter> write)
    {
        var text = new StringBuilder();
        using (Sxml.XmlWriter writer = Sxml.XmlWriter.Create(text, new Sxml.XmlWriterSettings { OmitXmlDeclaration = true }))
        {
            write(writer);
        }

        return text.ToString();
    }

    /// <summary>An element's name, attributes (in name order) and text.</summary>
    private static string Describe(XElement element) =>
        element.Name + " " + string.Join(" ", element.Attributes().Select(a => a.Name + "=" + a.Value).OrderBy(s => s, StringComparer.Ordinal)) + " " + element.Value;

    // ------------------------------------------------------------------ to System.Xml

    [TestMethod]
    public void ConvertsToTheXmlDocumentSystemXmlLoads()
    {
        XmlDocumentNode ours = XmlDocumentNode.Parse(Xml, s_keepAll);
        Sxml.XmlDocument converted = ours.ToSystemXmlDocument();
        Assert.AreEqual(LoadSystemXml(Xml).OuterXml, converted.OuterXml);
        Assert.IsTrue(converted.PreserveWhitespace);

        // The read-only DOM converts the same way.
        using XmlDocument readOnly = XmlDocument.Parse(Xml, s_keepAll);
        Assert.AreEqual(converted.OuterXml, readOnly.ToSystemXmlDocument().OuterXml);
    }

    [TestMethod]
    public void ConvertsToTheXDocumentLinqToXmlLoads()
    {
        XDocument expected = XDocument.Parse(Xml, LoadOptions.PreserveWhitespace);
        XDocument converted = XmlDocumentNode.Parse(Xml, s_keepAll).ToXDocument();
        Assert.IsTrue(XNode.DeepEquals(expected, converted), $"expected: {expected}\nconverted: {converted}");
        Assert.AreEqual(expected.Declaration!.ToString(), converted.Declaration!.ToString());

        using XmlDocument readOnly = XmlDocument.Parse(Xml, s_keepAll);
        Assert.IsTrue(XNode.DeepEquals(expected, readOnly.ToXDocument()));
        Assert.AreEqual("utf-8", readOnly.ToXDocument().Declaration!.Encoding);
    }

    [TestMethod]
    public void WhitespaceBecomesWhitespaceNodes()
    {
        Sxml.XmlDocument converted = XmlDocumentNode.Parse(Xml, s_keepAll).ToSystemXmlDocument();
        var ns = new Sxml.XmlNamespaceManager(converted.NameTable);
        ns.AddNamespace("d", "urn:default");
        Assert.AreEqual(Sxml.XmlNodeType.Whitespace, converted.SelectSingleNode("//d:Lines", ns)!.FirstChild!.NodeType);
        Assert.AreEqual(Sxml.XmlNodeType.SignificantWhitespace, converted.SelectSingleNode("//d:Kept", ns)!.FirstChild!.NodeType);
    }

    [TestMethod]
    public void SubtreesKeepTheNamespacesTheyInherit()
    {
        XmlElementNode root = XmlNode.Parse(Body.Substring(Body.IndexOf("<o:Order", StringComparison.Ordinal), Body.IndexOf("<!-- after", StringComparison.Ordinal) - Body.IndexOf("<o:Order", StringComparison.Ordinal)));
        XmlElementNode line = root.Element("Lines")!.Element("Line")!;

        XElement linq = line.ToXElement();
        Assert.AreEqual(XName.Get("Line", "urn:default"), linq.Name);
        Assert.AreEqual("urn:orders", linq.GetNamespaceOfPrefix("o")!.NamespaceName, "the prefix of xsi:type=\"o:Special\" resolves");
        Assert.AreEqual("o:Special", linq.Attribute(XName.Get("type", "http://www.w3.org/2001/XMLSchema-instance"))!.Value);

        Sxml.XmlElement dom = line.ToSystemXmlElement();
        Assert.AreEqual("urn:default", dom.NamespaceURI);
        Assert.AreEqual("urn:orders", dom.GetNamespaceOfPrefix("o"));
        Assert.AreSame(dom, dom.OwnerDocument!.DocumentElement);

        var owner = new Sxml.XmlDocument();
        Sxml.XmlElement detached = line.ToSystemXmlElement(owner);
        Assert.AreSame(owner, detached.OwnerDocument);
        Assert.IsNull(detached.ParentNode);

        // The read-only DOM's elements too.
        using XmlDocument readOnly = XmlDocument.Parse(Xml, s_keepAll);
        XmlElement readOnlyLine = readOnly.RootElement.GetElement("Lines").GetElement("Line");
        Assert.AreEqual(Describe(linq), Describe(readOnlyLine.ToXElement())); // the inherited declarations may come in another order
        Assert.AreEqual("urn:orders", readOnlyLine.ToSystemXmlElement().GetNamespaceOfPrefix("o"));
    }

    [TestMethod]
    public void TheDoctypeIsCopiedNotProcessed()
    {
        const string WithDoctype = "<!DOCTYPE r [<!ENTITY e \"boom\">]><r>&amp;e;</r>";
        XmlDocumentNode ours = XmlDocumentNode.Parse(WithDoctype, s_keepAll);

        Sxml.XmlDocument dom = ours.ToSystemXmlDocument();
        Assert.AreEqual("&e;", dom.DocumentElement!.InnerText);
        Assert.AreEqual("<!ENTITY e \"boom\">", dom.DocumentType!.InternalSubset);

        XDocument linq = ours.ToXDocument();
        Assert.AreEqual("&e;", linq.Root!.Value);
        Assert.AreEqual("<!ENTITY e \"boom\">", linq.DocumentType!.InternalSubset);

        XmlDocumentNode back = XmlDocumentNode.FromXDocument(linq);
        Assert.AreEqual("<!ENTITY e \"boom\">", back.DocumentType!.InternalSubset);
        Assert.AreEqual("&e;", back.DocumentElement!.Text);
    }

    [TestMethod]
    public void UndeclaredPrefixesAreReported()
    {
        var element = new XmlElementNode("p:x");
        Assert.ThrowsExactly<InvalidOperationException>(() => element.ToXElement());
        Assert.ThrowsExactly<InvalidOperationException>(() => element.ToSystemXmlElement());
    }

    // ------------------------------------------------------------------ from System.Xml

    [TestMethod]
    public void ConvertsFromXmlDocumentAndXDocument()
    {
        XmlDocumentNode expected = XmlDocumentNode.Parse(Xml, s_keepAll);
        foreach ((string name, XmlDocumentNode actual) in new[]
        {
            ("XmlDocument", XmlDocumentNode.FromSystemXml(LoadSystemXml(Xml))),
            ("XDocument", XmlDocumentNode.FromXDocument(XDocument.Parse(Xml, LoadOptions.PreserveWhitespace))),
        })
        {
            Assert.IsTrue(XmlNode.DeepEquals(expected.DocumentElement, actual.DocumentElement), $"{name}: {actual.ToXmlString()}");
            Assert.AreEqual("utf-8", actual.Declaration!.Encoding, name);
            Assert.IsTrue(actual.Declaration.Standalone, name);
            Assert.HasCount(expected.ChildNodes.Count, actual.ChildNodes, name);
            Assert.AreEqual(expected.ToXmlString(), actual.ToXmlString(), name);
        }
    }

    [TestMethod]
    public void ElementsTakeTheDeclarationsTheyInherit()
    {
        Sxml.XmlDocument dom = LoadSystemXml(Xml);
        var ns = new Sxml.XmlNamespaceManager(dom.NameTable);
        ns.AddNamespace("d", "urn:default");
        XmlElementNode fromDom = XmlElementNode.FromSystemXml((Sxml.XmlElement)dom.SelectSingleNode("//d:Line", ns)!);

        XElement linqLine = XDocument.Parse(Xml).Descendants(XName.Get("Line", "urn:default")).First();
        XmlElementNode fromLinq = XmlElementNode.FromXElement(linqLine);

        foreach (XmlElementNode line in new[] { fromDom, fromLinq })
        {
            Assert.IsNull(line.Parent);
            Assert.AreEqual("urn:default", line.GetNamespaceUri());
            Assert.AreEqual("urn:orders", line.LookupNamespace("o"));
            Assert.AreEqual("http://www.w3.org/2001/XMLSchema-instance", line.LookupNamespace("xsi"));
            Assert.AreEqual("o:Special", line.GetAttribute("xsi:type"));
            Assert.AreEqual("2", line.Text);
        }
    }

    [TestMethod]
    public void TreesBuiltInCodeGetDeclarations()
    {
        // System.Xml: names in namespaces, no xmlns attributes anywhere.
        var dom = new Sxml.XmlDocument();
        Sxml.XmlElement root = dom.CreateElement("p", "Root", "urn:p");
        dom.AppendChild(root);
        Sxml.XmlAttribute attribute = dom.CreateAttribute("q", "attr", "urn:q");
        attribute.Value = "1";
        root.Attributes.Append(attribute);
        root.AppendChild(dom.CreateElement("Plain"))!.InnerText = "x";
        root.AppendChild(dom.CreateElement("p", "Inner", "urn:p"));

        XmlElementNode fromDom = XmlElementNode.FromSystemXml(root);
        XmlElementNode reparsed = XmlNode.Parse(fromDom.ToXmlString());
        Assert.AreEqual("urn:p", reparsed.GetNamespaceUri());
        Assert.AreEqual("urn:q", reparsed.LookupNamespace("q"));
        Assert.AreEqual("1", reparsed.GetAttribute("q:attr"));
        Assert.AreEqual(string.Empty, reparsed.Element("Plain")!.GetNamespaceUri());

        // LINQ to XML: the same, with an attribute namespace that has no prefix anywhere.
        XNamespace p = "urn:p";
        var linq = new XElement(p + "Root",
            new XAttribute(XNamespace.Get("urn:q") + "attr", "1"),
            new XElement("Plain", "x"),
            new XElement(p + "Inner"));
        XmlElementNode fromLinq = XmlElementNode.FromXElement(linq);
        XElement back = XElement.Parse(fromLinq.ToXmlString());
        Assert.AreEqual(p + "Root", back.Name);
        Assert.AreEqual("1", back.Attribute(XNamespace.Get("urn:q") + "attr")!.Value);
        Assert.AreEqual(XName.Get("Plain"), back.Elements().First().Name);
        Assert.AreEqual(p + "Inner", back.Elements().Last().Name);
    }

    [TestMethod]
    public void EntityReferencesBecomeTheirContent()
    {
        const string WithEntity = "<!DOCTYPE r [<!ENTITY e \"expanded\">]><r>a &e; b</r>";
        var dom = new Sxml.XmlDocument { XmlResolver = null };
        dom.LoadXml(WithEntity); // XmlDocument keeps the reference as an XmlEntityReference node
        Assert.AreEqual(Sxml.XmlNodeType.EntityReference, dom.DocumentElement!.ChildNodes[1]!.NodeType);

        Assert.AreEqual("a expanded b", XmlDocumentNode.FromSystemXml(dom).DocumentElement!.GetText());
    }

    // ------------------------------------------------------------------ System.Xml readers and writers

    [TestMethod]
    public void WritesWhatSystemXmlsDomWrites()
    {
        Sxml.XmlDocument dom = LoadSystemXml(Xml);
        string expected = WriteWith(w => dom.DocumentElement!.WriteTo(w));

        XmlDocumentNode ours = XmlDocumentNode.Parse(Xml, s_keepAll);
        Assert.AreEqual(expected, WriteWith(w => ours.DocumentElement!.WriteTo(w)), "mutable");

        using XmlDocument readOnly = XmlDocument.Parse(Xml, s_keepAll);
        Assert.AreEqual(expected, WriteWith(w => readOnly.RootElement.WriteTo(w)), "read-only");

        // A whole document: the same nodes, and the declaration from WriteStartDocument.
        string document = WriteWith(w => ours.WriteTo(w));
        Assert.AreEqual(WriteWith(w => dom.WriteTo(w)).Replace("<?xml version=\"1.0\" encoding=\"utf-8\" standalone=\"yes\"?>", string.Empty), document);
        Assert.AreEqual(document, WriteWith(w => readOnly.WriteTo(w)));

        var withDeclaration = new StringBuilder();
        using (Sxml.XmlWriter writer = Sxml.XmlWriter.Create(withDeclaration))
        {
            ours.WriteTo(writer);
        }

        Assert.IsTrue(withDeclaration.ToString().StartsWith("<?xml version=\"1.0\" encoding=\"utf-16\" standalone=\"yes\"?>", StringComparison.Ordinal), withDeclaration.ToString());
    }

    [TestMethod]
    public void WritesIntoOtherDocuments()
    {
        XmlElementNode line = XmlNode.Parse("<a xmlns:s=\"urn:s\"><b><c t=\"s:T\">x</c></b></a>").Element("b")!.Element("c")!;
        var target = new XDocument(new XElement("Holder"));
        using (Sxml.XmlWriter writer = target.Root!.CreateWriter())
        {
            line.WriteTo(writer);
        }

        XElement written = target.Root!.Elements().Single();
        Assert.AreEqual("c", written.Name.LocalName);
        Assert.AreEqual("urn:s", written.GetNamespaceOfPrefix("s")!.NamespaceName);

        // Leaves of the read-only DOM.
        using XmlDocument readOnly = XmlDocument.Parse("<r>text<!--c--><?p d?><![CDATA[x]]></r>");
        string leaves = WriteWith(w =>
        {
            w.WriteStartElement("r");
            foreach (XmlElement child in readOnly.RootElement.EnumerateChildren())
            {
                child.WriteTo(w);
            }

            w.WriteEndElement();
        });
        Assert.AreEqual("<r>text<!--c--><?p d?><![CDATA[x]]></r>", leaves);
    }

    [TestMethod]
    public void ParsesFromSystemXmlReaders()
    {
        // An element: the reader is left after it, and inherited declarations come along.
        const string Outer = "<Outer xmlns:o=\"urn:orders\"><o:Item a=\"o:x\">1</o:Item><Next/></Outer>";
        using (Sxml.XmlReader reader = Sxml.XmlReader.Create(new StringReader(Outer)))
        {
            reader.ReadStartElement("Outer");
            XmlElementNode item = XmlNode.Parse(reader);
            Assert.AreEqual("o:Item", item.Name);
            Assert.AreEqual("urn:orders", item.GetNamespaceUri());
            Assert.AreEqual("Next", reader.LocalName);
        }

        // A document, with its declaration's encoding, DOCTYPE and top-level nodes.
        const string Document = "<?xml version=\"1.0\" encoding=\"utf-16\"?><!DOCTYPE r [<!ENTITY e \"boom\">]><!-- c --><r>&e;<x/></r><?after p?>";
        var settings = new Sxml.XmlReaderSettings { DtdProcessing = Sxml.DtdProcessing.Parse };
        using (Sxml.XmlReader reader = Sxml.XmlReader.Create(new StringReader(Document), settings))
        {
            XmlDocumentNode parsed = XmlDocumentNode.Parse(reader, s_keepAll);
            Assert.AreEqual("utf-16", parsed.Declaration!.Encoding);
            Assert.AreEqual("<!ENTITY e \"boom\">", parsed.DocumentType!.InternalSubset);
            Assert.AreEqual("boom", parsed.DocumentElement!.GetText(), "System.Xml's reader expanded the entity");
            Assert.HasCount(5, parsed.ChildNodes);
            Assert.IsTrue(reader.EOF);
        }

        using (Sxml.XmlReader reader = Sxml.XmlReader.Create(new StringReader(Document), settings))
        {
            using XmlDocument readOnly = XmlDocument.Parse(reader, s_keepAll);
            Assert.AreEqual("r", readOnly.RootElement.LocalName);
            Assert.IsNotNull(readOnly.DocumentType);
        }

        // The options still decide: a DOCTYPE is refused by default.
        using (Sxml.XmlReader reader = Sxml.XmlReader.Create(new StringReader(Document), settings))
        {
            Assert.ThrowsExactly<XmlException>(() => XmlDocumentNode.Parse(reader));
        }

        // LINQ to XML's reader of a tree built in code.
        var linq = new XDocument(new XElement(XNamespace.Get("urn:p") + "Root", new XElement("Plain")));
        using (Sxml.XmlReader reader = linq.CreateReader())
        {
            XmlDocumentNode parsed = XmlDocumentNode.Parse(reader);
            Assert.AreEqual("urn:p", parsed.DocumentElement!.GetNamespaceUri());
            Assert.AreEqual(string.Empty, parsed.DocumentElement.Element("Plain")!.GetNamespaceUri());
        }
    }

    // ------------------------------------------------------------------ System.Xml readers over the DOMs (CreateReader)

    [TestMethod]
    public void XmlDocumentLoadsFromTheReader()
    {
        XmlDocumentNode ours = XmlDocumentNode.Parse(Xml, s_keepAll);
        string expected = LoadSystemXml(Xml).OuterXml;

        var dom = new Sxml.XmlDocument { PreserveWhitespace = true };
        dom.Load(ours.CreateReader());
        Assert.AreEqual(expected, dom.OuterXml, "mutable");

        using XmlDocument readOnly = XmlDocument.Parse(Xml, s_keepAll);
        var fromReadOnly = new Sxml.XmlDocument { PreserveWhitespace = true };
        fromReadOnly.Load(readOnly.CreateReader());
        Assert.AreEqual(expected, fromReadOnly.OuterXml, "read-only");
    }

    [TestMethod]
    public void XDocumentLoadsFromTheReader()
    {
        XDocument expected = XDocument.Parse(Xml, LoadOptions.PreserveWhitespace);
        XDocument loaded = XDocument.Load(XmlDocumentNode.Parse(Xml, s_keepAll).CreateReader(), LoadOptions.PreserveWhitespace);
        Assert.IsTrue(XNode.DeepEquals(expected, loaded), loaded.ToString());
        Assert.AreEqual(expected.Declaration!.ToString(), loaded.Declaration!.ToString());

        const string WithDoctype = "<!DOCTYPE r PUBLIC \"-//X//Y\" \"r.dtd\" [<!ELEMENT r ANY>]><r/>";
        XDocument doctype = XDocument.Load(XmlDocumentNode.Parse(WithDoctype, s_keepAll).CreateReader());
        Assert.AreEqual("-//X//Y", doctype.DocumentType!.PublicId);
        Assert.AreEqual("r.dtd", doctype.DocumentType.SystemId);
        Assert.AreEqual("<!ELEMENT r ANY>", doctype.DocumentType.InternalSubset);
    }

    [TestMethod]
    public void NamesAreAtomizedAndScopesResolve()
    {
        XmlElementNode root = XmlDocumentNode.Parse(Xml, s_keepAll).DocumentElement!;
        using (Sxml.XmlReader reader = root.CreateReader())
        {
            Assert.IsTrue(reader.ReadToDescendant("Line", "urn:default"), "ReadToDescendant compares atomized names by reference");
            Assert.AreEqual("o:Special", reader.GetAttribute("type", "http://www.w3.org/2001/XMLSchema-instance"));
            Assert.AreEqual(2, reader.Depth); // Order 0, Lines 1, Line 2
            Assert.AreEqual("urn:orders", reader.LookupNamespace("o"));
        }

        // A subtree: prefixes declared above it resolve; the nodes come and go as in any reader.
        XmlElementNode line = root.Element("Lines")!.Element("Line")!;
        using (Sxml.XmlReader reader = line.CreateReader())
        {
            Assert.IsTrue(reader.Read());
            Assert.AreEqual(Sxml.XmlNodeType.Element, reader.NodeType);
            Assert.AreEqual(0, reader.Depth);
            Assert.AreEqual("urn:orders", reader.LookupNamespace("o"));
            IDictionary<string, string> scope = ((Sxml.IXmlNamespaceResolver)reader).GetNamespacesInScope(Sxml.XmlNamespaceScope.ExcludeXml);
            Assert.AreEqual("urn:orders", scope["o"]);
            Assert.AreEqual("urn:default", scope[string.Empty]);
            Assert.AreEqual("2", reader.ReadElementContentAsString());
            Assert.IsTrue(reader.EOF);
        }

        using (Sxml.XmlReader reader = new XmlCommentNode("c").CreateReader())
        {
            Assert.IsTrue(reader.Read());
            Assert.AreEqual(Sxml.XmlNodeType.Comment, reader.NodeType);
            Assert.IsFalse(reader.Read());
        }
    }

    [TestMethod]
    public void SerializersReadFromTheReader()
    {
        var person = new CompatPerson { Name = "Ann & <Co>", Age = 42, Rank = 3, Data = [1, 2, 3, 4], Numbers = [1, 2] };
        person.Tags.Add("a");
        var writer = new StringWriter();
        new Sxs.XmlSerializer(typeof(CompatPerson)).Serialize(writer, person);
        string expected = writer.ToString();
        XmlElementNode node = XmlNode.Parse(expected);

        // System.Xml's XmlSerializer compares names by reference with the ones it adds to the reader's NameTable.
        var theirs = (CompatPerson)new Sxs.XmlSerializer(typeof(CompatPerson)).Deserialize(node.CreateReader())!;
        var again = new StringWriter();
        new Sxs.XmlSerializer(typeof(CompatPerson)).Serialize(again, theirs);
        Assert.AreEqual(expected, again.ToString(), "System.Xml's XmlSerializer");

        CompatPerson? ours = XmlSerializer.Deserialize<CompatPerson>(node.CreateReader(), new XmlSerializerOptions(XmlSerializerDefaults.SystemXml));
        Assert.AreEqual(expected, XmlSerializer.Serialize(ours, new XmlSerializerOptions(XmlSerializerDefaults.SystemXml)), "XmlNext.Text.Xml");
    }

    [TestMethod]
    public void XsltAndValidationReadTheDom()
    {
        const string Stylesheet =
            "<xsl:stylesheet version=\"1.0\" xmlns:xsl=\"http://www.w3.org/1999/XSL/Transform\" xmlns:d=\"urn:default\" exclude-result-prefixes=\"d\">" +
            "<xsl:output omit-xml-declaration=\"yes\"/>" +
            "<xsl:template match=\"/\"><count><xsl:value-of select=\"count(//d:Line)\"/></count></xsl:template>" +
            "</xsl:stylesheet>";
        var transform = new Sxml.Xsl.XslCompiledTransform();
        using (Sxml.XmlReader stylesheet = Sxml.XmlReader.Create(new StringReader(Stylesheet)))
        {
            transform.Load(stylesheet);
        }

        var output = new StringWriter();
        transform.Transform(XmlDocumentNode.Parse(Xml, s_keepAll).CreateReader(), null, output);
        Assert.AreEqual("<count>2</count>", output.ToString());

        const string Schema =
            "<xs:schema xmlns:xs=\"http://www.w3.org/2001/XMLSchema\" targetNamespace=\"urn:v\" elementFormDefault=\"qualified\">" +
            "<xs:element name=\"n\" type=\"xs:int\"/></xs:schema>";
        var settings = new Sxml.XmlReaderSettings { ValidationType = Sxml.ValidationType.Schema };
        using (Sxml.XmlReader schema = Sxml.XmlReader.Create(new StringReader(Schema)))
        {
            settings.Schemas.Add(null, schema);
        }

        static void ReadAll(Sxml.XmlReader reader)
        {
            using (reader)
            {
                while (reader.Read())
                {
                }
            }
        }

        ReadAll(Sxml.XmlReader.Create(XmlNode.Parse("<n xmlns=\"urn:v\">5</n>").CreateReader(), settings));
        Assert.ThrowsExactly<Sxml.Schema.XmlSchemaValidationException>(() => ReadAll(Sxml.XmlReader.Create(XmlNode.Parse("<n xmlns=\"urn:v\">five</n>").CreateReader(), settings)));
    }

    // ------------------------------------------------------------------ System.Xml writers into the DOMs (CreateWriter)

    [TestMethod]
    public void XmlSerializerWritesIntoTheDom()
    {
        var person = new CompatPerson { Name = "Ann & <Co>", Age = 42, Data = [1, 2, 3, 4, 5], Numbers = [1, 2] };
        person.Tags.Add("a");
        var text = new StringWriter();
        new Sxs.XmlSerializer(typeof(CompatPerson)).Serialize(text, person);
        XmlElementNode expected = XmlNode.Parse(text.ToString());

        // byte[] goes through WriteBase64, which LINQ to XML's writer refuses.
        var document = new XmlDocumentNode();
        using (Sxml.XmlWriter writer = document.CreateWriter())
        {
            new Sxs.XmlSerializer(typeof(CompatPerson)).Serialize(writer, person);
        }

        Assert.IsTrue(XmlNode.DeepEquals(expected, document.DocumentElement), document.ToXmlString());

        var ours = new XmlDocumentNode();
        using (Sxml.XmlWriter writer = ours.CreateWriter())
        {
            XmlSerializer.Serialize(writer, person, new XmlSerializerOptions(XmlSerializerDefaults.SystemXml));
        }

        Assert.IsTrue(XmlNode.DeepEquals(expected, ours.DocumentElement), ours.ToXmlString());
    }

    [TestMethod]
    public void ElementWritersAppendWhatAStringWriterWouldWrite()
    {
        static void Write(Sxml.XmlWriter w)
        {
            w.WriteElementString("a", "1 & 2");
            w.WriteString("text ");
            w.WriteString("more");
            w.WriteStartElement("p", "b", "urn:p");
            w.WriteAttributeString("x", "y");
            w.WriteAttributeString("q", "z", "urn:q", "v");
            w.WriteStartElement("c", "urn:p");
            w.WriteCData("d");
            w.WriteEndElement();
            w.WriteEndElement();
            w.WriteComment("c");
            w.WriteProcessingInstruction("pi", "data");
        }

        var text = new StringBuilder();
        using (Sxml.XmlWriter writer = Sxml.XmlWriter.Create(text, new Sxml.XmlWriterSettings { ConformanceLevel = Sxml.ConformanceLevel.Fragment }))
        {
            Write(writer);
        }

        var element = new XmlElementNode("r");
        using (Sxml.XmlWriter writer = element.CreateWriter())
        {
            Write(writer);
        }

        Assert.IsTrue(XmlNode.DeepEquals(XmlNode.Parse("<r>" + text + "</r>"), element), element.ToXmlString());
        Assert.HasCount(5, element.ChildNodes); // a, one text node, p:b, comment, PI
    }

    [TestMethod]
    public void SystemXmlDomWritesIntoTheDom()
    {
        Sxml.XmlDocument dom = LoadSystemXml(Xml);
        var holder = new XmlElementNode("holder");
        using (Sxml.XmlWriter writer = holder.CreateWriter())
        {
            dom.DocumentElement!.WriteTo(writer);
        }

        Assert.IsTrue(XmlNode.DeepEquals(XmlDocumentNode.Parse(Xml, s_keepAll).DocumentElement, holder.ChildNodes[0]), holder.ToXmlString());

        // A whole document, with its declaration (XmlDocument.WriteTo writes it as an "xml" processing instruction).
        var document = new XmlDocumentNode();
        using (Sxml.XmlWriter writer = document.CreateWriter())
        {
            dom.WriteTo(writer);
        }

        XmlDocumentNode expectedDocument = XmlDocumentNode.Parse(Xml, s_keepAll);
        Assert.AreEqual("utf-8", document.Declaration!.Encoding);
        Assert.IsTrue(document.Declaration.Standalone);
        Assert.HasCount(expectedDocument.ChildNodes.Count, document.ChildNodes);
        Assert.IsTrue(XmlNode.DeepEquals(expectedDocument.DocumentElement, document.DocumentElement), document.ToXmlString()); // attribute order may differ
    }

    [TestMethod]
    public void WritersKnowTheNamespacesInScope()
    {
        var target = XmlNode.Parse("<r xmlns=\"urn:x\" xmlns:p=\"urn:p\"/>");
        using (Sxml.XmlWriter writer = target.CreateWriter())
        {
            writer.WriteElementString("inX", "urn:x", "1");  // the default namespace is in scope: no declaration
            writer.WriteElementString("p", "inP", "urn:p", "2"); // so is p
            writer.WriteElementString("none", string.Empty, "3"); // needs xmlns=""
        }

        Assert.AreEqual("<r xmlns=\"urn:x\" xmlns:p=\"urn:p\"><inX>1</inX><p:inP>2</p:inP><none xmlns=\"\">3</none></r>", target.ToXmlString());
        Assert.AreEqual(string.Empty, target.Element("none")!.GetNamespaceUri());
    }
}
