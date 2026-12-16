using System.Buffers;
using System.Text;
using XmlNext.Text.Xml;
using XmlNext.Text.Xml.Serialization;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Tests;

[XmlRoot("Order", Namespace = "urn:orders")]
public class NsOrder
{
    [XmlAttribute("code", Namespace = "urn:ext")]
    public string? Code { get; set; }

    public string? Name { get; set; }

    public int Qty { get; set; }
}

public class NsNil
{
    public string? Name { get; set; }
}

[TestClass]
public class NamespaceTests
{
    private const string XsiUri = "http://www.w3.org/2001/XMLSchema-instance";
    private const string Xsi = "xmlns:xsi=\"" + XsiUri + "\"";

    private static string Write(XmlWriterOptions options, Action<Utf8XmlWriter> write)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8XmlWriter(buffer, options))
        {
            write(writer);
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    // ------------------------------------------------------------------ writer

    [TestMethod]
    public void WriterOmitDropsDeclarationsAndPrefixes()
    {
        string xml = Write(new XmlWriterOptions { NamespaceHandling = XmlNamespaceHandling.Omit }, w =>
        {
            w.WriteStartElement("p", "root", "urn:p");
            w.WriteAttributeString("p:a", "1");
            w.WriteNamespaceDeclaration("q", "urn:q");
            w.WriteNamespaceDeclaration(null, "urn:d");
            w.WriteStartElement("child", "urn:x");
            w.WriteEndElement();
            w.WriteEndElement();
        });

        Assert.AreEqual("""<root a="1"><child /></root>""", xml);
    }

    [TestMethod]
    public void WriterOmitKeepsXmlAndXsiAttributes()
    {
        string xml = Write(new XmlWriterOptions { NamespaceHandling = XmlNamespaceHandling.Omit }, w =>
        {
            w.WriteStartElement("r");
            w.WriteAttributeString("xml:lang", "en");
            w.WriteAttributeString("xsi:nil", "true");
            w.WriteNamespaceDeclaration("xsi", XsiUri);
            w.WriteEndElement();
        });

        Assert.AreEqual($"""<r xml:lang="en" xsi:nil="true" {Xsi} />""", xml);
    }

    [TestMethod]
    public void WriterUsesPresetPrefixesDeclaredOnRootInOrder()
    {
        var options = new XmlWriterOptions
        {
            Namespaces = new XmlNamespaceList { { "b", "urn:b" }, { "a", "urn:a" } },
        };

        string xml = Write(options, w =>
        {
            w.WriteStartElement("root", "urn:b");
            w.WriteStartElement("x", null);      // inherits urn:b
            w.WriteStartElement("y", "urn:a");
            w.WriteStartElement("z", "urn:c");   // no preset: default namespace declaration
            w.WriteEndElement();
            w.WriteEndElement();
            w.WriteEndElement();
            w.WriteEndElement();
        });

        Assert.AreEqual("""<b:root xmlns:b="urn:b" xmlns:a="urn:a"><b:x><a:y><z xmlns="urn:c" /></a:y></b:x></b:root>""", xml);
    }

    [TestMethod]
    public void WriterRejectsConflictingDeclarationOnSameElement()
    {
        Assert.ThrowsExactly<InvalidOperationException>(() => Write(default, w =>
        {
            w.WriteStartElement("r");
            w.WriteNamespaceDeclaration("p", "urn:1");
            w.WriteNamespaceDeclaration("p", "urn:2");
        }));
    }

    [TestMethod]
    public void NamespaceListReplacesInPlaceAndValidates()
    {
        var list = new XmlNamespaceList
        {
            { "a", "urn:a" },
            { "b", "urn:b" },
            { "a", "urn:a2" }
        };
        Assert.AreSequenceEqual(["a", "b"], (System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Select(list, p => p.Key))).ToList());
        Assert.AreEqual("urn:a2", list.LookupNamespace("a"));
        Assert.AreEqual("b", list.LookupPrefix("urn:b"));
        Assert.ThrowsExactly<ArgumentException>(() => list.Add("x:y", "urn:x"));
        Assert.ThrowsExactly<ArgumentException>(() => list.Add("xmlns", "urn:x"));
    }

    // ------------------------------------------------------------------ serializer

    [TestMethod]
    public void SerializerUsesExactPrefixesInGivenOrder()
    {
        var options = new XmlSerializerOptions
        {
            WriteNullAsNil = true,
            Namespaces = new XmlSerializerNamespaces
            {
                { "xsi", XsiUri },
                { "o", "urn:orders" },
                { "e", "urn:ext" },
            },
        };

        string xml = XmlSerializer.Serialize(new NsOrder { Code = "c", Qty = 2 }, options);
        Assert.AreEqual($"""<o:Order {Xsi} xmlns:o="urn:orders" xmlns:e="urn:ext" e:code="c"><o:Name xsi:nil="true" /><o:Qty>2</o:Qty></o:Order>""", xml);

        NsOrder back = XmlSerializer.Deserialize<NsOrder>(xml)!;
        Assert.AreEqual("c", back.Code);
        Assert.IsNull(back.Name);
        Assert.AreEqual(2, back.Qty);
    }

    [TestMethod]
    public void SerializerCanRenameTheXsiPrefix()
    {
        var options = new XmlSerializerOptions
        {
            WriteNullAsNil = true,
            Namespaces = new XmlSerializerNamespaces { { "i", XsiUri } },
        };

        string xml = XmlSerializer.Serialize(new NsNil(), options);
        Assert.AreEqual($"""<NsNil xmlns:i="{XsiUri}"><Name i:nil="true" /></NsNil>""", xml);
        Assert.IsNull(XmlSerializer.Deserialize<NsNil>(xml)!.Name);
    }

    [TestMethod]
    public void SerializerDefaultNamespaceCanBePositioned()
    {
        var options = new XmlSerializerOptions
        {
            Namespaces = new XmlSerializerNamespaces { { "xsi", XsiUri }, { "", "urn:orders" } },
        };

        string xml = XmlSerializer.Serialize(new NsOrder { Qty = 2 }, options);
        Assert.AreEqual($"""<Order {Xsi} xmlns="urn:orders"><Qty>2</Qty></Order>""", xml);
    }

    [TestMethod]
    public void SerializerOmitWritesNoNamespacesExceptXsiWhereNeeded()
    {
        var options = new XmlSerializerOptions
        {
            NamespaceHandling = XmlNamespaceHandling.Omit,
            WriteNullAsNil = true,
        };

        string xml = XmlSerializer.Serialize(new NsOrder { Code = "c", Qty = 2 }, options);
        Assert.AreEqual($"""<Order code="c"><Name xsi:nil="true" {Xsi} /><Qty>2</Qty></Order>""", xml);

        string plain = XmlSerializer.Serialize(new NsOrder { Code = "c", Name = "n", Qty = 2 }, new XmlSerializerOptions { NamespaceHandling = XmlNamespaceHandling.Omit });
        Assert.AreEqual("""<Order code="c"><Name>n</Name><Qty>2</Qty></Order>""", plain);
    }

    [TestMethod]
    public void IgnoreNamespacesOnReadMatchesByLocalName()
    {
        const string xml = """<Order code="c"><Name>n</Name><Qty>2</Qty></Order>""";

        Assert.Throws<Exception>(() => XmlSerializer.Deserialize<NsOrder>(xml));

        var options = new XmlSerializerOptions { IgnoreNamespacesOnRead = true };
        NsOrder back = XmlSerializer.Deserialize<NsOrder>(xml, options)!;
        Assert.AreEqual("c", back.Code);
        Assert.AreEqual("n", back.Name);
        Assert.AreEqual(2, back.Qty);

        NsOrder other = XmlSerializer.Deserialize<NsOrder>("""<Order xmlns="urn:other"><Qty>3</Qty></Order>""", options)!;
        Assert.AreEqual(3, other.Qty);
    }

    // ------------------------------------------------------------------ well-known namespaces

    [TestMethod]
    public void WellKnownNamespaceConstantsMatchTheirUtf8Bytes()
    {
        Assert.AreEqual(XmlNamespaces.Xml, Encoding.UTF8.GetString(XmlNamespaces.XmlUtf8));
        Assert.AreEqual(XmlNamespaces.Xmlns, Encoding.UTF8.GetString(XmlNamespaces.XmlnsUtf8));
        Assert.AreEqual(XmlNamespaces.Xsi, Encoding.UTF8.GetString(XmlNamespaces.XsiUtf8));
        Assert.AreEqual(XmlNamespaces.Xsd, Encoding.UTF8.GetString(XmlNamespaces.XsdUtf8));
    }

    [TestMethod]
    public void ReaderAndDocumentReturnTheConstantInstances()
    {
        byte[] data = Encoding.UTF8.GetBytes($"""<i:r xmlns:i="{XsiUri}" xmlns:s="{XmlNamespaces.Xsd}" i:nil="true"><s:x /></i:r>""");
        var reader = new Utf8XmlReader(data);
        Assert.IsTrue(reader.Read());
        Assert.AreSame(XmlNamespaces.Xsi, reader.GetNamespaceUri());
        Assert.IsTrue(reader.TryGetAttribute("nil"u8, XmlNamespaces.XsiUtf8, out string? nil));
        Assert.AreEqual("true", nil);
        Assert.IsFalse(reader.TryGetAttribute("nil"u8, XmlNamespaces.XsdUtf8, out _));
        while (reader.Read() && reader.TokenType != XmlTokenType.StartElement) { }
        Assert.AreSame(XmlNamespaces.Xsd, reader.GetNamespaceUri());

        using XmlDocument doc = XmlDocument.Parse(data);
        Assert.AreSame(XmlNamespaces.Xsi, doc.RootElement.NamespaceUri);
    }

    [TestMethod]
    public void NilIsDetectedWithWhitespaceAndOne()
    {
        Assert.IsNull(XmlSerializer.Deserialize<NsNil>($"""<NsNil><Name xsi:nil=" true " {Xsi} /></NsNil>""")!.Name);
        Assert.IsNull(XmlSerializer.Deserialize<NsNil>($"""<NsNil><Name xsi:nil="1" {Xsi} /></NsNil>""")!.Name);
    }

    [TestMethod]
    public void NamespaceOptionsAreCopied()
    {
        var options = new XmlSerializerOptions { NamespaceHandling = XmlNamespaceHandling.Omit, IgnoreNamespacesOnRead = true };
        var copy = new XmlSerializerOptions(options);
        Assert.AreEqual(XmlNamespaceHandling.Omit, copy.NamespaceHandling);
        Assert.IsTrue(copy.IgnoreNamespacesOnRead);
    }
}
