using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Engines;
using BenchmarkDotNet.Running;
using SX = System.Xml;
using SXS = System.Xml.Serialization;
using TX = System.Text.Xml;

namespace System.Text.Xml.Benchmarks;

public static class Program
{
    // dotnet run -c Release -f net10.0 -- --filter *   (or -f net11.0: the projects target both)
    public static int Main(string[] args)
    {
#if DEBUG
        Console.WriteLine("Benchmarks must run on a Release build, without the debugger:");
        Console.WriteLine("  Visual Studio: set the configuration to Release, then Debug > Start Without Debugging (Ctrl+F5).");
        Console.WriteLine("  Command line:  dotnet run -c Release -f net10.0 --project benchmarks/System.Text.Xml.Benchmarks -- --filter *");
        return 1;
#else
        if (System.Diagnostics.Debugger.IsAttached)
        {
            Console.WriteLine("Warning: a debugger is attached; results will be distorted. Use Start Without Debugging (Ctrl+F5).");
        }

        BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args);
        return 0;
#endif
    }
}

// A plain model: both serializers use the same conventions for it (root "Order", wrapper "Lines", items "Line").
public class Order
{
    public int Id { get; set; }
    public string Customer { get; set; } = "";
    public DateTime Placed { get; set; }
    public List<Line> Lines { get; set; } = new();
}

public class Line
{
    public string Sku { get; set; } = "";
    public int Quantity { get; set; }
    public decimal Price { get; set; }
}

internal static class Data
{
    public static Order CreateOrder(int lines)
    {
        var order = new Order { Id = 42, Customer = "Contoso & Sons", Placed = new DateTime(2026, 10, 4, 9, 30, 0, DateTimeKind.Utc) };
        for (int i = 0; i < lines; i++)
        {
            order.Lines.Add(new Line { Sku = "SKU-" + i, Quantity = i % 7 + 1, Price = 9.99m + i });
        }

        return order;
    }
}

[MemoryDiagnoser]
public class SerializeBenchmarks
{
    private static readonly SXS.XmlSerializer s_systemXml = new(typeof(Order));
    private readonly TX.XmlSerializerOptions _options = new();
    private Order _order = null!;
    private MemoryStream _stream = null!;

    [Params(10, 1000)]
    public int Lines { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _order = Data.CreateOrder(Lines);
        _stream = new MemoryStream(1 << 20);
    }

    [Benchmark(Baseline = true)]
    public long SystemXml()
    {
        _stream.Position = 0;
        using (var writer = SX.XmlWriter.Create(_stream, new SX.XmlWriterSettings { Encoding = new UTF8Encoding(false), CloseOutput = false }))
        {
            s_systemXml.Serialize(writer, _order);
        }

        return _stream.Position;
    }

    /// <summary>Streaming: written to the stream as it is produced (flushes every ~14.7 KB).</summary>
    [Benchmark]
    public long SystemTextXml()
    {
        _stream.Position = 0;
        TX.XmlSerializer.Serialize(_stream, _order, _options);
        return _stream.Position;
    }

    /// <summary>Asynchronous streaming to the same stream.</summary>
    [Benchmark]
    public async Task<long> SystemTextXml_Async()
    {
        _stream.Position = 0;
        await TX.XmlSerializer.SerializeAsync(_stream, _order, _options);
        return _stream.Position;
    }

    /// <summary>In memory, for reference (no streaming machinery).</summary>
    [Benchmark]
    public int SystemTextXml_Utf8Bytes() => TX.XmlSerializer.SerializeToUtf8Bytes(_order, _options).Length;

    /// <summary>Into the same System.Xml XmlWriter as the baseline (the serializer's output replayed as XmlWriter calls).</summary>
    [Benchmark]
    public long SystemTextXml_XmlWriter()
    {
        _stream.Position = 0;
        using (var writer = SX.XmlWriter.Create(_stream, new SX.XmlWriterSettings { Encoding = new UTF8Encoding(false), CloseOutput = false }))
        {
            TX.XmlSerializer.Serialize(writer, _order, _options);
        }

        return _stream.Position;
    }
}

[MemoryDiagnoser]
public class DeserializeBenchmarks
{
    private static readonly SXS.XmlSerializer s_systemXml = new(typeof(Order));
    private readonly TX.XmlSerializerOptions _options = new();
    private byte[] _utf8 = null!;
    private byte[] _utf16 = null!;
    private string _string = null!;

    [Params(10, 1000)]
    public int Lines { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _utf8 = TX.XmlSerializer.SerializeToUtf8Bytes(Data.CreateOrder(Lines), _options);
        _string = Encoding.UTF8.GetString(_utf8);
        _utf16 = Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes(_string));
    }

    [Benchmark(Baseline = true)]
    public Order SystemXml()
    {
        using var stream = new MemoryStream(_utf8, writable: false);
        return (Order)s_systemXml.Deserialize(stream)!;
    }

    [Benchmark]
    public Order SystemTextXml_Utf8() => TX.XmlSerializer.Deserialize<Order>(_utf8, _options)!;

    /// <summary>Measures the cost of the UTF-16 → UTF-8 transcoding layer.</summary>
    [Benchmark]
    public Order SystemTextXml_Utf16Bytes() => TX.XmlSerializer.Deserialize<Order>(_utf16, _options)!;

    [Benchmark]
    public Order SystemTextXml_String() => TX.XmlSerializer.Deserialize<Order>(_string, _options)!;

    /// <summary>From a stream, as System.Xml reads: one buffer for small documents, streaming (read part-way) for large ones.</summary>
    [Benchmark]
    public Order SystemTextXml_Stream()
    {
        using var stream = new MemoryStream(_utf8, writable: false);
        return TX.XmlSerializer.Deserialize<Order>(stream, _options)!;
    }

    [Benchmark]
    public async Task<Order> SystemTextXml_StreamAsync()
    {
        using var stream = new MemoryStream(_utf8, writable: false);
        return (await TX.XmlSerializer.DeserializeAsync<Order>(stream, _options))!;
    }

    /// <summary>From a System.Xml XmlReader over the same bytes (its nodes copied to UTF-8 as they are read).</summary>
    [Benchmark]
    public Order SystemTextXml_XmlReader()
    {
        using var stream = new MemoryStream(_utf8, writable: false);
        using var reader = SX.XmlReader.Create(stream);
        return TX.XmlSerializer.Deserialize<Order>(reader, _options)!;
    }
}

/// <summary>
/// Reading a large document item by item: <c>&lt;ArrayOfLine&gt;&lt;Line&gt;…&lt;/Line&gt;…&lt;/ArrayOfLine&gt;</c>.
/// System.Xml uses the usual XmlReader + per-item XmlSerializer loop.
/// </summary>
[MemoryDiagnoser]
public class StreamingBenchmarks
{
    private static readonly SXS.XmlSerializer s_systemXmlLine = new(typeof(Line));
    private readonly TX.XmlSerializerOptions _options = new();
    private byte[] _utf8 = null!;
    private byte[] _utf16 = null!;

    [Params(10_000)]
    public int Items { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _utf8 = TX.XmlSerializer.SerializeToUtf8Bytes(Data.CreateOrder(Items).Lines, _options);
        _utf16 = [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(Encoding.UTF8.GetString(_utf8))];
    }

    [Benchmark(Baseline = true)]
    public decimal SystemXml_ReaderLoop()
    {
        using var stream = new MemoryStream(_utf8, writable: false);
        using var reader = SX.XmlReader.Create(stream);
        decimal total = 0;
        reader.MoveToContent();
        reader.ReadStartElement();
        while (reader.MoveToContent() == SX.XmlNodeType.Element)
        {
            total += ((Line)s_systemXmlLine.Deserialize(reader)!).Price;
        }

        return total;
    }

    [Benchmark]
    public async Task<decimal> SystemTextXml_DeserializeAsyncEnumerable()
    {
        using var stream = new MemoryStream(_utf8, writable: false);
        decimal total = 0;
        await foreach (Line? line in TX.XmlSerializer.DeserializeAsyncEnumerable<Line>(stream, _options))
        {
            total += line!.Price;
        }

        return total;
    }

    /// <summary>The same items from a <see cref="System.IO.Pipelines.PipeReader"/> over the stream.</summary>
    [Benchmark]
    public async Task<decimal> SystemTextXml_DeserializeAsyncEnumerable_Pipe()
    {
        var reader = System.IO.Pipelines.PipeReader.Create(new MemoryStream(_utf8, writable: false));
        decimal total = 0;
        await foreach (Line? line in TX.XmlSerializer.DeserializeAsyncEnumerable<Line>(reader, _options))
        {
            total += line!.Price;
        }

        await reader.CompleteAsync();
        return total;
    }

    /// <summary>The same items from UTF-16 input, converted to UTF-8 chunk by chunk.</summary>
    [Benchmark]
    public async Task<decimal> SystemTextXml_DeserializeAsyncEnumerable_Utf16()
    {
        using var stream = new MemoryStream(_utf16, writable: false);
        decimal total = 0;
        await foreach (Line? line in TX.XmlSerializer.DeserializeAsyncEnumerable<Line>(stream, _options))
        {
            total += line!.Price;
        }

        return total;
    }

    /// <summary>The whole list at once (buffers the stream and holds every item).</summary>
    [Benchmark]
    public async Task<decimal> SystemTextXml_DeserializeAsyncList()
    {
        using var stream = new MemoryStream(_utf8, writable: false);
        List<Line> lines = (await TX.XmlSerializer.DeserializeAsync<List<Line>>(stream, _options))!;
        decimal total = 0;
        foreach (Line line in lines)
        {
            total += line.Price;
        }

        return total;
    }

    /// <summary>The whole list from a <see cref="System.IO.Pipelines.PipeReader"/> over the stream.</summary>
    [Benchmark]
    public async Task<decimal> SystemTextXml_DeserializeAsyncList_Pipe()
    {
        var reader = System.IO.Pipelines.PipeReader.Create(new MemoryStream(_utf8, writable: false));
        List<Line> lines = (await TX.XmlSerializer.DeserializeAsync<List<Line>>(reader, _options))!;
        await reader.CompleteAsync();
        decimal total = 0;
        foreach (Line line in lines)
        {
            total += line.Price;
        }

        return total;
    }
}

/// <summary>
/// XPath selection on an already-loaded document (the query only, not parsing). Each call compiles the expression,
/// as <c>SelectNodes(string)</c> does in both libraries. Run with <c>--filter *XPath*</c>.
/// </summary>
[MemoryDiagnoser]
public class XPathBenchmarks
{
    private SX.XmlDocument _systemXmlDocument = null!;
    private SX.XPath.XPathNavigator _systemXmlNavigator = null!;
    private TX.Nodes.XmlDocumentNode _mutable = null!;
    private TX.XmlDocument _readOnly = null!;

    [Params(1000)]
    public int Lines { get; set; }

    /// <summary>A plain path, a descendant search with a predicate, and a positional predicate.</summary>
    [Params("/Order/Lines/Line", "//Line[Quantity > 3]/Sku", "//Line[last()]")]
    public string Query { get; set; } = "";

    [GlobalSetup]
    public void Setup()
    {
        byte[] utf8 = TX.XmlSerializer.SerializeToUtf8Bytes(Data.CreateOrder(Lines));

        _systemXmlDocument = new SX.XmlDocument();
        _systemXmlDocument.Load(new MemoryStream(utf8, writable: false));
        _systemXmlNavigator = new SX.XPath.XPathDocument(new MemoryStream(utf8, writable: false)).CreateNavigator();
        _mutable = TX.Nodes.XmlDocumentNode.Parse(utf8);
        _readOnly = TX.XmlDocument.Parse(utf8);
    }

    [GlobalCleanup]
    public void Cleanup() => _readOnly.Dispose();

    [Benchmark(Baseline = true)]
    public int SystemXml_XmlDocument() => _systemXmlDocument.SelectNodes(Query)!.Count;

    [Benchmark]
    public int SystemXml_XPathDocument()
    {
        SX.XPath.XPathNodeIterator iterator = _systemXmlNavigator.Select(Query);
        int count = 0;
        while (iterator.MoveNext())
        {
            count++;
        }

        return count;
    }

    [Benchmark]
    public int SystemTextXml_XmlDocumentNode() => _mutable.SelectNodes(Query).Count;

    [Benchmark]
    public int SystemTextXml_XmlDocument() => _readOnly.SelectNodes(Query).Count;
}

/// <summary>
/// CPU-sampling profile of Utf8XmlReader (not part of the comparison runs). Run with:
///   dotnet run -c Release -f net10.0 --project benchmarks/System.Text.Xml.Benchmarks -- --filter *ReaderProfile*
/// The trace is written to BenchmarkDotNet.Artifacts as *.speedscope.json (open it at https://www.speedscope.app).
/// </summary>
[EventPipeProfiler(BenchmarkDotNet.Diagnosers.EventPipeProfile.CpuSampling)]
public class ReaderProfile
{
    private byte[] _utf8 = null!;

    [GlobalSetup]
    public void Setup() => _utf8 = TX.XmlSerializer.SerializeToUtf8Bytes(Data.CreateOrder(10_000));

    [Benchmark]
    public int Utf8XmlReader()
    {
        int count = 0;
        var reader = new TX.Utf8XmlReader(_utf8);
        while (reader.Read())
        {
            count++;
        }

        return count;
    }
}

/// <summary>
/// CPU-sampling profile of streaming deserialization against in-memory deserialization of the same Order (not
/// part of the comparison runs). Run with:
///   dotnet run -c Release -f net10.0 --project benchmarks/System.Text.Xml.Benchmarks -- --filter *StreamingReadProfile*
/// One *.speedscope.json trace per benchmark is written to BenchmarkDotNet.Artifacts.
/// </summary>
[EventPipeProfiler(BenchmarkDotNet.Diagnosers.EventPipeProfile.CpuSampling)]
public class StreamingReadProfile
{
    private readonly TX.XmlSerializerOptions _options = new();
    private byte[] _utf8 = null!;

    /// <summary>1,000 lines: the DeserializeBenchmarks size, where reading from a stream costs the most relative to memory.</summary>
    [Params(1000, 10_000)]
    public int Lines { get; set; }

    [GlobalSetup]
    public void Setup() => _utf8 = TX.XmlSerializer.SerializeToUtf8Bytes(Data.CreateOrder(Lines), _options);

    [Benchmark]
    public Order InMemory() => TX.XmlSerializer.Deserialize<Order>(_utf8, _options)!;

    [Benchmark]
    public Order Stream()
    {
        using var stream = new MemoryStream(_utf8, writable: false);
        return TX.XmlSerializer.Deserialize<Order>(stream, _options)!;
    }

    /// <summary>From a <see cref="System.IO.Pipelines.PipeReader"/> (4 KB segments).</summary>
    [Benchmark]
    public async Task<Order> Pipe()
    {
        var reader = System.IO.Pipelines.PipeReader.Create(new MemoryStream(_utf8, writable: false));
        Order order = (await TX.XmlSerializer.DeserializeAsync<Order>(reader, _options))!;
        await reader.CompleteAsync();
        return order;
    }
}

[MemoryDiagnoser]
public class ReaderBenchmarks
{
    private byte[] _utf8 = null!;

    [Params(1000)]
    public int Lines { get; set; }

    private System.Buffers.ReadOnlySequence<byte> _sequence;

    [GlobalSetup]
    public void Setup()
    {
        _utf8 = TX.XmlSerializer.SerializeToUtf8Bytes(Data.CreateOrder(Lines));
        _sequence = BufferSegment.Split(_utf8, 4096);
    }

    [Benchmark(Baseline = true)]
    public int SystemXml_XmlReader()
    {
        int count = 0;
        using var reader = SX.XmlReader.Create(new MemoryStream(_utf8, writable: false));
        while (reader.Read())
        {
            count++;
        }

        return count;
    }

    [Benchmark]
    public int SystemTextXml_Utf8XmlReader()
    {
        int count = 0;
        var reader = new TX.Utf8XmlReader(_utf8);
        while (reader.Read())
        {
            count++;
        }

        return count;
    }

    /// <summary>The same bytes as a <see cref="System.Buffers.ReadOnlySequence{T}"/> of 4 KB segments (a pipe's buffer).</summary>
    [Benchmark]
    public int SystemTextXml_Utf8XmlReader_Sequence()
    {
        int count = 0;
        var reader = new TX.Utf8XmlReader(_sequence);
        while (reader.Read())
        {
            count++;
        }

        return count;
    }
}

[MemoryDiagnoser]
public class DocumentBenchmarks
{
    private byte[] _utf8 = null!;

    [Params(1000)]
    public int Lines { get; set; }

    [GlobalSetup]
    public void Setup() => _utf8 = TX.XmlSerializer.SerializeToUtf8Bytes(Data.CreateOrder(Lines));

    [Benchmark(Baseline = true)]
    public int SystemXml_XmlDocument()
    {
        var doc = new SX.XmlDocument();
        doc.Load(new MemoryStream(_utf8, writable: false));
        return doc.DocumentElement!.ChildNodes.Count;
    }

    [Benchmark]
    public int SystemTextXml_XmlDocument()
    {
        using TX.XmlDocument doc = TX.XmlDocument.Parse(_utf8);
        int count = 0;
        foreach (TX.XmlElement _ in doc.RootElement.EnumerateChildren())
        {
            count++;
        }

        return count;
    }

    [Benchmark]
    public int SystemTextXml_XmlDocumentNode()
    {
        TX.Nodes.XmlDocumentNode doc = TX.Nodes.XmlDocumentNode.Parse(_utf8);
        return doc.DocumentElement!.ChildNodes.Count;
    }
}

/// <summary>
/// Step 4: what the generated fast path saves, and how much more it could. The same 10- or 1000-line Order is written by the
/// serializer (reflection contracts, generated metadata) and by hand-written <see cref="TX.Utf8XmlWriter"/> code, the
/// best a generated fast path could do. "HandWritten" makes the writer calls the serializer makes (elements in the
/// parent's namespace); "HandWritten_NoNamespace" skips the writer's namespace resolution, the writer's own floor.
/// Every variant produces the same bytes (checked in setup). Run with <c>--filter *FastPathCeilingBenchmarks*</c>.
/// </summary>
[MemoryDiagnoser]
public class FastPathCeilingBenchmarks
{
    private static readonly TX.XmlEncodedName s_order = TX.XmlEncodedName.Create("Order");
    private static readonly TX.XmlEncodedName s_id = TX.XmlEncodedName.Create("Id");
    private static readonly TX.XmlEncodedName s_customer = TX.XmlEncodedName.Create("Customer");
    private static readonly TX.XmlEncodedName s_placed = TX.XmlEncodedName.Create("Placed");
    private static readonly TX.XmlEncodedName s_lines = TX.XmlEncodedName.Create("Lines");
    private static readonly TX.XmlEncodedName s_line = TX.XmlEncodedName.Create("Line");
    private static readonly TX.XmlEncodedName s_sku = TX.XmlEncodedName.Create("Sku");
    private static readonly TX.XmlEncodedName s_quantity = TX.XmlEncodedName.Create("Quantity");
    private static readonly TX.XmlEncodedName s_price = TX.XmlEncodedName.Create("Price");

    private readonly TX.XmlSerializerOptions _options = new();
    private readonly System.Buffers.ArrayBufferWriter<byte> _buffer = new(1 << 16);
    private Order _orderValue = null!;

    [Params(10, 1000)]
    public int Lines { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _orderValue = Data.CreateOrder(Lines);
        byte[] expected = Reflection();
        Check(expected, SourceGenerated(), nameof(SourceGenerated));
        Check(expected, SourceGenerated_MetadataOnly(), nameof(SourceGenerated_MetadataOnly));
        Check(expected, HandWritten(), nameof(HandWritten));
        Check(expected, HandWritten_NoNamespace(), nameof(HandWritten_NoNamespace));
    }

    private static void Check(byte[] expected, byte[] actual, string name)
    {
        if (!expected.AsSpan().SequenceEqual(actual))
        {
            throw new InvalidOperationException($"{name} wrote different bytes:\n{Encoding.UTF8.GetString(actual)}\nexpected:\n{Encoding.UTF8.GetString(expected)}");
        }
    }

    [Benchmark(Baseline = true)]
    public byte[] Reflection() => TX.XmlSerializer.SerializeToUtf8Bytes(_orderValue, _options);

    /// <summary>Generated contracts and serialization code (the fast path, XmlSourceGenerationMode.Default).</summary>
    [Benchmark]
    public byte[] SourceGenerated() => TX.XmlSerializer.SerializeToUtf8Bytes(_orderValue, BenchXmlContext.Default.Order);

    /// <summary>Generated contracts only (XmlSourceGenerationMode.Metadata): the general, contract-driven path.</summary>
    [Benchmark]
    public byte[] SourceGenerated_MetadataOnly() => TX.XmlSerializer.SerializeToUtf8Bytes(_orderValue, BenchMetadataXmlContext.Default.Order);

    [Benchmark]
    public byte[] HandWritten() => Write(namespaces: true);

    [Benchmark]
    public byte[] HandWritten_NoNamespace() => Write(namespaces: false);

    private byte[] Write(bool namespaces)
    {
        _buffer.Clear();
        using (var writer = new TX.Utf8XmlWriter(_buffer))
        {
            Order order = _orderValue;
            Start(writer, s_order, namespaces, root: true);
            Start(writer, s_id, namespaces);
            writer.WriteNumberValue(order.Id);
            writer.WriteEndElement();
            Start(writer, s_customer, namespaces);
            writer.WriteStringValue(order.Customer.AsSpan());
            writer.WriteEndElement();
            Start(writer, s_placed, namespaces);
            writer.WriteStringValue(order.Placed);
            writer.WriteEndElement();
            Start(writer, s_lines, namespaces);
            foreach (Line line in order.Lines)
            {
                Start(writer, s_line, namespaces);
                Start(writer, s_sku, namespaces);
                writer.WriteStringValue(line.Sku.AsSpan());
                writer.WriteEndElement();
                Start(writer, s_quantity, namespaces);
                writer.WriteNumberValue(line.Quantity);
                writer.WriteEndElement();
                Start(writer, s_price, namespaces);
                writer.WriteNumberValue(line.Price);
                writer.WriteEndElement();
                writer.WriteEndElement();
            }

            writer.WriteEndElement();
            writer.WriteEndElement();
        }

        return _buffer.WrittenSpan.ToArray();
    }

    private static void Start(TX.Utf8XmlWriter writer, TX.XmlEncodedName name, bool namespaces, bool root = false)
    {
        if (namespaces)
        {
            writer.WriteStartElement(name, root ? string.Empty : null);
        }
        else
        {
            writer.WriteStartElement(name);
        }
    }
}

/// <summary>The source-generated contracts for the benchmark models.</summary>
[TX.Serialization.XmlSerializable(typeof(Order))]
internal partial class BenchXmlContext : TX.Serialization.XmlSerializerContext
{
}

/// <summary>The same contracts without the generated serialization code.</summary>
[TX.Serialization.XmlSourceGenerationOptions(GenerationMode = TX.Serialization.XmlSourceGenerationMode.Metadata)]
[TX.Serialization.XmlSerializable(typeof(Order))]
internal partial class BenchMetadataXmlContext : TX.Serialization.XmlSerializerContext
{
}

/// <summary>
/// Time to the first serialized document in a new process: JIT, contract (or serializer) creation and one 10-line
/// Order. Every measurement is a separate process, so the numbers include everything an application pays at startup.
/// System.Xml generates and loads serializer code on first use. Run with <c>--filter *StartupBenchmarks*</c>.
/// </summary>
/// <remarks>
/// These processes run inside BenchmarkDotNet's harness, which favors System.Xml (about 16 ms here, 22 ms in a plain
/// app). For plain-app numbers, with and without ReadyToRun, use benchmarks/System.Text.Xml.StartupProbe.
/// </remarks>
[SimpleJob(RunStrategy.ColdStart, launchCount: 20, warmupCount: 0, iterationCount: 1)]
public class StartupBenchmarks
{
    private Order s_order = null!;

    [GlobalSetup]
    public void Setup() => s_order = Data.CreateOrder(10); // outside the measurement

    [Benchmark(Baseline = true)]
    public long SystemXml()
    {
        var stream = new MemoryStream();
        new SXS.XmlSerializer(typeof(Order)).Serialize(stream, s_order);
        return stream.Length;
    }

    [Benchmark]
    public int SystemTextXml_Reflection() => TX.XmlSerializer.SerializeToUtf8Bytes(s_order).Length;

    [Benchmark]
    public int SystemTextXml_SourceGenerated() => TX.XmlSerializer.SerializeToUtf8Bytes(s_order, BenchXmlContext.Default.Order).Length;
}

/// <summary>
/// Contract creation in a warm process: every call uses new options, so the contracts for Order and Line are built
/// again (by reflection, or from the generated metadata) before one 10-line Order is serialized. Run with
/// <c>--filter *ContractCreationBenchmarks*</c>.
/// </summary>
[MemoryDiagnoser]
public class ContractCreationBenchmarks
{
    private static readonly Order s_order = Data.CreateOrder(10);

    [Benchmark(Baseline = true)]
    public int Reflection() => TX.XmlSerializer.SerializeToUtf8Bytes(s_order, new TX.XmlSerializerOptions()).Length;

    [Benchmark]
    public int SourceGenerated() => TX.XmlSerializer.SerializeToUtf8Bytes(s_order, new BenchXmlContext(new TX.XmlSerializerOptions()).Order).Length;

    /// <summary>Reference: the cached contract (no creation).</summary>
    [Benchmark]
    public int Cached() => TX.XmlSerializer.SerializeToUtf8Bytes(s_order, BenchXmlContext.Default.Order).Length;
}

internal static class ArrayExtensions
{
    public static byte[] Concat(this byte[] first, byte[] second)
    {
        var result = new byte[first.Length + second.Length];
        Buffer.BlockCopy(first, 0, result, 0, first.Length);
        Buffer.BlockCopy(second, 0, result, first.Length, second.Length);
        return result;
    }
}

/// <summary>Builds multi-segment sequences for the reader benchmarks.</summary>
internal sealed class BufferSegment : System.Buffers.ReadOnlySequenceSegment<byte>
{
    private BufferSegment(ReadOnlyMemory<byte> memory, BufferSegment? previous)
    {
        Memory = memory;
        if (previous is not null)
        {
            RunningIndex = previous.RunningIndex + previous.Memory.Length;
            previous.Next = this;
        }
    }

    public static System.Buffers.ReadOnlySequence<byte> Split(byte[] data, int size)
    {
        BufferSegment? first = null;
        BufferSegment? last = null;
        for (int i = 0; i < data.Length; i += size)
        {
            last = new BufferSegment(data.AsSpan(i, Math.Min(size, data.Length - i)).ToArray(), last);
            first ??= last;
        }

        return new System.Buffers.ReadOnlySequence<byte>(first!, 0, last!, last!.Memory.Length);
    }
}

// Documents with their data in elements and in attributes (step 2 of the production list, 2026-11-22: these measured
// the reader's well-formedness checks; a trusted-source option to skip them was not worth it).
// Run: --filter *DocumentShapeBenchmarks*

public class AttributeOrder
{
    [TX.Serialization.XmlAttribute]
    public int Id { get; set; }

    [TX.Serialization.XmlAttribute]
    public string Customer { get; set; } = "";

    [TX.Serialization.XmlElement("Line")]
    public List<AttributeLine> Lines { get; set; } = new();
}

public class AttributeLine
{
    [TX.Serialization.XmlAttribute]
    public string Sku { get; set; } = "";

    [TX.Serialization.XmlAttribute]
    public int Quantity { get; set; }

    [TX.Serialization.XmlAttribute]
    public decimal Price { get; set; }

    [TX.Serialization.XmlAttribute]
    public string Description { get; set; } = "";
}

[MemoryDiagnoser]
public class DocumentShapeBenchmarks
{
    private readonly TX.XmlSerializerOptions _options = new();
    private byte[] _utf8 = null!;

    [Params("Elements", "Attributes")]
    public string Document { get; set; } = "";

    [GlobalSetup]
    public void Setup()
    {
        if (Document == "Elements")
        {
            _utf8 = TX.XmlSerializer.SerializeToUtf8Bytes(Data.CreateOrder(1000));
        }
        else
        {
            _utf8 = AttributeDocument();
        }
    }

    /// <summary>1,000 lines with their data in attributes (indented).</summary>
    public static byte[] AttributeDocument()
    {
        var order = new AttributeOrder { Id = 42, Customer = "Contoso & Sons" };
        for (int i = 0; i < 1000; i++)
        {
            order.Lines.Add(new AttributeLine { Sku = "SKU-" + i, Quantity = i % 7 + 1, Price = 9.99m + i, Description = "Item number " + i });
        }

        return TX.XmlSerializer.SerializeToUtf8Bytes(order, new TX.XmlSerializerOptions { WriteIndented = true });
    }

    [Benchmark]
    public int Utf8XmlReader()
    {
        int count = 0;
        var reader = new TX.Utf8XmlReader(_utf8);
        while (reader.Read())
        {
            count++;
        }

        return count;
    }

    [Benchmark]
    public int XmlDocument()
    {
        using TX.XmlDocument document = TX.XmlDocument.Parse(_utf8);
        return document.RootElement.LocalName.Length;
    }

    [Benchmark]
    public object? Deserialize() =>
        Document == "Elements"
            ? TX.XmlSerializer.Deserialize<Order>(_utf8, _options)
            : TX.XmlSerializer.Deserialize<AttributeOrder>(_utf8, _options);
}
