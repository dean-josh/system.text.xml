using System.IO;
using System.IO.Pipelines;
using System.Text;
using XmlNext.Text.Xml;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Tests;

public class DiagOrder
{
    public int Id { get; set; }

    public string Customer { get; set; } = "";

    public DateTime Placed { get; set; }

    public List<DiagLine> Lines { get; set; } = [];
}

public class DiagLine
{
    public string Sku { get; set; } = "";

    public int Quantity { get; set; }

    public decimal Price { get; set; }
}

/// <summary>
/// Not a correctness test: counts the work of streaming deserialization (passes, scans for incomplete elements, buffer
/// moves) for the StreamingReadProfile document, from a Stream and from a PipeReader, and writes it to
/// streaming-counters.txt next to the test assembly.
/// </summary>
[TestClass]
[DoNotParallelize]
public class StreamingDiagnosticsTests
{
    [TestMethod]
    [TestCategory("Diagnostics")]
    public async Task CountStreamingWork()
    {
        var report = new StringBuilder();
        await Count(1_000, report);
        await Count(10_000, report);
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "streaming-counters.txt"), report.ToString());
        Console.WriteLine(report);
    }

    private static async Task Count(int lines, StringBuilder report)
    {
        var order = new DiagOrder { Id = 42, Customer = "Contoso & Sons", Placed = new DateTime(2026, 10, 4, 9, 30, 0, DateTimeKind.Utc) };
        for (int i = 0; i < lines; i++)
        {
            order.Lines.Add(new DiagLine { Sku = "SKU-" + i, Quantity = i % 7 + 1, Price = 9.99m + i });
        }

        byte[] data = XmlSerializer.SerializeToUtf8Bytes(order);
        report.Append($"document: {lines} lines, {data.Length} bytes\n");
        int iterations = lines <= 1_000 ? 400 : 40;
        double memory = Time(() => XmlSerializer.Deserialize<DiagOrder>(data), iterations);
        report.Append($"timing: in memory {memory:F1} us\n");

        // Each streaming path with the scan for incomplete elements, then with optimistic runs (the experiment).
        bool saved = XmlStreamingCounters.UseOptimisticRuns;
        try
        {
            foreach (bool optimistic in new[] { false, true })
            {
                XmlStreamingCounters.UseOptimisticRuns = optimistic;
                string mode = optimistic ? "optimistic" : "scan";
                await CountOne(data, lines, mode, report);

                // Rough timings (not a benchmark), after a warm-up. 1 MB: the whole document in one buffer (one-shot path).
                double stream = Time(() => XmlSerializer.Deserialize<DiagOrder>(new MemoryStream(data)), iterations);
                report.Append($"timing [{mode}]: stream {stream:F1} us ({stream / memory:F2}x)\n");
                foreach (int size in new[] { 4 * 1024, 64 * 1024, 1024 * 1024 })
                {
                    var options = new XmlSerializerOptions { DefaultBufferSize = size };
                    double sized = Time(() => XmlSerializer.Deserialize<DiagOrder>(new MemoryStream(data), options), iterations);
                    report.Append($"timing [{mode}]: stream, {size / 1024} KB buffer {sized:F1} us ({sized / memory:F2}x)\n");
                }

                double pipeTime = Time(() =>
                {
                    PipeReader reader = PipeReader.Create(new MemoryStream(data));
                    DiagOrder? value = XmlSerializer.DeserializeAsync<DiagOrder>(reader).AsTask().GetAwaiter().GetResult();
                    reader.Complete();
                    return value;
                }, iterations);
                report.Append($"timing [{mode}]: pipe {pipeTime:F1} us ({pipeTime / memory:F2}x)\n");

                // Small pipe segments: many passes, so a cost per pass shows.
                double smallPipe = Time(() =>
                {
                    PipeReader reader = PipeReader.Create(new MemoryStream(data), new StreamPipeReaderOptions(bufferSize: 1024, minimumReadSize: 512));
                    DiagOrder? value = XmlSerializer.DeserializeAsync<DiagOrder>(reader).AsTask().GetAwaiter().GetResult();
                    reader.Complete();
                    return value;
                }, iterations);
                report.Append($"timing [{mode}]: pipe, 1 KB segments {smallPipe:F1} us ({smallPipe / memory:F2}x)\n");
            }
        }
        finally
        {
            XmlStreamingCounters.UseOptimisticRuns = saved;
        }

        // The scan for incomplete elements over the whole document (each pass scans its buffer once).
        double scan = Time(() => { XmlElementFrontier.Scan(data, 0); return null; }, iterations);
        report.Append($"timing: frontier scan of the document {scan:F1} us ({scan / memory:F2}x)\n");

        // Reading the document token by token with the reader alone (no deserialization), in memory.
        double tokens = Time(() =>
        {
            var reader = new Utf8XmlReader(data);
            while (reader.Read())
            {
            }

            return null;
        }, iterations);
        report.Append($"timing: reader tokens {tokens:F1} us ({tokens / memory:F2}x)\n");
    }

    private static async Task CountOne(byte[] data, int lines, string mode, StringBuilder report)
    {
        try
        {
            XmlStreamingCounters.Enabled = true;

            XmlStreamingCounters.Reset();
            DiagOrder? fromSyncStream = XmlSerializer.Deserialize<DiagOrder>(new MemoryStream(data));
            report.Append($"[{mode}] Stream (sync): ").AppendLine(XmlStreamingCounters.Report());

            XmlStreamingCounters.Reset();
            DiagOrder? fromStream = await XmlSerializer.DeserializeAsync<DiagOrder>(new MemoryStream(data));
            report.Append($"[{mode}] Stream: ").AppendLine(XmlStreamingCounters.Report());

            XmlStreamingCounters.Reset();
            PipeReader pipe = PipeReader.Create(new MemoryStream(data));
            DiagOrder? fromPipe = await XmlSerializer.DeserializeAsync<DiagOrder>(pipe);
            await pipe.CompleteAsync();
            report.Append($"[{mode}] Pipe:   ").AppendLine(XmlStreamingCounters.Report());

            Assert.HasCount(lines, fromSyncStream!.Lines);
            Assert.HasCount(lines, fromStream!.Lines);
            Assert.HasCount(lines, fromPipe!.Lines);
            Assert.AreEqual(XmlSerializer.Serialize(fromSyncStream), XmlSerializer.Serialize(XmlSerializer.Deserialize<DiagOrder>(data)));
        }
        finally
        {
            XmlStreamingCounters.Enabled = false;
        }
    }

    private static double Time(Func<DiagOrder?> action, int iterations)
    {
        for (int i = 0; i < iterations; i++)
        {
            action();
        }

        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < iterations; i++)
        {
            action();
        }

        return watch.Elapsed.TotalMilliseconds * 1000 / iterations;
    }
}
