using System.Text;
using XmlNext.Text.Xml.Serialization;
using XmlNext.Text.Xml.Serialization.Metadata;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Sxml = System.Xml;
using Sxs = System.Xml.Serialization;

namespace XmlNext.Text.Xml.Tests;

// The serializer over System.Xml's XmlReader and XmlWriter. The expected results come from System.Xml's own
// XmlSerializer on the same reader or writer (differential tests), never from hand-written XML.

[XmlInclude(typeof(InteropCircle))]
public class InteropShape
{
    public string? Name { get; set; }
}

[XmlType(Namespace = "urn:shapes")]
public class InteropCircle : InteropShape
{
    public double Radius { get; set; }
}

[XmlRoot(Namespace = "urn:drawings")]
public class InteropDrawing
{
    public InteropShape? Shape { get; set; }

    public System.Xml.XmlQualifiedName? Kind { get; set; }
}

public class InteropLine
{
    public string? Sku { get; set; }

    public int Quantity { get; set; }

    public string? Note { get; set; }
}

[XmlSerializable(typeof(InteropDrawing))]
[XmlSerializable(typeof(InteropLine))]
[XmlSerializable(typeof(List<InteropLine>))]
internal partial class InteropContext : XmlSerializerContext
{
}

[TestClass]
public class SystemXmlInteropTests
{
    private static readonly XmlSerializerOptions s_preset = new(XmlSerializerDefaults.SystemXml);

    // ------------------------------------------------------------------ helpers

    /// <summary>A line break in text only for writing tests: System.Xml's readers normalize it, so it would not read back.</summary>
    private static CompatPerson CreatePerson(string name = "Ann & <Co>", bool lineBreak = false)
    {
        var person = new CompatPerson
        {
            Name = name,
            Initial = 'A',
            Age = 42,
            Rank = 3,
            Born = new DateTime(2026, 10, 11, 9, 30, 0),
            Seen = new DateTimeOffset(2026, 10, 11, 9, 30, 0, TimeSpan.FromHours(2)),
            Amount = 12.50m,
            Ratio = 0.1,
            Active = true,
            Data = [1, 2, 3],
            Favorite = CompatColor.Blue,
            Numbers = [1, 2],
        };
        person.Tags.Add("a");
        person.Tags.Add(lineBreak ? "b\r\nc" : "b c");
        return person;
    }

    private static string Write(Sxml.XmlWriterSettings settings, Action<Sxml.XmlWriter> write)
    {
        var text = new StringBuilder();
        using (Sxml.XmlWriter writer = Sxml.XmlWriter.Create(text, settings))
        {
            write(writer);
        }

        return text.ToString();
    }

    private static async Task<string> WriteAsync(Sxml.XmlWriterSettings settings, Func<Sxml.XmlWriter, Task> write)
    {
        var text = new StringBuilder();
        using (Sxml.XmlWriter writer = Sxml.XmlWriter.Create(text, settings))
        {
            await write(writer);
            if (settings.Async)
            {
                await writer.FlushAsync();
            }
            else
            {
                writer.Flush();
            }
        }

        return text.ToString();
    }

    private static string SystemXmlWrite<T>(T value)
    {
        var writer = new StringWriter();
        new Sxs.XmlSerializer(typeof(T)).Serialize(writer, value);
        return writer.ToString();
    }

    private static Sxml.XmlReader CreateReader(string xml, bool async = false) =>
        Sxml.XmlReader.Create(new StringReader(xml), new Sxml.XmlReaderSettings { Async = async });

    private static XmlTypeInfo<T> Generated<T>(XmlSerializerContext context) => (XmlTypeInfo<T>)context.GetTypeInfo(typeof(T))!;

    private static IEnumerable<Sxml.XmlWriterSettings> WriterSettings()
    {
        yield return new Sxml.XmlWriterSettings { Indent = true };
        yield return new Sxml.XmlWriterSettings { Indent = false };
        yield return new Sxml.XmlWriterSettings { Indent = true, OmitXmlDeclaration = true, IndentChars = "\t" };
        yield return new Sxml.XmlWriterSettings { NamespaceHandling = Sxml.NamespaceHandling.OmitDuplicates };
        yield return new Sxml.XmlWriterSettings { NewLineHandling = Sxml.NewLineHandling.Entitize };
    }

    // ------------------------------------------------------------------ writing

    [TestMethod]
    public void WritesWhatXmlSerializerWritesToTheSameWriter()
    {
        CompatPerson person = CreatePerson(lineBreak: true);
        foreach (Sxml.XmlWriterSettings settings in WriterSettings())
        {
            string expected = Write(settings, w => new Sxs.XmlSerializer(typeof(CompatPerson)).Serialize(w, person));
            Assert.AreEqual(expected, Write(settings, w => XmlSerializer.Serialize(w, person, s_preset)), "reflection");
            Assert.AreEqual(expected, Write(settings, w => XmlSerializer.Serialize(w, person, Generated<CompatPerson>(CompatPresetContext.Default))), "generated");
            Assert.AreEqual(expected, Write(settings, w => XmlSerializer.Serialize(w, (object)person, typeof(CompatPerson), s_preset)), "non-generic");
        }
    }

    [TestMethod]
    public void WritesAtTheWritersPositionWithoutADeclaration()
    {
        CompatPerson first = CreatePerson("one");
        CompatPerson second = CreatePerson("two");
        var settings = new Sxml.XmlWriterSettings { Indent = true };

        string Batch(Action<Sxml.XmlWriter, CompatPerson> write) => Write(settings, w =>
        {
            w.WriteStartDocument();
            w.WriteStartElement("Batch", "urn:batch");
            w.WriteAttributeString("xmlns", "xsi", null, "http://www.w3.org/2001/XMLSchema-instance");
            write(w, first);
            write(w, second);
            w.WriteEndElement();
        });

        string expected = Batch((w, p) => new Sxs.XmlSerializer(typeof(CompatPerson)).Serialize(w, p));
        Assert.AreEqual(expected, Batch((w, p) => XmlSerializer.Serialize(w, p, s_preset)));
    }

    [TestMethod]
    public void WritesIntoLinqToXmlAndXmlDocument()
    {
        CompatPerson person = CreatePerson();
        person.Data = null; // XmlSerializer writes byte[] with WriteBase64, which LINQ to XML's writer does not support

        var expectedX = new XDocument();
        using (Sxml.XmlWriter w = expectedX.CreateWriter())
        {
            new Sxs.XmlSerializer(typeof(CompatPerson)).Serialize(w, person);
        }

        var ourX = new XDocument();
        using (Sxml.XmlWriter w = ourX.CreateWriter())
        {
            XmlSerializer.Serialize(w, person, s_preset);
        }

        Assert.AreEqual(expectedX.ToString(), ourX.ToString());

        var expectedDom = new Sxml.XmlDocument();
        using (Sxml.XmlWriter w = expectedDom.CreateNavigator()!.AppendChild())
        {
            new Sxs.XmlSerializer(typeof(CompatPerson)).Serialize(w, person);
        }

        var ourDom = new Sxml.XmlDocument();
        using (Sxml.XmlWriter w = ourDom.CreateNavigator()!.AppendChild())
        {
            XmlSerializer.Serialize(w, person, s_preset);
        }

        Assert.AreEqual(expectedDom.OuterXml, ourDom.OuterXml);
    }

    [TestMethod]
    public void SystemXmlModelsWriteTheSameDocument()
    {
        var invoice = new SxInvoice
        {
            Number = "INV-1",
            Customer = "Contoso",
            Quantity = 3,
            Note = null,
            Total = 10.5m,
            TotalSpecified = true,
            Extra = 7,
            Payload = new SxPayload { Code = "P" },
            Lines = [new SxLine { Sku = "A", Text = "first" }],
        };
        invoice.Notes.Add("n1");

        var settings = new Sxml.XmlWriterSettings { Indent = true };
        string expected = Write(settings, w => new Sxs.XmlSerializer(typeof(SxInvoice)).Serialize(w, invoice));
        string ours = Write(settings, w => XmlSerializer.Serialize(w, invoice));
        Assert.IsTrue(XNode.DeepEquals(Infoset(expected), Infoset(ours)), $"XmlSerializer: {expected}\nXmlNext.Text.Xml: {ours}");
    }

    [TestMethod]
    public void StreamsIntoTheWriterInSmallPieces()
    {
        var lines = new List<InteropLine>();
        for (int i = 0; i < 300; i++)
        {
            lines.Add(new InteropLine { Sku = "SKU-" + i, Quantity = i, Note = new string('x', i % 50) + " & <" + i + ">" });
        }

        XElement expected = XElement.Parse(XmlSerializer.Serialize(lines));
        foreach (int bufferSize in new[] { 1, 7, 100, 4096 })
        {
            var options = new XmlSerializerOptions { DefaultBufferSize = bufferSize };
            string ours = Write(new Sxml.XmlWriterSettings(), w => XmlSerializer.Serialize(w, lines, options));
            Assert.IsTrue(XNode.DeepEquals(expected, XDocument.Parse(ours).Root), $"buffer {bufferSize}");
        }
    }

    [TestMethod]
    public async Task WritesAsynchronously()
    {
        CompatPerson person = CreatePerson();
        var settings = new Sxml.XmlWriterSettings { Indent = true, Async = true };
        string expected = Write(new Sxml.XmlWriterSettings { Indent = true }, w => new Sxs.XmlSerializer(typeof(CompatPerson)).Serialize(w, person));

        Assert.AreEqual(expected, await WriteAsync(settings, w => XmlSerializer.SerializeAsync(w, person, s_preset)), "async writer");
        Assert.AreEqual(expected, await WriteAsync(new Sxml.XmlWriterSettings { Indent = true }, w => XmlSerializer.SerializeAsync(w, person, s_preset)), "synchronous writer");
        Assert.AreEqual(expected, await WriteAsync(settings, w => XmlSerializer.SerializeAsync(w, person, new XmlSerializerOptions(s_preset) { DefaultBufferSize = 5 })), "small buffer");
    }

    // ------------------------------------------------------------------ reading

    [TestMethod]
    public void ReadsWhatXmlSerializerReadsFromEveryReaderKind()
    {
        string xml = SystemXmlWrite(CreatePerson());
        var readers = new (string Name, Func<Sxml.XmlReader> Create)[]
        {
            ("XmlReader.Create", () => CreateReader(xml)),
            ("XmlNodeReader", () =>
            {
                var document = new Sxml.XmlDocument();
                document.LoadXml(xml);
                return new Sxml.XmlNodeReader(document);
            }),
            ("XNode.CreateReader", () => XDocument.Parse(xml).CreateReader()),
        };

        foreach ((string name, Func<Sxml.XmlReader> create) in readers)
        {
            using (Sxml.XmlReader reader = create())
            {
                Assert.AreEqual(xml, SystemXmlWrite(XmlSerializer.Deserialize<CompatPerson>(reader, s_preset)), $"{name}, reflection");
            }

            using (Sxml.XmlReader reader = create())
            {
                Assert.AreEqual(xml, SystemXmlWrite(XmlSerializer.Deserialize(reader, Generated<CompatPerson>(CompatPresetContext.Default))), $"{name}, generated");
            }

            using (Sxml.XmlReader reader = create())
            {
                Assert.AreEqual(xml, SystemXmlWrite((CompatPerson)XmlSerializer.Deserialize(reader, typeof(CompatPerson), s_preset)!), $"{name}, non-generic");
            }
        }
    }

    [TestMethod]
    public void LeavesTheReaderWhereXmlSerializerLeavesIt()
    {
        string person = SystemXmlWrite(CreatePerson()).Substring("<?xml version=\"1.0\" encoding=\"utf-16\"?>".Length);
        string xml = $"<?xml version=\"1.0\"?><!-- c --><Batch>{person}<!-- between -->{person}<Tail /></Batch>";

        using Sxml.XmlReader theirs = CreateReader(xml);
        using Sxml.XmlReader ours = CreateReader(xml);
        theirs.ReadStartElement("Batch");
        ours.ReadStartElement("Batch");
        for (int i = 0; i < 2; i++)
        {
            theirs.MoveToContent();
            ours.MoveToContent();
            var expected = (CompatPerson)new Sxs.XmlSerializer(typeof(CompatPerson)).Deserialize(theirs)!;
            CompatPerson? actual = XmlSerializer.Deserialize<CompatPerson>(ours, s_preset);
            Assert.AreEqual(SystemXmlWrite(expected), SystemXmlWrite(actual));
            Assert.AreEqual(theirs.NodeType, ours.NodeType, $"item {i}");
            Assert.AreEqual(theirs.Name, ours.Name, $"item {i}");
        }

        ours.MoveToContent();
        Assert.AreEqual("Tail", ours.LocalName);
    }

    [TestMethod]
    public void StartsAtTheFirstElementOfANewReader()
    {
        string xml = "<?xml version=\"1.0\"?>\n<!-- before -->\n<?pi data?>\n<InteropLine><Sku>A</Sku><Quantity>2</Quantity></InteropLine>";
        using Sxml.XmlReader reader = CreateReader(xml);
        InteropLine? line = XmlSerializer.Deserialize<InteropLine>(reader);
        Assert.AreEqual("A", line!.Sku);
        Assert.AreEqual(2, line.Quantity);
        Assert.IsTrue(reader.EOF);
    }

    [TestMethod]
    public void NamespacesDeclaredOnAncestorsStillApply()
    {
        // Every prefix is declared on <Outer>, two levels above the value: xsi:type="s:InteropCircle" and the QName text
        // "k:round" need those declarations.
        var options = new XmlSerializerOptions
        {
            Namespaces = new XmlSerializerNamespaces
            {
                { "d", "urn:drawings" },
                { "s", "urn:shapes" },
                { "k", "urn:kinds" },
                { "xsi", "http://www.w3.org/2001/XMLSchema-instance" },
            },
        };

        foreach (bool withKind in new[] { true, false })
        {
            var drawing = new InteropDrawing
            {
                Shape = new InteropCircle { Name = "c", Radius = 2.5 },
                Kind = withKind ? new System.Xml.XmlQualifiedName("round", "urn:kinds") : null,
            };

            XElement inner = XElement.Parse(XmlSerializer.Serialize(drawing, options));
            var outer = new XElement("Outer", inner.Attributes().Where(a => a.IsNamespaceDeclaration), new XElement("Middle"));
            inner.Attributes().Where(a => a.IsNamespaceDeclaration).Remove();
            outer.Element("Middle")!.Add(inner);
            string xml = outer.ToString();
            Assert.IsFalse(xml.Substring(xml.IndexOf("<Middle", StringComparison.Ordinal)).Contains("xmlns"), xml);

            // System.Xml's reader lists the declarations in scope; LINQ to XML's does not, so with it only prefixes in names
            // and attribute values are found (a QName in text, Kind, is not: left out there).
            var readers = new List<(string Name, Sxml.XmlReader Reader)> { ("XmlReader", CreateReader(xml)) };
            if (!withKind)
            {
                readers.Add(("XNode reader", XDocument.Parse(xml).CreateReader()));
            }

            foreach ((string name, Sxml.XmlReader reader) in readers)
            {
                using (reader)
                {
                    MoveToElement(reader, "InteropDrawing", "urn:drawings", xml);
                    InteropDrawing? read = XmlSerializer.Deserialize<InteropDrawing>(reader, options);
                    var circle = AssertEx.IsType<InteropCircle>(read!.Shape);
                    Assert.AreEqual(2.5, circle.Radius, name);
                    Assert.AreEqual(drawing.Kind, read.Kind, name);
                }
            }
        }
    }

    [TestMethod]
    public void NamesWithoutDeclarationsGetThem()
    {
        // Built in code: no xmlns attributes anywhere, so the XNode reader reports namespaces without declarations (and an
        // attribute in a namespace without a prefix).
        XNamespace drawings = "urn:drawings";
        var document = new XDocument(new XElement(drawings + "InteropDrawing",
            new XAttribute(XNamespace.Get("urn:other") + "extra", "1"),
            new XElement(drawings + "Shape", new XElement(drawings + "Name", "n"))));

        using Sxml.XmlReader reader = document.CreateReader();
        InteropDrawing? read = XmlSerializer.Deserialize<InteropDrawing>(reader);
        Assert.AreEqual("n", read!.Shape!.Name);
    }

    [TestMethod]
    public void EntitiesAreWhatTheReaderReports()
    {
        const string Xml = "<!DOCTYPE InteropLine [<!ENTITY sku \"FROM-DTD\">]><InteropLine><Sku>&sku;</Sku><Quantity>1</Quantity></InteropLine>";
        using Sxml.XmlReader reader = Sxml.XmlReader.Create(new StringReader(Xml), new Sxml.XmlReaderSettings { DtdProcessing = Sxml.DtdProcessing.Parse });
        Assert.AreEqual("FROM-DTD", XmlSerializer.Deserialize<InteropLine>(reader)!.Sku);

        using Sxml.XmlReader prohibiting = CreateReader(Xml);
        var error = Assert.ThrowsExactly<XmlException>(() => XmlSerializer.Deserialize<InteropLine>(prohibiting));
        Assert.IsInstanceOfType<Sxml.XmlException>(error.InnerException);
    }

    [TestMethod]
    public void ErrorsHaveThePathAndTheLineOfTheOriginal()
    {
        // Lines of the System.Xml reader's document (IXmlLineInfo), not of the library's copy: the start of the copied
        // node the error is in (the value's text, or its end tag). Byte positions of the original are not known.
        const string Xml = "<InteropLine>\n  <Sku>A</Sku>\n  <Quantity>many</Quantity>\n</InteropLine>";
        using Sxml.XmlReader reader = CreateReader(Xml);
        var error = Assert.ThrowsExactly<XmlException>(() => XmlSerializer.Deserialize<InteropLine>(reader));
        Assert.IsTrue(error.Path?.StartsWith("/InteropLine/Quantity", StringComparison.Ordinal) == true, error.Path);
        Assert.AreEqual(2L, error.LineNumber, error.Message);
        Assert.IsTrue(error.CharPositionInLine >= "  <Quantity>".Length && error.CharPositionInLine <= "  <Quantity>many".Length, error.CharPositionInLine?.ToString());
        Assert.IsNull(error.BytePositionInLine);

        using Sxml.XmlReader streamed = CreateReader(Xml);
        var streamedError = Assert.ThrowsExactly<XmlException>(
            () => XmlSerializer.Deserialize<InteropLine>(streamed, new XmlSerializerOptions { DefaultBufferSize = 8 }));
        Assert.AreEqual(2L, streamedError.LineNumber, streamedError.Message);
        Assert.IsTrue(streamedError.CharPositionInLine >= "  <Quantity>".Length && streamedError.CharPositionInLine <= "  <Quantity>many".Length, streamedError.CharPositionInLine?.ToString());

        // An error of the System.Xml reader itself keeps its position (made zero-based).
        using Sxml.XmlReader malformed = CreateReader("<InteropLine>\n<Sku>A</Skew></InteropLine>");
        var wrapped = Assert.ThrowsExactly<XmlException>(() => XmlSerializer.Deserialize<InteropLine>(malformed));
        Assert.IsInstanceOfType<Sxml.XmlException>(wrapped.InnerException);
        Assert.AreEqual(((Sxml.XmlException)wrapped.InnerException!).LineNumber - 1L, wrapped.LineNumber);
    }

    [TestMethod]
    public void ReadsLargeElementsInSmallPieces()
    {
        var lines = new List<InteropLine>();
        for (int i = 0; i < 2000; i++)
        {
            lines.Add(new InteropLine { Sku = "S" + i, Quantity = i, Note = i % 3 == 0 ? new string('n', 300) : null });
        }

        string xml = XmlSerializer.Serialize(lines, new XmlSerializerOptions { WriteIndented = true });
        foreach (int bufferSize in new[] { 1, 64, 1000, 16 * 1024 })
        {
            using Sxml.XmlReader reader = CreateReader(xml);
            List<InteropLine>? read = XmlSerializer.Deserialize<List<InteropLine>>(reader, new XmlSerializerOptions { DefaultBufferSize = bufferSize });
            Assert.AreEqual(XmlSerializer.Serialize(lines), XmlSerializer.Serialize(read), $"buffer {bufferSize}");
        }
    }

    [TestMethod]
    public async Task ReadsAsynchronously()
    {
        string xml = SystemXmlWrite(CreatePerson());
        foreach (bool asyncReader in new[] { true, false })
        {
            using Sxml.XmlReader reader = CreateReader(xml, asyncReader);
            CompatPerson? read = await XmlSerializer.DeserializeAsync<CompatPerson>(reader, new XmlSerializerOptions(s_preset) { DefaultBufferSize = 16 });
            Assert.AreEqual(xml, SystemXmlWrite(read), asyncReader ? "async reader" : "synchronous reader");
        }

        using Sxml.XmlReader generated = CreateReader(xml, async: true);
        Assert.AreEqual(xml, SystemXmlWrite(await XmlSerializer.DeserializeAsync(generated, Generated<CompatPerson>(CompatPresetContext.Default))));
    }

    [TestMethod]
    public async Task ReadsItemsOneAtATime()
    {
        string items = string.Concat(Enumerable.Range(0, 50).Select(i => $"<InteropLine><Sku>S{i}</Sku><Quantity>{i}</Quantity></InteropLine>"));
        string xml = $"<Outer><Lines>{items}</Lines><After /></Outer>";
        foreach (bool asyncReader in new[] { true, false })
        {
            using Sxml.XmlReader reader = CreateReader(xml, asyncReader);
            reader.ReadToDescendant("Lines");
            var read = new List<InteropLine?>();
            await foreach (InteropLine? line in XmlSerializer.DeserializeAsyncEnumerable<InteropLine>(reader, new XmlSerializerOptions { DefaultBufferSize = 100 }))
            {
                read.Add(line);
            }

            Assert.HasCount(50, read);
            Assert.AreEqual("S49", read[49]!.Sku);
            Assert.AreEqual("After", reader.LocalName);
        }
    }

    [TestMethod]
    public void RoundTripsThroughBothLibraries()
    {
        var drawing = new InteropDrawing { Shape = new InteropCircle { Name = "c", Radius = 1 }, Kind = new System.Xml.XmlQualifiedName("k", "urn:kinds") };
        string xml = Write(new Sxml.XmlWriterSettings(), w => XmlSerializer.Serialize(w, drawing, Generated<InteropDrawing>(InteropContext.Default)));
        using Sxml.XmlReader reader = CreateReader(xml);
        InteropDrawing? read = XmlSerializer.Deserialize(reader, Generated<InteropDrawing>(InteropContext.Default));
        Assert.AreEqual(XmlSerializer.Serialize(drawing), XmlSerializer.Serialize(read));
    }

    /// <summary>Reads to the first element with the name (fails with the document when there is none).</summary>
    private static void MoveToElement(Sxml.XmlReader reader, string localName, string namespaceUri, string xml)
    {
        while (reader.Read())
        {
            if (reader.NodeType == Sxml.XmlNodeType.Element && reader.LocalName == localName && reader.NamespaceURI == namespaceUri)
            {
                return;
            }
        }

        Assert.Fail($"No element {{{namespaceUri}}}{localName} in: {xml}");
    }

    /// <summary>The document without namespace declarations and with <c>xsi:type</c> values resolved, so prefixes do not matter.</summary>
    private static XDocument Infoset(string xml)
    {
        XDocument document = XDocument.Parse(xml);
        XNamespace xsi = "http://www.w3.org/2001/XMLSchema-instance";
        List<XElement> elements = document.Descendants().ToList();
        foreach (XElement element in elements)
        {
            if (element.Attribute(xsi + "type") is { } type)
            {
                string value = type.Value;
                int colon = value.IndexOf(':');
                XNamespace ns = colon < 0 ? element.GetDefaultNamespace() : element.GetNamespaceOfPrefix(value.Substring(0, colon)) ?? XNamespace.None;
                type.Value = "{" + ns.NamespaceName + "}" + value.Substring(colon + 1);
            }
        }

        foreach (XElement element in elements)
        {
            element.Attributes().Where(a => a.IsNamespaceDeclaration).Remove();
        }

        document.Declaration = null;
        return document;
    }
}

[TestClass]
public class DateTimeOffsetFormatCompatibilityTests
{
    [TestMethod]
    public void WrittenAsSystemXmlWritesThem()
    {
        DateTimeOffset[] values =
        [
            default,
            DateTimeOffset.MaxValue,
            new DateTimeOffset(2026, 11, 22, 9, 30, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 11, 22, 9, 30, 0, 123, TimeSpan.Zero),
            new DateTimeOffset(2026, 11, 22, 9, 30, 0, TimeSpan.FromHours(2)),
            new DateTimeOffset(2026, 11, 22, 9, 30, 0, TimeSpan.FromMinutes(-330)),
            new DateTimeOffset(2026, 11, 22, 9, 30, 0, 5, TimeSpan.FromHours(14)),
        ];

        foreach (DateTimeOffset value in values)
        {
            string expected = System.Xml.XmlConvert.ToString(value);
            Assert.AreEqual(expected, XmlConvert.ToString(value), value.ToString("O"));
            DateTimeOffset parsed = XmlConvert.ToDateTimeOffset(expected);
            Assert.AreEqual(value, parsed, expected);
            Assert.AreEqual(value.Offset, parsed.Offset, expected);
            Assert.AreEqual(value, System.Xml.XmlConvert.ToDateTimeOffset(XmlConvert.ToString(value)), expected);
        }
    }
}

