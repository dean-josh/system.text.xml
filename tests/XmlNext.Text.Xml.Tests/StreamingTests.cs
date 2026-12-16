using System.IO;
using System.Text;
using XmlNext.Text.Xml;
using XmlNext.Text.Xml.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Tests;

[XmlRoot("Item", Namespace = "urn:items")]
public class NsItem
{
    public int Id { get; set; }
}

/// <summary>Covers <c>XmlSerializer.DeserializeAsyncEnumerable</c>.</summary>
[TestClass]
public class StreamingTests
{
    /// <summary>Returns at most <c>chunk</c> bytes per read, so tokens and items are split across buffers.</summary>
    private sealed class TrickleStream(byte[] data, int chunk) : MemoryStream(data)
    {
        public int Reads { get; private set; }

        public override int Read(byte[] buffer, int offset, int count)
        {
            Reads++;
            return base.Read(buffer, offset, Math.Min(count, chunk));
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(Read(buffer, offset, count));
        }

        // The Memory overload (used on .NET Core) must trickle too: MemoryStream implements it without Read(byte[], ...).
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Reads++;
            return new ValueTask<int>(base.Read(buffer.Span.Slice(0, Math.Min(buffer.Length, chunk))));
        }
    }

    private static async Task<List<T?>> ReadAll<T>(Stream stream, XmlSerializerOptions? options = null, CancellationToken cancellationToken = default)
    {
        var items = new List<T?>();
        await foreach (T? item in XmlSerializer.DeserializeAsyncEnumerable<T>(stream, options, cancellationToken))
        {
            items.Add(item);
        }

        return items;
    }

    private static string People(int count)
    {
        var sb = new StringBuilder("<?xml version=\"1.0\"?>\n<!-- people -->\n<People>\n");
        for (int i = 0; i < count; i++)
        {
            sb.Append($"  <Person><Name>Person {i}</Name><Age>{i}</Age></Person>\n");
        }

        return sb.Append("</People>\n").ToString();
    }

    [TestMethod]
    public async Task ReadsEveryChildOfTheRoot()
    {
        List<Person?> people = await ReadAll<Person>(new MemoryStream(Encoding.UTF8.GetBytes(People(3))));

        Assert.HasCount(3, people);
        Assert.AreSequenceEqual(["Person 0", "Person 1", "Person 2"], people.Select(p => p!.Name).ToList());
        Assert.AreEqual(2, people[2]!.Age);
    }

    [TestMethod]
    public async Task ItemsSplitAcrossReadsAreReassembled()
    {
        byte[] data = Encoding.UTF8.GetBytes(People(50));
        foreach (int chunk in new[] { 1, 3, 7, 64, 1000 })
        {
            var stream = new TrickleStream(data, chunk);
            List<Person?> people = await ReadAll<Person>(stream);

            Assert.HasCount(50, people);
            Assert.AreEqual("Person 49", people[49]!.Name);
            Assert.AreEqual(49, people[49]!.Age);
        }
    }

    [TestMethod]
    public async Task ItemsAreReturnedBeforeTheWholeStreamIsRead()
    {
        // 20 000 items (well over 1 MB): the first item must arrive after only a few reads.
        byte[] data = Encoding.UTF8.GetBytes(People(20_000));
        var stream = new TrickleStream(data, 4096);
        await foreach (Person? first in XmlSerializer.DeserializeAsyncEnumerable<Person>(stream))
        {
            Assert.AreEqual("Person 0", first!.Name);
            Assert.IsLessThan(10, stream.Reads);
            break;
        }
    }

    [TestMethod]
    public async Task ItemLargerThanTheInitialBufferIsRead()
    {
        string big = new('x', 100_000);
        string xml = $"<People><Person><Name>{big}</Name><Age>1</Age></Person><Person><Name>b</Name></Person></People>";
        List<Person?> people = await ReadAll<Person>(new TrickleStream(Encoding.UTF8.GetBytes(xml), 5000));

        Assert.HasCount(2, people);
        Assert.AreEqual(big, people[0]!.Name);
        Assert.AreEqual("b", people[1]!.Name);
    }

    [TestMethod]
    public async Task OtherElementsAreSkippedOrRejected()
    {
        const string xml = "<People><Header><Person><Name>nested</Name></Person></Header><Person><Name>a</Name></Person>text<Person><Name>b</Name></Person></People>";

        List<Person?> people = await ReadAll<Person>(new MemoryStream(Encoding.UTF8.GetBytes(xml)));
        Assert.AreSequenceEqual(["a", "b"], people.Select(p => p!.Name).ToList());

        var strict = new XmlSerializerOptions { UnmappedMemberHandling = XmlUnmappedMemberHandling.Disallow };
        await Assert.ThrowsAsync<XmlException>(() => ReadAll<Person>(new MemoryStream(Encoding.UTF8.GetBytes(xml)), strict));
    }

    [TestMethod]
    public async Task EmptyRootGivesNoItems()
    {
        Assert.IsEmpty(await ReadAll<Person>(new MemoryStream("<People/>"u8.ToArray())));
        Assert.IsEmpty(await ReadAll<Person>(new MemoryStream("<People></People>"u8.ToArray())));
    }

    [TestMethod]
    public async Task ItemNamespaceMustMatchUnlessIgnored()
    {
        const string xml = """<Items xmlns="urn:items"><Item><Id>1</Id></Item><Item xmlns="urn:other"><Id>2</Id></Item></Items>""";

        List<NsItem?> strict = await ReadAll<NsItem>(new MemoryStream(Encoding.UTF8.GetBytes(xml)));
        Assert.AreSequenceEqual([1], strict.Select(i => i!.Id).ToList());

        var options = new XmlSerializerOptions { IgnoreNamespacesOnRead = true };
        List<NsItem?> all = await ReadAll<NsItem>(new MemoryStream(Encoding.UTF8.GetBytes(xml)), options);
        Assert.AreSequenceEqual([1, 2], all.Select(i => i!.Id).ToList());
    }

    [TestMethod]
    public async Task Utf16InputIsConverted()
    {
        byte[] data = [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(People(4))];
        List<Person?> people = await ReadAll<Person>(new TrickleStream(data, 100));

        Assert.HasCount(4, people);
        Assert.AreEqual("Person 3", people[3]!.Name);
    }

    [TestMethod]
    public async Task ReferencesAreResolvedAcrossItems()
    {
        var shared = new RefNode { Name = "shared" };
        var options = new XmlSerializerOptions { ReferenceHandler = XmlReferenceHandler.Preserve };
        string xml = XmlSerializer.Serialize(new List<RefNode> { shared, new RefNode { Name = "other", Next = shared }, shared }, options);

        List<RefNode?> nodes = await ReadAll<RefNode>(new TrickleStream(Encoding.UTF8.GetBytes(xml), 11), options);

        Assert.HasCount(3, nodes);
        Assert.AreEqual("shared", nodes[0]!.Name);
        Assert.AreSame(nodes[0], nodes[1]!.Next);
        Assert.AreSame(nodes[0], nodes[2]);
    }

    [TestMethod]
    public async Task ErrorsIncludeTheItemPathAndLine()
    {
        const string xml = "<People>\n<Person><Age>1</Age></Person>\n<Person><Age>x</Age></Person>\n</People>";
        XmlException ex = await Assert.ThrowsAsync<XmlException>(() => ReadAll<Person>(new MemoryStream(Encoding.UTF8.GetBytes(xml))));

        Assert.StartsWith("/Person[1]", ex.Path!);
        Assert.AreEqual(2L, ex.LineNumber); // zero-based, as in System.Text.Json
    }

    [TestMethod]
    public async Task IncompleteDocumentsAreRejected()
    {
        await Assert.ThrowsAsync<XmlException>(() => ReadAll<Person>(new MemoryStream("<People><Person><Name>a</Name></Person>"u8.ToArray())));
        await Assert.ThrowsAsync<XmlException>(() => ReadAll<Person>(new MemoryStream("<People><Person><Name>a</Name>"u8.ToArray())));
        await Assert.ThrowsAsync<XmlException>(() => ReadAll<Person>(new MemoryStream([])));
    }

    [TestMethod]
    public async Task CancellationStopsTheEnumeration()
    {
        using var cts = new CancellationTokenSource();
        var stream = new TrickleStream(Encoding.UTF8.GetBytes(People(1000)), 256);
        int count = 0;

        await Assert.ThrowsAsync<OperationCanceledException>(async () =>
        {
            await foreach (Person? _ in XmlSerializer.DeserializeAsyncEnumerable<Person>(stream, cancellationToken: cts.Token))
            {
                if (++count == 2)
                {
                    cts.Cancel();
                }
            }
        });

        Assert.IsLessThan(1000, count);
    }
}
