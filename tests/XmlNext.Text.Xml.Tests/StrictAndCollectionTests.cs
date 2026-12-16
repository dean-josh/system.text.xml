using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using XmlNext.Text.Xml.Serialization;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Tests;

public class DuplicateHolder
{
    public string? Name { get; set; }

    [XmlAnyElement]
    public XmlElement[]? Extra { get; set; }
}

public class MemoryHolder
{
    public Memory<int> Numbers { get; set; }

    public ReadOnlyMemory<string> Words { get; set; }

    public Memory<byte> Data { get; set; }

    [XmlAttribute]
    public ReadOnlyMemory<byte> Hash { get; set; }

    [XmlArrayItem("n")]
    public ReadOnlyMemory<int> Renamed { get; set; }
}

public class FrozenHolder
{
    public FrozenSet<string> Tags { get; set; } = FrozenSet<string>.Empty;

    public FrozenDictionary<string, int> Counts { get; set; } = FrozenDictionary<string, int>.Empty;
}

[XmlSourceGenerationOptions(XmlSerializerDefaults.Strict, WriteIndented = true)]
[XmlSerializable(typeof(Person))]
internal partial class StrictXmlContext : XmlSerializerContext
{
}

[XmlSerializable(typeof(MemoryHolder))]
[XmlSerializable(typeof(FrozenHolder))]
internal partial class CollectionXmlContext : XmlSerializerContext
{
}

/// <summary>
/// Duplicate elements (System.Xml's rules and <see cref="XmlSerializerOptions.AllowDuplicateElements"/>), the
/// <see cref="XmlSerializerDefaults.Strict"/> preset, and every supported collection type, including
/// <see cref="Memory{T}"/> and the frozen collections.
/// </summary>
[TestClass]
public class StrictAndCollectionTests
{
    private const string DuplicateName = "<Person><Name>first</Name><Name>second</Name><Age>3</Age></Person>";

    // ------------------------------------------------------------------ duplicates

    [TestMethod]
    public void FirstDuplicateWinsAsInSystemXml()
    {
        var systemXml = new System.Xml.Serialization.XmlSerializer(typeof(Person));
        var expected = (Person)systemXml.Deserialize(new StringReader(DuplicateName))!;
        Person ours = XmlSerializer.Deserialize<Person>(DuplicateName)!;

        Assert.AreEqual("first", expected.Name); // System.Xml reads the first one
        Assert.AreEqual(expected.Name, ours.Name);
        Assert.AreEqual(expected.Age, ours.Age);
    }

    [TestMethod]
    public void DuplicatesAreUnmappedElements()
    {
        // Captured by [XmlAnyElement], like any element without a member.
        DuplicateHolder holder = XmlSerializer.Deserialize<DuplicateHolder>("<DuplicateHolder><Name>a</Name><Name>b</Name></DuplicateHolder>")!;
        Assert.AreEqual("a", holder.Name);
        Assert.HasCount(1, holder.Extra!);
        Assert.AreEqual("b", holder.Extra![0].GetString());

        // Rejected when unmapped members are.
        var disallow = new XmlSerializerOptions { UnmappedMemberHandling = XmlUnmappedMemberHandling.Disallow };
        Assert.ThrowsExactly<XmlException>(() => XmlSerializer.Deserialize<Person>(DuplicateName, disallow));

        // Inline ([XmlElement]) collections take every element; a wrapped collection is one element, so it is single-valued too.
        Order order = XmlSerializer.Deserialize<Order>("<Order Id=\"1\"><Customer>c</Customer><Tags>x</Tags><Tags>y</Tags><Customer>d</Customer></Order>")!;
        Assert.AreEqual("c", order.Customer);
        CollectionAssert.AreEqual(new[] { "x", "y" }, order.Tags);
    }

    [TestMethod]
    public void DisallowingDuplicatesMakesThemErrors()
    {
        var options = new XmlSerializerOptions { AllowDuplicateElements = false };
        XmlException ex = Assert.ThrowsExactly<XmlException>(() => XmlSerializer.Deserialize<Person>(DuplicateName, options));
        Assert.Contains("duplicate", ex.Message);

        Assert.ThrowsExactly<XmlException>(() => XmlSerializer.Deserialize<DuplicateHolder>("<DuplicateHolder><Name>a</Name><Name>b</Name></DuplicateHolder>", options));
        Assert.ThrowsExactly<XmlException>(() => XmlSerializer.Deserialize<Order>("<Order><Customer>c</Customer><Customer>d</Customer></Order>", options));

        // Repeated items of a collection are not duplicates.
        Assert.HasCount(2, XmlSerializer.Deserialize<Order>("<Order><Tags>x</Tags><Tags>y</Tags></Order>", options)!.Tags);
    }

    [TestMethod]
    public void DuplicatesWhileStreaming()
    {
        var sb = new StringBuilder("<ArrayOfPerson>");
        for (int i = 0; i < 200; i++)
        {
            sb.Append($"<Person><Name>first {i}</Name><Age>{i}</Age><Name>second {i}</Name></Person>");
        }

        byte[] data = Encoding.UTF8.GetBytes(sb.Append("</ArrayOfPerson>").ToString());
        foreach (int bufferSize in new[] { 1, 64, 1 << 20 })
        {
            var options = new XmlSerializerOptions { DefaultBufferSize = bufferSize };
            List<Person> people = XmlSerializer.Deserialize<List<Person>>(new MemoryStream(data), options)!;
            Assert.HasCount(200, people);
            Assert.AreEqual("first 199", people[199].Name, $"buffer {bufferSize}");

            var strict = new XmlSerializerOptions(XmlSerializerDefaults.Strict) { DefaultBufferSize = bufferSize };
            Assert.ThrowsExactly<XmlException>(() => XmlSerializer.Deserialize<List<Person>>(new MemoryStream(data), strict), $"buffer {bufferSize}");
        }

        string orders = "<ArrayOfOrder>" + string.Concat(Enumerable.Range(0, 50).Select(i => $"<Order Id=\"{i}\"><Customer>c{i}</Customer><Lines><Line sku=\"s\">1</Line></Lines><Customer>d{i}</Customer></Order>")) + "</ArrayOfOrder>";
        List<Order> back = XmlSerializer.Deserialize<List<Order>>(new MemoryStream(Encoding.UTF8.GetBytes(orders)), new XmlSerializerOptions { DefaultBufferSize = 1 })!;
        Assert.AreEqual("c49", back[49].Customer);
    }

    // ------------------------------------------------------------------ presets

    [TestMethod]
    public void StrictPreset()
    {
        XmlSerializerOptions strict = XmlSerializerOptions.Strict;
        Assert.IsTrue(strict.IsReadOnly);
        Assert.AreSame(strict, XmlSerializerOptions.Strict);
        Assert.AreEqual(XmlUnmappedMemberHandling.Disallow, strict.UnmappedMemberHandling);
        Assert.IsFalse(strict.AllowDuplicateElements);
        Assert.IsTrue(strict.RespectNullableAnnotations);
        Assert.IsTrue(strict.RespectRequiredConstructorParameters);

        var general = new XmlSerializerOptions(XmlSerializerDefaults.General);
        Assert.AreEqual(XmlUnmappedMemberHandling.Skip, general.UnmappedMemberHandling);
        Assert.IsTrue(general.AllowDuplicateElements);
        Assert.IsFalse(general.RespectNullableAnnotations);

        var copy = new XmlSerializerOptions(strict) { WriteIndented = true };
        Assert.IsFalse(copy.AllowDuplicateElements);
        Assert.AreEqual(XmlUnmappedMemberHandling.Disallow, copy.UnmappedMemberHandling);

        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new XmlSerializerOptions((XmlSerializerDefaults)42));

        Assert.AreEqual("Ann", XmlSerializer.Deserialize<Person>("<Person><Name>Ann</Name></Person>", strict)!.Name);
        Assert.ThrowsExactly<XmlException>(() => XmlSerializer.Deserialize<Person>("<Person><Nickname>x</Nickname></Person>", strict));
        Assert.ThrowsExactly<XmlException>(() => XmlSerializer.Deserialize<Person>(DuplicateName, strict));
    }

    [TestMethod]
    public void GeneratedContextUsesThePreset()
    {
        XmlSerializerOptions options = StrictXmlContext.Default.Options;
        Assert.AreEqual(XmlUnmappedMemberHandling.Disallow, options.UnmappedMemberHandling);
        Assert.IsFalse(options.AllowDuplicateElements);
        Assert.IsTrue(options.RespectNullableAnnotations);
        Assert.IsTrue(options.WriteIndented); // set on the attribute, on top of the preset

        Assert.ThrowsExactly<XmlException>(() => XmlSerializer.Deserialize(DuplicateName, StrictXmlContext.Default.Person));
    }

    // ------------------------------------------------------------------ collections

    private static void AssertRoundTrip<TCollection>(TCollection value, Func<TCollection, IEnumerable<int>> items, bool sorted = false)
    {
        string xml = XmlSerializer.Serialize(value);
        TCollection back = XmlSerializer.Deserialize<TCollection>(xml)!;
        IEnumerable<int> expected = sorted ? items(value).OrderBy(i => i) : items(value);
        IEnumerable<int> actual = sorted ? items(back).OrderBy(i => i) : items(back);
        CollectionAssert.AreEqual(expected.ToList(), actual.ToList(), $"{typeof(TCollection)}: {xml}");
        if (!sorted)
        {
            Assert.AreEqual(xml, XmlSerializer.Serialize(back), $"{typeof(TCollection)} written again"); // unordered ones may enumerate differently
        }
    }

    [TestMethod]
    public void EverySupportedCollectionRoundTrips()
    {
        int[] source = [3, 1, 2];
        AssertRoundTrip(source, c => c);
        AssertRoundTrip(new List<int>(source), c => c);
        AssertRoundTrip<IList<int>>(new List<int>(source), c => c);
        AssertRoundTrip<ICollection<int>>(new List<int>(source), c => c);
        AssertRoundTrip<IEnumerable<int>>(new List<int>(source), c => c);
        AssertRoundTrip<IReadOnlyList<int>>(new List<int>(source), c => c);
        AssertRoundTrip<IReadOnlyCollection<int>>(new List<int>(source), c => c);
        AssertRoundTrip(new HashSet<int>(source), c => c, sorted: true);
        AssertRoundTrip<ISet<int>>(new HashSet<int>(source), c => c, sorted: true);
        AssertRoundTrip<IReadOnlySet<int>>(new HashSet<int>(source), c => c, sorted: true);
        AssertRoundTrip(new SortedSet<int>(source), c => c);
        AssertRoundTrip(new LinkedList<int>(source), c => c);
        AssertRoundTrip(new Queue<int>(source), c => c);
        AssertRoundTrip(new Stack<int>(source), c => c);
        AssertRoundTrip(new Collection<int>([.. source]), c => c);
        AssertRoundTrip(new ObservableCollection<int>(source), c => c);
        AssertRoundTrip(new ReadOnlyCollection<int>(source), c => c);
        AssertRoundTrip(new ConcurrentQueue<int>(source), c => c);
        AssertRoundTrip(new ConcurrentStack<int>(source), c => c);
        AssertRoundTrip(new ConcurrentBag<int>(source), c => c, sorted: true);
        AssertRoundTrip(ImmutableArray.Create(source), c => c);
        AssertRoundTrip(ImmutableList.Create(source), c => c);
        AssertRoundTrip<IImmutableList<int>>(ImmutableList.Create(source), c => c);
        AssertRoundTrip(ImmutableHashSet.Create(source), c => c, sorted: true);
        AssertRoundTrip(ImmutableSortedSet.Create(source), c => c);
        AssertRoundTrip(ImmutableQueue.Create(source), c => c);
        AssertRoundTrip(ImmutableStack.Create(source), c => c);
        AssertRoundTrip(source.ToFrozenSet(), c => c, sorted: true);
        AssertRoundTrip(new Memory<int>(source), c => c.ToArray());
        AssertRoundTrip(new ReadOnlyMemory<int>(source), c => c.ToArray());

        // Memory<T> is written exactly as an array.
        Assert.AreEqual(XmlSerializer.Serialize(source), XmlSerializer.Serialize(new Memory<int>(source)));
        Assert.AreEqual(XmlSerializer.Serialize(source), XmlSerializer.Serialize(new ReadOnlyMemory<int>(source)));
    }

    [TestMethod]
    public void EverySupportedDictionaryRoundTrips()
    {
        var source = new Dictionary<string, int> { ["b"] = 2, ["a"] = 1, ["c"] = 3 };
        static IEnumerable<int> Values(IEnumerable<KeyValuePair<string, int>> d) => d.OrderBy(kv => kv.Key).Select(kv => kv.Value * 10 + kv.Key[0]);

        AssertRoundTrip(new Dictionary<string, int>(source), Values, sorted: true);
        AssertRoundTrip<IDictionary<string, int>>(new Dictionary<string, int>(source), Values, sorted: true);
        AssertRoundTrip<IReadOnlyDictionary<string, int>>(new Dictionary<string, int>(source), Values, sorted: true);
        AssertRoundTrip(new SortedDictionary<string, int>(source), Values, sorted: true);
        AssertRoundTrip(new SortedList<string, int>(source), Values, sorted: true);
        AssertRoundTrip(new ConcurrentDictionary<string, int>(source), Values, sorted: true);
        AssertRoundTrip(new ReadOnlyDictionary<string, int>(source), Values, sorted: true);
        AssertRoundTrip(source.ToImmutableDictionary(), Values, sorted: true);
        AssertRoundTrip(source.ToImmutableSortedDictionary(), Values, sorted: true);
        AssertRoundTrip(source.ToFrozenDictionary(), Values, sorted: true);
    }

    [TestMethod]
    public void BytesInMemoryAreBase64()
    {
        byte[] bytes = [1, 2, 3, 250];
        Assert.AreEqual(XmlSerializer.Serialize(bytes), XmlSerializer.Serialize(new Memory<byte>(bytes)));
        Assert.AreEqual(XmlSerializer.Serialize(bytes), XmlSerializer.Serialize(new ReadOnlyMemory<byte>(bytes)));
        CollectionAssert.AreEqual(bytes, XmlSerializer.Deserialize<Memory<byte>>(XmlSerializer.Serialize(bytes)).ToArray());
        CollectionAssert.AreEqual(bytes, XmlSerializer.Deserialize<ReadOnlyMemory<byte>>(XmlSerializer.Serialize(bytes)).ToArray());
    }

    private static MemoryHolder CreateMemoryHolder() => new()
    {
        Numbers = new[] { 1, 2, 3 },
        Words = new[] { "a", "b" },
        Data = new byte[] { 9, 8, 7 },
        Hash = new byte[] { 1, 255 },
        Renamed = new[] { 5, 6 },
    };

    private static void AssertMemoryHolder(MemoryHolder back)
    {
        CollectionAssert.AreEqual(new[] { 1, 2, 3 }, back.Numbers.ToArray());
        CollectionAssert.AreEqual(new[] { "a", "b" }, back.Words.ToArray());
        CollectionAssert.AreEqual(new byte[] { 9, 8, 7 }, back.Data.ToArray());
        CollectionAssert.AreEqual(new byte[] { 1, 255 }, back.Hash.ToArray());
        CollectionAssert.AreEqual(new[] { 5, 6 }, back.Renamed.ToArray());
    }

    [TestMethod]
    public void MemoryMembers()
    {
        string xml = XmlSerializer.Serialize(CreateMemoryHolder());
        Assert.Contains("Hash=\"Af8=\"", xml);
        Assert.Contains("<Data>CQgH</Data>", xml);
        Assert.Contains("<Renamed><n>5</n><n>6</n></Renamed>", xml);
        AssertMemoryHolder(XmlSerializer.Deserialize<MemoryHolder>(xml)!);
    }

    [TestMethod]
    public void GeneratedCollectionContracts()
    {
        MemoryHolder memory = CreateMemoryHolder();
        string reflection = XmlSerializer.Serialize(memory);
        Assert.AreEqual(reflection, XmlSerializer.Serialize(memory, CollectionXmlContext.Default.MemoryHolder));
        AssertMemoryHolder(XmlSerializer.Deserialize(reflection, CollectionXmlContext.Default.MemoryHolder)!);

        var frozen = new FrozenHolder
        {
            Tags = new[] { "x", "y" }.ToFrozenSet(),
            Counts = new Dictionary<string, int> { ["a"] = 1 }.ToFrozenDictionary(),
        };
        string frozenXml = XmlSerializer.Serialize(frozen, CollectionXmlContext.Default.FrozenHolder);
        FrozenHolder back = XmlSerializer.Deserialize(frozenXml, CollectionXmlContext.Default.FrozenHolder)!;
        Assert.IsTrue(back.Tags.SetEquals(["x", "y"]));
        Assert.AreEqual(1, back.Counts["a"]);
    }
}
