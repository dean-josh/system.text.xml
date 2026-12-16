using System.Buffers;
using System.IO;
using System.IO.Pipelines;
using System.Text;
using XmlNext.Text.Xml;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Tests;

/// <summary>Covers the <see cref="PipeReader"/> / <see cref="PipeWriter"/> overloads and streaming conversion of non-UTF-8 input.</summary>
[TestClass]
public class PipeTests
{
    /// <summary>Returns at most <c>chunk</c> bytes per read.</summary>
    private sealed class TrickleStream(byte[] data, int chunk) : MemoryStream(data)
    {
        public int Reads { get; private set; }

        public override int Read(byte[] buffer, int offset, int count)
        {
            Reads++;
            return base.Read(buffer, offset, Math.Min(count, chunk));
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            Task.FromResult(Read(buffer, offset, count));

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Reads++;
            return new ValueTask<int>(base.Read(buffer.Span.Slice(0, Math.Min(buffer.Length, chunk))));
        }
    }

    private static List<Person> CreatePeople(int count, string prefix = "Person ")
    {
        var people = new List<Person>();
        for (int i = 0; i < count; i++)
        {
            people.Add(new Person { Name = prefix + i, Age = i });
        }

        return people;
    }

    private static string PeopleXml(int count, string prefix = "Person ", string declaration = "<?xml version=\"1.0\"?>")
    {
        var sb = new StringBuilder(declaration).Append("\n<People>\n");
        for (int i = 0; i < count; i++)
        {
            sb.Append($"  <Person><Name>{prefix}{i}</Name><Age>{i}</Age></Person>\n");
        }

        return sb.Append("</People>\n").ToString();
    }

    /// <summary>A reader that hands out the data in many small segments.</summary>
    private static PipeReader SmallSegments(byte[] data) =>
        PipeReader.Create(new MemoryStream(data), new StreamPipeReaderOptions(bufferSize: 16, minimumReadSize: 8));

    private static async Task<byte[]> ReadToEnd(PipeReader reader)
    {
        while (true)
        {
            ReadResult result = await reader.ReadAsync();
            if (result.IsCompleted)
            {
                byte[] bytes = result.Buffer.ToArray();
                reader.AdvanceTo(result.Buffer.End);
                return bytes;
            }

            reader.AdvanceTo(result.Buffer.Start, result.Buffer.End);
        }
    }

    private static async Task<List<T?>> ReadAll<T>(IAsyncEnumerable<T?> items)
    {
        var list = new List<T?>();
        await foreach (T? item in items)
        {
            list.Add(item);
        }

        return list;
    }

    // ------------------------------------------------------------------ PipeWriter

    [TestMethod]
    public async Task SerializeAsyncWritesToThePipe()
    {
        List<Person> people = CreatePeople(500);
        var pipe = new Pipe();
        await XmlSerializer.SerializeAsync(pipe.Writer, people);
        await pipe.Writer.CompleteAsync();

        Assert.AreSequenceEqual(XmlSerializer.SerializeToUtf8Bytes(people), await ReadToEnd(pipe.Reader));

        var untyped = new Pipe();
        await XmlSerializer.SerializeAsync(untyped.Writer, people[0], typeof(Person));
        await untyped.Writer.CompleteAsync();
        Assert.AreSequenceEqual(XmlSerializer.SerializeToUtf8Bytes(people[0]), await ReadToEnd(untyped.Reader));
    }

    // ------------------------------------------------------------------ PipeReader

    [TestMethod]
    public async Task DeserializeAsyncReadsThePipeToCompletion()
    {
        List<Person> people = CreatePeople(300);
        byte[] data = XmlSerializer.SerializeToUtf8Bytes(people);

        List<Person>? back = await XmlSerializer.DeserializeAsync<List<Person>>(SmallSegments(data));
        Assert.HasCount(300, back!);
        Assert.AreEqual("Person 299", back![299].Name);

        object? untyped = await XmlSerializer.DeserializeAsync(SmallSegments(XmlSerializer.SerializeToUtf8Bytes(people[7])), typeof(Person));
        Assert.AreEqual(7, ((Person)untyped!).Age);
    }

    [TestMethod]
    public async Task DeserializeAsyncEnumerableReadsThePipe()
    {
        List<Person?> people = await ReadAll(XmlSerializer.DeserializeAsyncEnumerable<Person>(SmallSegments(Encoding.UTF8.GetBytes(PeopleXml(50)))));

        Assert.HasCount(50, people);
        Assert.AreEqual("Person 49", people[49]!.Name);
    }

    [TestMethod]
    public async Task ItemsArriveBeforeThePipeIsComplete()
    {
        byte[] data = Encoding.UTF8.GetBytes(PeopleXml(200));
        int half = data.Length / 2;
        var pipe = new Pipe();

        await pipe.Writer.WriteAsync(data.AsMemory(0, half));
        await using IAsyncEnumerator<Person?> items = XmlSerializer.DeserializeAsyncEnumerable<Person>(pipe.Reader).GetAsyncEnumerator();
        Assert.IsTrue(await items.MoveNextAsync()); // the writer is still open
        Assert.AreEqual("Person 0", items.Current!.Name);

        await pipe.Writer.WriteAsync(data.AsMemory(half));
        await pipe.Writer.CompleteAsync();
        int count = 1;
        while (await items.MoveNextAsync())
        {
            count++;
        }

        Assert.AreEqual(200, count);
    }

    [TestMethod]
    public async Task CanceledPipeReadsThrow()
    {
        var pipe = new Pipe();
        ValueTask<Person?> pending = XmlSerializer.DeserializeAsync<Person>(pipe.Reader);
        pipe.Reader.CancelPendingRead();
        await Assert.ThrowsAsync<OperationCanceledException>(async () => await pending);
    }

    // ------------------------------------------------------------------ streaming conversion

    public static IEnumerable<object[]> Encodings =>
    [
        [new UnicodeEncoding(bigEndian: false, byteOrderMark: true), true],
        [new UnicodeEncoding(bigEndian: true, byteOrderMark: true), true],
        [new UnicodeEncoding(bigEndian: false, byteOrderMark: false), false], // detected from "<?"
        [new UTF32Encoding(bigEndian: false, byteOrderMark: true), true],
    ];

    [TestMethod]
    [DynamicData(nameof(Encodings))]
    public async Task NonUtf8InputIsConvertedInChunks(Encoding encoding, bool withPreamble)
    {
        // Names with characters outside the BMP (surrogate pairs) and non-ASCII text, split at every possible point.
        string xml = PeopleXml(40, "Pérson 😀 ", "<?xml version=\"1.0\" encoding=\"" + encoding.WebName + "\"?>");
        byte[] data = [.. withPreamble ? encoding.GetPreamble() : Array.Empty<byte>(), .. encoding.GetBytes(xml)];

        foreach (int chunk in new[] { 1, 3, 7, 64, 5000 })
        {
            List<Person?> people = await ReadAll(XmlSerializer.DeserializeAsyncEnumerable<Person>(new TrickleStream(data, chunk)));
            Assert.HasCount(40, people);
            Assert.AreEqual("Pérson 😀 39", people[39]!.Name);
            Assert.AreEqual(39, people[39]!.Age);
        }

        List<Person?> fromPipe = await ReadAll(XmlSerializer.DeserializeAsyncEnumerable<Person>(SmallSegments(data)));
        Assert.HasCount(40, fromPipe);
    }

    [TestMethod]
    public async Task ConvertedInputStreams()
    {
        // About 2.6 MB of UTF-16: the first item must arrive after only a few reads.
        byte[] data = [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(PeopleXml(20_000))];
        var stream = new TrickleStream(data, 4096);
        await foreach (Person? first in XmlSerializer.DeserializeAsyncEnumerable<Person>(stream))
        {
            Assert.AreEqual("Person 0", first!.Name);
            Assert.IsLessThan(10, stream.Reads);
            break;
        }
    }

    [TestMethod]
    public async Task InvalidConvertedInputIsRejected()
    {
        // UTF-16 with a dangling odd byte at the end.
        byte[] data = [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(PeopleXml(2)), 0x41];
        await Assert.ThrowsAsync<XmlException>(() => ReadAll(XmlSerializer.DeserializeAsyncEnumerable<Person>(new TrickleStream(data, 7))));
    }
}
