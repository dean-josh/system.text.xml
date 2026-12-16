using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using XmlNext.Text.Xml.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Tests;

public class ImmutableHolder
{
    public ImmutableArray<int> Array { get; set; }

    public ImmutableList<string>? List { get; set; }

    public IImmutableList<int>? ListInterface { get; set; }

    public ImmutableHashSet<int>? Set { get; set; }

    public IImmutableSet<int>? SetInterface { get; set; }

    public ImmutableSortedSet<int>? Sorted { get; set; }

    public ImmutableQueue<int>? Queue { get; set; }

    public IImmutableQueue<int>? QueueInterface { get; set; }

    public ImmutableStack<int>? Stack { get; set; }

    public IImmutableStack<int>? StackInterface { get; set; }

    public ImmutableDictionary<string, int>? Dictionary { get; set; }

    public IImmutableDictionary<string, int>? DictionaryInterface { get; set; }

    public ImmutableSortedDictionary<string, int>? SortedDictionary { get; set; }

    public ConcurrentStack<int>? ConcurrentStack { get; set; }

    public ConcurrentQueue<int>? ConcurrentQueue { get; set; }

    public ReadOnlyCollection<int>? ReadOnlyList { get; set; }

    public ReadOnlyDictionary<string, int>? ReadOnlyDictionary { get; set; }
}

public class LegacyCar
{
    public string? Make { get; set; }
}

public class LegacyBike
{
    public int Gears { get; set; }
}

public class LegacyHolder
{
    public ArrayList? Values { get; set; }

    [XmlArrayItem("Car", typeof(LegacyCar))]
    [XmlArrayItem("Bike", typeof(LegacyBike))]
    public ArrayList? Vehicles { get; set; }

    [XmlElement("Car", typeof(LegacyCar))]
    [XmlElement("Bike", typeof(LegacyBike))]
    public ArrayList? Inline { get; set; }

    public IList? ListInterface { get; set; }

    public Queue? Queue { get; set; }

    public Stack? Stack { get; set; }

    public Hashtable? Table { get; set; }
}

public class AsyncHolder
{
    public string? Name { get; set; }

    public IAsyncEnumerable<int>? Items { get; set; }
}

[XmlSerializable(typeof(ImmutableHolder))]
[XmlSerializable(typeof(LegacyHolder))]
[XmlSerializable(typeof(AsyncHolder))]
internal partial class CollectionsXmlContext : XmlSerializerContext
{
}

/// <summary>
/// Collection types System.Text.Json supports beyond lists, sets and dictionaries: immutable and concurrent collections,
/// read-only wrappers, non-generic collections (with XmlSerializer's object items) and <see cref="IAsyncEnumerable{T}"/>.
/// </summary>
[TestClass]
public class CollectionTypesTests
{
    private static ImmutableHolder CreateImmutable() => new()
    {
        Array = [3, 1, 2],
        List = ["a", "b"],
        ListInterface = ImmutableList.Create(5, 6),
        Set = [7, 8],
        SetInterface = ImmutableHashSet.Create(9),
        Sorted = ImmutableSortedSet.Create(3, 1, 2),
        Queue = ImmutableQueue.Create(1, 2, 3),
        QueueInterface = ImmutableQueue.Create(4),
        Stack = ImmutableStack.Create(1, 2, 3), // 3 on top
        StackInterface = ImmutableStack.Create(4, 5),
        Dictionary = ImmutableDictionary.CreateRange(new Dictionary<string, int> { ["x"] = 1, ["y"] = 2 }),
        DictionaryInterface = ImmutableDictionary.CreateRange(new Dictionary<string, int> { ["z"] = 3 }),
        SortedDictionary = ImmutableSortedDictionary.CreateRange(new Dictionary<string, int> { ["b"] = 2, ["a"] = 1 }),
        ConcurrentStack = new ConcurrentStack<int>([1, 2, 3]), // 3 on top
        ConcurrentQueue = new ConcurrentQueue<int>([1, 2, 3]),
        ReadOnlyList = new ReadOnlyCollection<int>([1, 2]),
        ReadOnlyDictionary = new ReadOnlyDictionary<string, int>(new Dictionary<string, int> { ["k"] = 1 }),
    };

    [TestMethod]
    public void ImmutableConcurrentAndReadOnlyCollectionsRoundTrip()
    {
        ImmutableHolder value = CreateImmutable();
        string xml = XmlSerializer.Serialize(value);
        ImmutableHolder back = XmlSerializer.Deserialize<ImmutableHolder>(xml)!;
        Assert.AreEqual(xml, XmlSerializer.Serialize(back));

        CollectionAssert.AreEqual(new[] { 3, 1, 2 }, back.Array.ToArray());
        CollectionAssert.AreEqual(new[] { "a", "b" }, back.List!.ToArray());
        Assert.IsInstanceOfType<ImmutableList<int>>(back.ListInterface);
        Assert.IsTrue(back.Set!.SetEquals([7, 8]));
        Assert.IsInstanceOfType<ImmutableHashSet<int>>(back.SetInterface);
        CollectionAssert.AreEqual(new[] { 1, 2, 3 }, back.Sorted!.ToArray());
        CollectionAssert.AreEqual(new[] { 1, 2, 3 }, back.Queue!.ToArray());
        Assert.AreEqual(3, back.Stack!.Peek());            // stacks keep their order
        CollectionAssert.AreEqual(value.Stack!.ToArray(), back.Stack.ToArray());
        CollectionAssert.AreEqual(value.StackInterface!.ToArray(), back.StackInterface!.ToArray());
        Assert.AreEqual(2, back.Dictionary!["y"]);
        Assert.IsInstanceOfType<ImmutableDictionary<string, int>>(back.DictionaryInterface);
        CollectionAssert.AreEqual(new[] { "a", "b" }, back.SortedDictionary!.Keys.ToArray());
        Assert.IsTrue(back.ConcurrentStack!.TryPeek(out int top));
        Assert.AreEqual(3, top);
        CollectionAssert.AreEqual(new[] { 1, 2, 3 }, back.ConcurrentQueue!.ToArray());
        CollectionAssert.AreEqual(new[] { 1, 2 }, back.ReadOnlyList!.ToArray());
        Assert.AreEqual(1, back.ReadOnlyDictionary!["k"]);
    }

    [TestMethod]
    public void DefaultImmutableArrayIsWrittenEmpty()
    {
        string xml = XmlSerializer.Serialize(new ImmutableHolder());
        ImmutableHolder back = XmlSerializer.Deserialize<ImmutableHolder>(xml)!;
        Assert.IsTrue(back.Array.IsDefaultOrEmpty);
    }

    [TestMethod]
    public void ImmutableRootCollections()
    {
        ImmutableList<int> list = [1, 2, 3];
        string xml = XmlSerializer.Serialize(list);
        CollectionAssert.AreEqual(new[] { 1, 2, 3 }, XmlSerializer.Deserialize<ImmutableList<int>>(xml)!.ToArray());
        CollectionAssert.AreEqual(new[] { 1, 2, 3 }, XmlSerializer.Deserialize<ImmutableArray<int>>(XmlSerializer.Serialize(ImmutableArray.Create(1, 2, 3))).ToArray());
    }

    private static LegacyHolder CreateLegacy()
    {
        var stack = new Stack();
        stack.Push(1);
        stack.Push(2);
        return new LegacyHolder
        {
            Values = [1, "a", 2.5m, true],
            Vehicles = [new LegacyCar { Make = "Volvo" }, new LegacyBike { Gears = 21 }],
            Inline = [new LegacyBike { Gears = 3 }, new LegacyCar { Make = "Saab" }],
            ListInterface = new ArrayList { "x" },
            Queue = new Queue(new object[] { 1, 2 }),
            Stack = stack,
            Table = new Hashtable { ["one"] = 1 },
        };
    }

    [TestMethod]
    public void NonGenericCollectionsWorkAsInXmlSerializer()
    {
        string xml = XmlSerializer.Serialize(CreateLegacy());
        Assert.Contains("<Vehicles><Car><Make>Volvo</Make></Car><Bike><Gears>21</Gears></Bike></Vehicles>", xml);
        Assert.Contains("<Bike><Gears>3</Gears></Bike><Car><Make>Saab</Make></Car>", xml);

        LegacyHolder back = XmlSerializer.Deserialize<LegacyHolder>(xml)!;
        Assert.AreEqual(xml, XmlSerializer.Serialize(back));

        // Items without a mapping are typed by their primitive xsi:type, as XmlSerializer writes and reads them.
        CollectionAssert.AreEqual(new object[] { 1, "a", 2.5m, true }, back.Values!);
        Assert.AreEqual("Volvo", ((LegacyCar)back.Vehicles![0]!).Make);
        Assert.AreEqual(21, ((LegacyBike)back.Vehicles[1]!).Gears);
        Assert.AreEqual(3, ((LegacyBike)back.Inline![0]!).Gears);
        Assert.IsInstanceOfType<ArrayList>(back.ListInterface);
        Assert.AreEqual(1, back.Queue!.Peek());
        Assert.AreEqual(2, back.Stack!.Peek());
        Assert.AreEqual(1, back.Table!["one"]);
    }

    [TestMethod]
    public void ArrayListRootIsNamedAsInXmlSerializer()
    {
        string xml = XmlSerializer.Serialize(new ArrayList { 1, "a" });
        Assert.StartsWith("<ArrayOfAnyType", xml);
        Assert.Contains("xsi:type=\"xsd:int\"", xml);
        Assert.Contains(">1</anyType>", xml);
        CollectionAssert.AreEqual(new object[] { 1, "a" }, XmlSerializer.Deserialize<ArrayList>(xml)!);
    }

    [TestMethod]
    public void GeneratedContractsMatchReflection()
    {
        string reflection = XmlSerializer.Serialize(CreateImmutable());
        Assert.AreEqual(reflection, XmlSerializer.Serialize(CreateImmutable(), CollectionsXmlContext.Default.ImmutableHolder));
        Assert.AreEqual(reflection, XmlSerializer.Serialize(XmlSerializer.Deserialize(reflection, CollectionsXmlContext.Default.ImmutableHolder)));

        string legacy = XmlSerializer.Serialize(CreateLegacy());
        Assert.AreEqual(legacy, XmlSerializer.Serialize(CreateLegacy(), CollectionsXmlContext.Default.LegacyHolder));
        Assert.AreEqual(legacy, XmlSerializer.Serialize(XmlSerializer.Deserialize(legacy, CollectionsXmlContext.Default.LegacyHolder)));
    }

    // ------------------------------------------------------------------ IAsyncEnumerable<T>

    private sealed class Source(int count, TaskCompletionSource? gate = null) : IAsyncEnumerable<int>
    {
        public bool Disposed { get; private set; }

        public async IAsyncEnumerator<int> GetAsyncEnumerator(CancellationToken cancellationToken = default)
        {
            try
            {
                for (int i = 0; i < count; i++)
                {
                    if (i == 1 && gate is not null)
                    {
                        await gate.Task.WaitAsync(cancellationToken);
                    }

                    await Task.Yield();
                    cancellationToken.ThrowIfCancellationRequested();
                    yield return i;
                }
            }
            finally
            {
                Disposed = true;
            }
        }
    }

    private static async Task<string> SerializeAsyncToString<T>(T value, XmlSerializerOptions? options = null)
    {
        using var stream = new MemoryStream();
        await XmlSerializer.SerializeAsync(stream, value, options);
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    [TestMethod]
    public async Task AsyncEnumerablesAreWrittenItemByItem()
    {
        var source = new Source(3);
        string xml = await SerializeAsyncToString(new AsyncHolder { Name = "n", Items = source });
        Assert.AreEqual("<AsyncHolder><Name>n</Name><Items><int>0</int><int>1</int><int>2</int></Items></AsyncHolder>", xml);
        Assert.IsTrue(source.Disposed);

        // The same through the generated contract.
        using var stream = new MemoryStream();
        await XmlSerializer.SerializeAsync(stream, new AsyncHolder { Name = "n", Items = new Source(3) }, CollectionsXmlContext.Default.AsyncHolder);
        Assert.AreEqual(xml, Encoding.UTF8.GetString(stream.ToArray()));
    }

    [TestMethod]
    public async Task ItemsAreFlushedBeforeWaitingForTheNext()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var stream = new MemoryStream();
        Task writing = XmlSerializer.SerializeAsyncEnumerable(stream, new Source(3, gate));

        // The first item reaches the stream while the source waits for the second.
        DateTime deadline = DateTime.UtcNow.AddSeconds(30);
        while (!Encoding.UTF8.GetString(stream.ToArray()).Contains("<int>0</int>"))
        {
            Assert.IsTrue(DateTime.UtcNow < deadline, "The first item was not flushed.");
            Assert.IsFalse(writing.IsCompleted);
            await Task.Delay(10);
        }

        gate.SetResult();
        await writing;
        Assert.AreEqual("<ArrayOfInt><int>0</int><int>1</int><int>2</int></ArrayOfInt>", Encoding.UTF8.GetString(stream.ToArray()));
    }

    [TestMethod]
    public async Task AsyncEnumerablesAreReadBuffered()
    {
        AsyncHolder back = XmlSerializer.Deserialize<AsyncHolder>("<AsyncHolder><Items><int>4</int><int>5</int></Items></AsyncHolder>")!;
        var items = new List<int>();
        await foreach (int item in back.Items!)
        {
            items.Add(item);
        }

        CollectionAssert.AreEqual(new[] { 4, 5 }, items);
    }

    [TestMethod]
    public void SynchronousSerializationOfAsyncEnumerablesIsNotSupported()
    {
        var holder = new AsyncHolder { Items = new Source(1) };
        Assert.ThrowsExactly<NotSupportedException>(() => XmlSerializer.Serialize(holder));
        Assert.ThrowsExactly<NotSupportedException>(() => XmlSerializer.Serialize(new MemoryStream(), holder));
    }

    [TestMethod]
    public async Task CanceledAndFailingSourcesAreDisposed()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = new Source(3, gate);
        using var cts = new CancellationTokenSource();
        Task writing = XmlSerializer.SerializeAsyncEnumerable(new MemoryStream(), source, cancellationToken: cts.Token);
        await Task.Delay(50);
        cts.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(() => writing);
        Assert.IsTrue(source.Disposed);
    }
}
