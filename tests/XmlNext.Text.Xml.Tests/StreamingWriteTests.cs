using System.IO;
using System.IO.Pipelines;
using System.Text;
using XmlNext.Text.Xml;
using XmlNext.Text.Xml.Serialization;
using XmlNext.Text.Xml.Serialization.Metadata;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Tests;

public class ThrowingItem
{
    public int Id { get; set; }

    public string Value
    {
        get => Id == 3 ? throw new FormatException("Item 3 cannot be written.") : "v" + Id;
        set { }
    }
}

public class ThrowingHolder
{
    public List<ThrowingItem> Items { get; set; } = [];
}

/// <summary>
/// Streaming serialization: <c>Serialize(Stream)</c>, <c>SerializeAsync(Stream)</c> and <c>SerializeAsync(PipeWriter)</c>
/// write in passes (objects and collections stop between child elements for a flush). The output must be identical to
/// the in-memory serialization for every buffer size.
/// </summary>
[TestClass]
public class StreamingWriteTests
{
    private static readonly int[] s_bufferSizes = [1, 7, 64, 100_000];

    /// <summary>Records the size of every write.</summary>
    private sealed class RecordingStream : MemoryStream
    {
        public List<int> Writes { get; } = [];

        public override void Write(byte[] buffer, int offset, int count)
        {
            Writes.Add(count);
            base.Write(buffer, offset, count);
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            Writes.Add(buffer.Length);
            base.Write(buffer);
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            Write(buffer, offset, count);
            return Task.CompletedTask;
        }

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Write(buffer.Span);
            return default;
        }
    }

    private static async Task<byte[]> ReadToEnd(PipeReader reader)
    {
        var bytes = new List<byte>();
        while (true)
        {
            ReadResult result = await reader.ReadAsync();
            foreach (ReadOnlyMemory<byte> segment in result.Buffer)
            {
                bytes.AddRange(segment.ToArray());
            }

            reader.AdvanceTo(result.Buffer.End);
            if (result.IsCompleted)
            {
                await reader.CompleteAsync();
                return [.. bytes];
            }
        }
    }

    private static async Task AssertSameAsInMemory<T>(T value, XmlSerializerOptions? options = null)
    {
        options ??= new XmlSerializerOptions();
        string expected = Encoding.UTF8.GetString(XmlSerializer.SerializeToUtf8Bytes(value, options));

        foreach (int size in s_bufferSizes)
        {
            var sized = new XmlSerializerOptions(options) { DefaultBufferSize = size };

            var sync = new MemoryStream();
            XmlSerializer.Serialize(sync, value, sized);
            Assert.AreEqual(expected, Encoding.UTF8.GetString(sync.ToArray()), $"Serialize(Stream), buffer {size}");

            var async = new MemoryStream();
            await XmlSerializer.SerializeAsync(async, value, sized);
            Assert.AreEqual(expected, Encoding.UTF8.GetString(async.ToArray()), $"SerializeAsync(Stream), buffer {size}");

            var untyped = new MemoryStream();
            await XmlSerializer.SerializeAsync(untyped, value, typeof(T), sized);
            Assert.AreEqual(expected, Encoding.UTF8.GetString(untyped.ToArray()), $"SerializeAsync(Stream, Type), buffer {size}");

            var pipe = new Pipe();
            Task<byte[]> reading = ReadToEnd(pipe.Reader);
            await XmlSerializer.SerializeAsync(pipe.Writer, value, sized);
            await pipe.Writer.CompleteAsync();
            Assert.AreEqual(expected, Encoding.UTF8.GetString(await reading), $"SerializeAsync(PipeWriter), buffer {size}");
        }
    }

    [TestMethod]
    public async Task ObjectsCollectionsAndValues()
    {
        await AssertSameAsInMemory(new Person { Name = "Ann", Age = 30 });
        await AssertSameAsInMemory(new Order { Id = 7, Customer = "C & co", Lines = [new Line { Sku = "a", Quantity = 2 }, new Line { Sku = "b" }], Tags = ["x", "y"] });
        await AssertSameAsInMemory(new List<Person> { new() { Name = "A" }, new() { Name = "B", Age = 2 } });
        await AssertSameAsInMemory(new Person[] { new() { Name = "A" } });
        await AssertSameAsInMemory(new DictionaryHolder { Counts = new() { ["a"] = 1, ["b"] = 2 } });
        await AssertSameAsInMemory(new Size { Width = 3, Height = 4 });
        await AssertSameAsInMemory(new List<List<int>> { new() { 1, 2 }, new(), new() { 3 } });
        await AssertSameAsInMemory(new List<Person?> { null, new() { Name = "after null" } });
        await AssertSameAsInMemory(42);
        await AssertSameAsInMemory<Person?>(null);
        await AssertSameAsInMemory(new Order());
    }

    [TestMethod]
    public async Task PolymorphismChoicesAndInlineCollections()
    {
        await AssertSameAsInMemory(new Zoo { Animals = [new Dog { Name = "d", Barks = true }, new Cat { Name = "c", Lives = 9 }, new Animal { Name = "a" }] });
        await AssertSameAsInMemory<Animal>(new Dog { Name = "root", Barks = true });
        await AssertSameAsInMemory(new Drawing { Shapes = [new Circle { Radius = 1 }, new Square { Side = 2 }] });
        await AssertSameAsInMemory(new Library { Items = [new Novel { Title = "t", Author = "a" }, new Manual { Title = "m", Version = 2 }] });
        await AssertSameAsInMemory(new ChoiceHolder { Value = "5", Kind = ValueKind.number });
        await AssertSameAsInMemory(XmlSerializer.Deserialize<Extensible>("""<Extensible a="1"><Known>k</Known><X>y</X></Extensible>""")!);
        await AssertSameAsInMemory(new NamespacedDoc { Plain = "p", Other = "o", Attr = "a", Local = "l" });
    }

    [TestMethod]
    public async Task OptionsAreHonoured()
    {
        Order order = new() { Id = 1, Customer = "c", Lines = [new Line { Sku = "a" }, new Line { Sku = "b" }], Tags = ["t"] };
        await AssertSameAsInMemory(order, new XmlSerializerOptions { WriteIndented = true, WriteXmlDeclaration = true });
        await AssertSameAsInMemory(new Person { Name = null! }, new XmlSerializerOptions { WriteNullAsNil = true });

        var shared = new RefNode { Name = "shared" };
        var nodes = new List<RefNode> { shared, new() { Name = "other", Next = shared }, shared };
        await AssertSameAsInMemory(nodes, new XmlSerializerOptions { ReferenceHandler = XmlReferenceHandler.Preserve });

        var cycle = new RefNode { Name = "a" };
        cycle.Next = new RefNode { Name = "b", Next = cycle };
        await AssertSameAsInMemory(cycle, new XmlSerializerOptions { ReferenceHandler = XmlReferenceHandler.IgnoreCycles });
    }

    [TestMethod]
    public async Task GeneratedContractsStream()
    {
        var order = new Order { Id = 7, Lines = [new Line { Sku = "a" }, new Line { Sku = "b" }] };
        string expected = XmlSerializer.Serialize(order, TestXmlContext.Default.Order);
        var stream = new MemoryStream();
        await XmlSerializer.SerializeAsync(stream, order, TestXmlContext.Default.Order);
        Assert.AreEqual(expected, Encoding.UTF8.GetString(stream.ToArray()));
    }

    [TestMethod]
    public async Task LargeDocumentsAreWrittenInChunks()
    {
        var people = new List<Person>();
        for (int i = 0; i < 50_000; i++)
        {
            people.Add(new Person { Name = "Person " + i, Age = i });
        }

        var options = new XmlSerializerOptions(); // 16 KB buffer
        var stream = new RecordingStream();
        await XmlSerializer.SerializeAsync(stream, people, options);

        Assert.IsGreaterThan(50, stream.Writes.Count);
        Assert.IsLessThan(32 * 1024, stream.Writes.Max()); // never the whole document (about 2.5 MB) at once
        Assert.AreEqual(Encoding.UTF8.GetString(XmlSerializer.SerializeToUtf8Bytes(people, options)), Encoding.UTF8.GetString(stream.ToArray()));

        var sync = new RecordingStream();
        XmlSerializer.Serialize(sync, people, options);
        Assert.IsGreaterThan(50, sync.Writes.Count);
    }

    [TestMethod]
    public async Task ErrorsHaveTheSamePath()
    {
        var holder = new ThrowingHolder { Items = [new() { Id = 1 }, new() { Id = 2 }, new() { Id = 3 }] };
        XmlException inMemory = Assert.ThrowsExactly<XmlException>(() => XmlSerializer.SerializeToUtf8Bytes(holder));
        XmlException streamed = await Assert.ThrowsExactlyAsync<XmlException>(
            () => XmlSerializer.SerializeAsync(new MemoryStream(), holder, new XmlSerializerOptions { DefaultBufferSize = 1 }));

        Assert.AreEqual(inMemory.Message, streamed.Message);
        Assert.AreEqual(inMemory.Path, streamed.Path);
    }

    [TestMethod]
    public void BufferSizeMustBePositive()
    {
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new XmlSerializerOptions { DefaultBufferSize = 0 });
        Assert.AreEqual(16 * 1024, new XmlSerializerOptions().DefaultBufferSize);
        Assert.AreEqual(5, new XmlSerializerOptions(new XmlSerializerOptions { DefaultBufferSize = 5 }).DefaultBufferSize);
    }
}
