using System.IO;
using System.IO.Pipelines;
using System.Text;
using XmlNext.Text.Xml;
using XmlNext.Text.Xml.Nodes;
using XmlNext.Text.Xml.Serialization;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Tests;

/// <summary>Records the position of the stream being read when it is deserialized.</summary>
public class PositionProbeItem : IXmlOnDeserialized
{
    /// <summary>The stream being read (one test at a time: tests within a class do not run in parallel).</summary>
    internal static Stream? Source;

    public string? Name { get; set; }

    [XmlIgnore]
    public long PositionWhenRead { get; private set; } = -1;

    public void OnDeserialized() => PositionWhenRead = Source?.Position ?? -1;
}

public class ProbeHolder
{
    public List<PositionProbeItem> Items { get; set; } = [];
}

public class NestedItem
{
    [XmlAttribute]
    public int Id { get; set; }

    public List<NestedItem> NestedItems { get; set; } = []; // items named like the collection's items, inside them
}

public class TrickyItem
{
    [XmlAttribute]
    public string? Note { get; set; }

    public string? Body { get; set; }
}

/// <summary>
/// Streaming deserialization of a single value: <c>Deserialize(Stream)</c>, <c>DeserializeAsync(Stream)</c> and
/// <c>DeserializeAsync(PipeReader)</c> read objects and collections part-way as the input arrives. The result must be the
/// same as reading the document in one go, however the input is split.
/// </summary>
[TestClass]
public class StreamingReadTests
{
    private static readonly int[] s_chunks = [1, 3, 7, 64];

    /// <summary>Returns at most <c>chunk</c> bytes per read.</summary>
    private sealed class TrickleStream(byte[] data, int chunk) : MemoryStream(data)
    {
        public int Reads { get; private set; }

        public override int Read(byte[] buffer, int offset, int count)
        {
            Reads++;
            return base.Read(buffer, offset, Math.Min(count, chunk));
        }

        public override int Read(Span<byte> buffer)
        {
            Reads++;
            return base.Read(buffer.Slice(0, Math.Min(buffer.Length, chunk)));
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            Task.FromResult(Read(buffer, offset, count));

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            new(Read(buffer.Span));
    }

    /// <summary>
    /// Reads <paramref name="xml"/> through every streaming entry point with tiny chunks and a 1-byte buffer size (so the
    /// one-buffer shortcut is never taken), and compares the result with in-memory deserialization by serializing both.
    /// </summary>
    private static async Task AssertStreamsLikeInMemory<T>(string xml, XmlSerializerOptions? options = null)
    {
        options ??= new XmlSerializerOptions();
        byte[] data = Encoding.UTF8.GetBytes(xml);
        string expected = XmlSerializer.Serialize(XmlSerializer.Deserialize<T>(xml, options), options);
        var streaming = new XmlSerializerOptions(options) { DefaultBufferSize = 1 };

        foreach (int chunk in s_chunks)
        {
            T? sync = XmlSerializer.Deserialize<T>(new TrickleStream(data, chunk), streaming);
            Assert.AreEqual(expected, XmlSerializer.Serialize(sync, options), $"Deserialize(Stream), chunk {chunk}");

            T? async = await XmlSerializer.DeserializeAsync<T>(new TrickleStream(data, chunk), streaming);
            Assert.AreEqual(expected, XmlSerializer.Serialize(async, options), $"DeserializeAsync(Stream), chunk {chunk}");

            object? untyped = await XmlSerializer.DeserializeAsync(new TrickleStream(data, chunk), typeof(T), streaming);
            Assert.AreEqual(expected, XmlSerializer.Serialize((T?)untyped, options), $"DeserializeAsync(Stream, Type), chunk {chunk}");

            PipeReader pipe = PipeReader.Create(new TrickleStream(data, chunk), new StreamPipeReaderOptions(bufferSize: 16, minimumReadSize: 8));
            T? piped = await XmlSerializer.DeserializeAsync<T>(pipe, streaming);
            Assert.AreEqual(expected, XmlSerializer.Serialize(piped, options), $"DeserializeAsync(PipeReader), chunk {chunk}");
        }

        // The default buffer size: the one-buffer shortcut for small documents, streaming for large ones.
        T? defaults = await XmlSerializer.DeserializeAsync<T>(new TrickleStream(data, 4096), options);
        Assert.AreEqual(expected, XmlSerializer.Serialize(defaults, options), "DeserializeAsync(Stream), default buffer");
    }

    private static Order CreateOrder(int id, int lines)
    {
        var order = new Order { Id = id, Customer = "Customer & " + id, Tags = ["a", "b"] };
        for (int i = 0; i < lines; i++)
        {
            order.Lines.Add(new Line { Sku = "SKU-" + i, Quantity = i });
        }

        return order;
    }

    [TestMethod]
    public async Task ObjectsAndCollections()
    {
        await AssertStreamsLikeInMemory<Order>(XmlSerializer.Serialize(CreateOrder(1, 30)));
        await AssertStreamsLikeInMemory<List<Order>>(XmlSerializer.Serialize(new List<Order> { CreateOrder(1, 5), CreateOrder(2, 0), CreateOrder(3, 12) }));
        await AssertStreamsLikeInMemory<List<List<int>>>(XmlSerializer.Serialize(new List<List<int>> { new() { 1, 2 }, new(), new() { 3 } }));
        await AssertStreamsLikeInMemory<DictionaryHolder>(XmlSerializer.Serialize(new DictionaryHolder { Counts = new() { ["a"] = 1, ["b"] = 2 } }));
        await AssertStreamsLikeInMemory<List<Size>>(XmlSerializer.Serialize(new List<Size> { new() { Width = 1, Height = 2 }, new() { Width = 3 } }));
        await AssertStreamsLikeInMemory<Invoice>(XmlSerializer.Serialize(new Invoice { Amounts = [1.5m, 2m, 3.25m] }));
        await AssertStreamsLikeInMemory<List<CtorRecord>>(XmlSerializer.Serialize(new List<CtorRecord> { new(1, "a"), new(2, "b", 7) }));
        await AssertStreamsLikeInMemory<Bag>("<Bag><Items><int>1</int><int>2</int></Items></Bag>");
        await AssertStreamsLikeInMemory<List<Person?>>("""<ArrayOfPerson><Person xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xsi:nil="true"/><Person><Name>after</Name></Person></ArrayOfPerson>""");
    }

    [TestMethod]
    public async Task RunsOfCompleteItems()
    {
        // Larger chunks hold many complete items: they are read as one run per pass, which must stop before the incomplete
        // item at the end of the buffer, skip unmapped elements, and end at the collection's end element when it arrives.
        var indented = new XmlSerializerOptions { WriteIndented = true };
        string xml = XmlSerializer.Serialize(new List<Order> { CreateOrder(1, 200), CreateOrder(2, 0), CreateOrder(3, 57) }, indented)
            .Replace("<Line sku=\"SKU-1", "<Unknown a=\"1\">skip <x /><!-- c --></Unknown><Line sku=\"SKU-1");
        byte[] data = Encoding.UTF8.GetBytes(xml);
        string expected = XmlSerializer.Serialize(XmlSerializer.Deserialize<List<Order>>(xml, indented), indented);

        foreach (int bufferSize in new[] { 1, 100, 257, 4096 })
        {
            var options = new XmlSerializerOptions(indented) { DefaultBufferSize = bufferSize };
            foreach (int chunk in new[] { 33, 500, 5000 })
            {
                List<Order>? sync = XmlSerializer.Deserialize<List<Order>>(new TrickleStream(data, chunk), options);
                Assert.AreEqual(expected, XmlSerializer.Serialize(sync, indented), $"Deserialize(Stream), buffer {bufferSize}, chunk {chunk}");

                List<Order>? async = await XmlSerializer.DeserializeAsync<List<Order>>(new TrickleStream(data, chunk), options);
                Assert.AreEqual(expected, XmlSerializer.Serialize(async, indented), $"DeserializeAsync(Stream), buffer {bufferSize}, chunk {chunk}");
            }
        }

        // An invalid item value inside a run is reported with the item's path, as in memory.
        string invalid = xml.Replace("<Line sku=\"SKU-150\">150</Line>", "<Line sku=\"SKU-150\">x</Line>");
        Assert.AreNotEqual(xml, invalid);
        XmlException inMemory = Assert.ThrowsExactly<XmlException>(() => XmlSerializer.Deserialize<List<Order>>(invalid, indented));
        XmlException streamed = Assert.ThrowsExactly<XmlException>(
            () => XmlSerializer.Deserialize<List<Order>>(new TrickleStream(Encoding.UTF8.GetBytes(invalid), 5000), new XmlSerializerOptions(indented) { DefaultBufferSize = 4096 }));
        Assert.AreEqual(inMemory.Path, streamed.Path);
        Assert.AreEqual(inMemory.LineNumber, streamed.LineNumber);
        Assert.Contains("Line[150]", streamed.Path!);
    }

    [TestMethod]
    public async Task ItemsContainingElementsWithTheirName()
    {
        // The end tag of an item's name may close a nested element (an optimistic run's limit is then wrong and the item is
        // rolled back), and the last item may be incomplete at any point.
        var items = new List<NestedItem>();
        for (int i = 0; i < 30; i++)
        {
            var item = new NestedItem { Id = i };
            if (i % 3 == 0)
            {
                item.NestedItems.Add(new NestedItem { Id = 100 + i, NestedItems = [new NestedItem { Id = 200 + i }] });
            }

            items.Add(item);
        }

        string xml = XmlSerializer.Serialize(items);
        Assert.Contains("<NestedItem Id=\"100\"><NestedItems><NestedItem Id=\"200\"", xml);
        await AssertStreamsLikeInMemory<List<NestedItem>>(xml);

        byte[] data = Encoding.UTF8.GetBytes(xml);
        string expected = XmlSerializer.Serialize(XmlSerializer.Deserialize<List<NestedItem>>(xml));
        foreach (int bufferSize in new[] { 1, 64, 100, 257 })
        {
            foreach (int chunk in new[] { 13, 50, 400 })
            {
                List<NestedItem>? value = XmlSerializer.Deserialize<List<NestedItem>>(new TrickleStream(data, chunk), new XmlSerializerOptions { DefaultBufferSize = bufferSize });
                Assert.AreEqual(expected, XmlSerializer.Serialize(value), $"buffer {bufferSize}, chunk {chunk}");
            }
        }
    }

    [TestMethod]
    public async Task WhitespaceCommentsAndIndentation()
    {
        // The declaration must come first; a string serialized with WriteXmlDeclaration would declare utf-16.
        var indented = new XmlSerializerOptions { WriteIndented = true };
        string xml = XmlSerializer.Serialize(new List<Order> { CreateOrder(1, 4), CreateOrder(2, 3) }, indented);
        await AssertStreamsLikeInMemory<List<Order>>(
            "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<!-- before -->\n" + xml.Replace("<Lines>", "<Lines><!-- c --><?pi data?>") + "\n<!-- after -->\n", indented);
    }

    [TestMethod]
    public async Task MarkupThatLooksLikeTagsIsSkipped()
    {
        // '>' and '/>' inside attribute values, tags inside comments, CDATA and processing instructions: the scan that finds
        // incomplete elements must not be misled by them, however the input is split.
        var items = new List<TrickyItem>();
        for (int i = 0; i < 20; i++)
        {
            items.Add(new TrickyItem { Note = "n" + i, Body = "BODY" + i });
        }

        string xml = XmlSerializer.Serialize(items);
        for (int i = 0; i < 20; i++)
        {
            xml = xml.Replace($"Note=\"n{i}\"", $"Note=\"a > b /> 'q' {i}\"")
                     .Replace($">BODY{i}<", $"><![CDATA[<x></y></TrickyItem> {i}]]><")
                     .Replace($"</Body></TrickyItem>", "</Body><!-- <c> </TrickyItem> --><?pi <z> ?></TrickyItem>");
        }

        await AssertStreamsLikeInMemory<List<TrickyItem>>(xml);
        List<TrickyItem>? back = XmlSerializer.Deserialize<List<TrickyItem>>(new TrickleStream(Encoding.UTF8.GetBytes(xml), 5), new XmlSerializerOptions { DefaultBufferSize = 64 });
        Assert.AreEqual("a > b /> 'q' 19", back![19].Note);
        Assert.AreEqual("<x></y></TrickyItem> 19", back[19].Body);
    }

    [TestMethod]
    public void FrontierFindsIncompleteElements()
    {
        const string text = "<a><b x=\"1>2\" y='/>'/><c><!-- <d> --><![CDATA[</c>]]><?p <e>?></c><f><g>t";
        XmlElementFrontier frontier = XmlElementFrontier.Scan(Encoding.UTF8.GetBytes(text), 0);

        Assert.IsTrue(frontier.Valid);
        Assert.IsTrue(frontier.IsOpen(0));                          // <a>
        Assert.IsFalse(frontier.IsOpen(text.IndexOf("<b", StringComparison.Ordinal))); // self-closing, '>' and '/>' quoted
        Assert.IsFalse(frontier.IsOpen(text.IndexOf("<c>", StringComparison.Ordinal))); // markup inside is not tags
        Assert.IsTrue(frontier.IsOpen(text.IndexOf("<f>", StringComparison.Ordinal)));
        Assert.IsTrue(frontier.IsOpen(text.IndexOf("<g>", StringComparison.Ordinal)));
        Assert.AreEqual(text.IndexOf("<f>", StringComparison.Ordinal), frontier.NextOpenAfter(text.IndexOf("<c>", StringComparison.Ordinal)));

        // A partial tag at the end is not counted; markup the scan does not understand makes it fall back.
        Assert.AreEqual(1, XmlElementFrontier.Scan("<a><b x='>"u8, 0).Count);
        Assert.IsFalse(XmlElementFrontier.Scan("<a><!DOCTYPE x><b/></a>"u8, 0).Valid);
    }

    [TestMethod]
    public async Task PolymorphismChoicesAndInlineCollections()
    {
        await AssertStreamsLikeInMemory<Zoo>(XmlSerializer.Serialize(new Zoo { Animals = [new Dog { Name = "d", Barks = true }, new Cat { Name = "c", Lives = 9 }, new Animal { Name = "a" }] }));
        await AssertStreamsLikeInMemory<Animal>(XmlSerializer.Serialize<Animal>(new Dog { Name = "root", Barks = true }));
        await AssertStreamsLikeInMemory<Drawing>(XmlSerializer.Serialize(new Drawing { Shapes = [new Circle { Radius = 1 }, new Square { Side = 2 }, new Circle { Radius = 3 }] }));
        await AssertStreamsLikeInMemory<Library>(XmlSerializer.Serialize(new Library { Items = [new Novel { Title = "t", Author = "a" }, new Manual { Title = "m", Version = 2 }] }));
        await AssertStreamsLikeInMemory<ChoiceHolder>(XmlSerializer.Serialize(new ChoiceHolder { Value = "5", Kind = ValueKind.number }));
        await AssertStreamsLikeInMemory<Order>("<Order Id=\"1\"><Tags>x</Tags><Lines><Line sku=\"a\">1</Line></Lines><Tags>y</Tags><Tags>z</Tags></Order>");
    }

    [TestMethod]
    public async Task CapturedContentAndNamespaces()
    {
        await AssertStreamsLikeInMemory<Extensible>("""<Extensible a="1" b="2"><Known>k</Known><X><Deep>y</Deep></X><Y/></Extensible>""");
        await AssertStreamsLikeInMemory<Annotated>("""<Annotated><Name>n</Name><!-- note --><Extra a="1">t</Extra></Annotated>""");
        await AssertStreamsLikeInMemory<Paragraph>("""<Paragraph>Some <b>bold</b> and <i>italic</i> text.</Paragraph>""");
        await AssertStreamsLikeInMemory<Segments>("""<Segments>one<Mid>m</Mid>two</Segments>""");
        await AssertStreamsLikeInMemory<WithNamespaces>("""<WithNamespaces xmlns:p="urn:p" xmlns:q="urn:q" p:A="v"/>""");
        await AssertStreamsLikeInMemory<NamespacedDoc>(XmlSerializer.Serialize(new NamespacedDoc { Plain = "p", Other = "o", Attr = "a", Local = "l" }));
        await AssertStreamsLikeInMemory<Order>("<Order Id=\"1\"><Unknown><A>1</A></Unknown><Lines><Line sku=\"a\">1</Line></Lines></Order>");
    }

    [TestMethod]
    public async Task ReferencesCallbacksAndPopulate()
    {
        var preserve = new XmlSerializerOptions { ReferenceHandler = XmlReferenceHandler.Preserve };
        var shared = new RefNode { Name = "shared" };
        var nodes = new List<RefNode> { shared, new() { Name = "other", Next = shared }, shared };
        await AssertStreamsLikeInMemory<List<RefNode>>(XmlSerializer.Serialize(nodes, preserve), preserve);

        var cycle = new RefNode { Name = "a" };
        cycle.Next = new RefNode { Name = "b", Next = cycle };
        string cycleXml = XmlSerializer.Serialize(cycle, preserve);
        RefNode? back = await XmlSerializer.DeserializeAsync<RefNode>(new TrickleStream(Encoding.UTF8.GetBytes(cycleXml), 3), new XmlSerializerOptions(preserve) { DefaultBufferSize = 1 });
        Assert.AreSame(back, back!.Next!.Next);

        var populate = new XmlSerializerOptions { PreferredObjectCreationHandling = XmlObjectCreationHandling.Populate };
        await AssertStreamsLikeInMemory<PopSettings>("<PopSettings><Tags><string>x</string></Tags><Inner><B>5</B></Inner><Limits><Item><Key>z</Key><Value>3</Value></Item></Limits></PopSettings>", populate);

        string callbacks = "<ArrayOfCallbackModel><CallbackModel><Name>a</Name></CallbackModel><CallbackModel><Name>b</Name></CallbackModel></ArrayOfCallbackModel>";
        List<CallbackModel>? models = XmlSerializer.Deserialize<List<CallbackModel>>(new TrickleStream(Encoding.UTF8.GetBytes(callbacks), 1), new XmlSerializerOptions { DefaultBufferSize = 1 });
        Assert.AreSequenceEqual(["OnDeserializing:null", "OnDeserialized:b"], models![1].Log);
    }

    [TestMethod]
    public async Task LargeDocumentsAreReadAsTheyArrive()
    {
        var holder = new ProbeHolder();
        for (int i = 0; i < 50_000; i++)
        {
            holder.Items.Add(new PositionProbeItem { Name = "Item " + i });
        }

        byte[] data = XmlSerializer.SerializeToUtf8Bytes(holder); // about 2 MB
        var stream = new TrickleStream(data, 4096);
        PositionProbeItem.Source = stream;
        try
        {
            ProbeHolder? back = await XmlSerializer.DeserializeAsync<ProbeHolder>(stream);
            Assert.HasCount(50_000, back!.Items);
            Assert.AreEqual("Item 49999", back.Items[49_999].Name);
            Assert.IsLessThan(64 * 1024L, back.Items[0].PositionWhenRead); // read long before the end of the stream
            Assert.IsGreaterThan(data.Length - 64 * 1024L, back.Items[49_999].PositionWhenRead);
        }
        finally
        {
            PositionProbeItem.Source = null;
        }
    }

    [TestMethod]
    public async Task ValuesLargerThanTheBufferAreRead()
    {
        string big = new('x', 200_000);
        string xml = $"<ArrayOfPerson><Person><Name>{big}</Name></Person><Person><Name>b</Name></Person></ArrayOfPerson>";
        List<Person>? people = await XmlSerializer.DeserializeAsync<List<Person>>(new TrickleStream(Encoding.UTF8.GetBytes(xml), 1000), new XmlSerializerOptions { DefaultBufferSize = 64 });
        Assert.AreEqual(big, people![0].Name);
        Assert.AreEqual("b", people[1].Name);

        // A root that cannot be read part-way (here: a string) is read once complete.
        string text = await XmlSerializer.DeserializeAsync<string>(new TrickleStream(Encoding.UTF8.GetBytes($"<string>{big}</string>"), 1000), new XmlSerializerOptions { DefaultBufferSize = 64 }) ?? "";
        Assert.AreEqual(big, text);
    }

    [TestMethod]
    public async Task NonUtf8InputStreams()
    {
        string xml = XmlSerializer.Serialize(new List<Order> { CreateOrder(1, 20), CreateOrder(2, 20) });
        byte[] data = [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(xml)];
        List<Order>? orders = await XmlSerializer.DeserializeAsync<List<Order>>(new TrickleStream(data, 5), new XmlSerializerOptions { DefaultBufferSize = 1 });
        Assert.AreEqual(XmlSerializer.Serialize(XmlSerializer.Deserialize<List<Order>>(xml)), XmlSerializer.Serialize(orders));
    }

    [TestMethod]
    public async Task ErrorsMatchInMemoryDeserialization()
    {
        var sb = new StringBuilder("<ArrayOfOrder>\n");
        for (int i = 0; i < 20; i++)
        {
            sb.Append($"<Order Id=\"{i}\">\n<Lines><Line sku=\"a\">{(i == 17 ? "x" : "1")}</Line></Lines>\n</Order>\n");
        }

        string xml = sb.Append("</ArrayOfOrder>").ToString();
        XmlException inMemory = Assert.ThrowsExactly<XmlException>(() => XmlSerializer.Deserialize<List<Order>>(xml));
        foreach (int chunk in s_chunks)
        {
            XmlException streamed = await Assert.ThrowsExactlyAsync<XmlException>(
                async () => await XmlSerializer.DeserializeAsync<List<Order>>(new TrickleStream(Encoding.UTF8.GetBytes(xml), chunk), new XmlSerializerOptions { DefaultBufferSize = 1 }));

            Assert.AreEqual(inMemory.Path, streamed.Path, $"chunk {chunk}");
            Assert.AreEqual(inMemory.LineNumber, streamed.LineNumber, $"chunk {chunk}");
        }
    }

    [TestMethod]
    public async Task InvalidDocumentsAreRejected()
    {
        var tiny = new XmlSerializerOptions { DefaultBufferSize = 1 };
        foreach (string xml in new[]
        {
            "<ArrayOfPerson><Person><Name>a</Name></Person>",          // not closed
            "<ArrayOfPerson><Person><Name>a</Name></Person></ArrayOfPerson><Other/>", // two roots
            "<Wrong/>",                                                  // wrong root
            "",
            "<!-- only a comment -->",
        })
        {
            await Assert.ThrowsExactlyAsync<XmlException>(
                async () => await XmlSerializer.DeserializeAsync<List<Person>>(new TrickleStream(Encoding.UTF8.GetBytes(xml), 3), tiny));
        }
    }
}
