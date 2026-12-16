using System.Buffers;
using System.IO.Pipelines;
using System.Text;
using XmlNext.Text.Xml;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Tests;

/// <summary>
/// <see cref="Utf8XmlReader"/> over a multi-segment <see cref="ReadOnlySequence{T}"/>, and <c>DeserializeAsync(PipeReader)</c> with
/// live, paused, segmented and malformed pipes. However the input is split, the result must be the same as reading one span.
/// </summary>
[TestClass]
public class SequenceReaderTests
{
    private static readonly int[] s_segmentSizes = [1, 2, 3, 7, 64, 1000];

    private sealed class Segment : ReadOnlySequenceSegment<byte>
    {
        public Segment(ReadOnlyMemory<byte> memory, Segment? previous)
        {
            Memory = memory;
            if (previous is not null)
            {
                RunningIndex = previous.RunningIndex + previous.Memory.Length;
                previous.Next = this;
            }
        }
    }

    /// <summary>Splits the data into segments of <paramref name="size"/> bytes, each in its own array, optionally with empty segments between them.</summary>
    private static ReadOnlySequence<byte> Split(byte[] data, int size, bool withEmptySegments = false)
    {
        Segment? first = null;
        Segment? last = null;
        void Add(ReadOnlyMemory<byte> memory)
        {
            last = new Segment(memory, last);
            first ??= last;
        }

        if (withEmptySegments)
        {
            Add(ReadOnlyMemory<byte>.Empty);
        }

        for (int i = 0; i < data.Length; i += size)
        {
            Add(data.AsSpan(i, Math.Min(size, data.Length - i)).ToArray());
            if (withEmptySegments)
            {
                Add(ReadOnlyMemory<byte>.Empty);
            }
        }

        if (first is null)
        {
            return ReadOnlySequence<byte>.Empty;
        }

        return new ReadOnlySequence<byte>(first, 0, last!, last!.Memory.Length);
    }

    private static readonly XmlReaderOptions s_allTokens = new()
    {
        CommentHandling = XmlCommentHandling.Allow,
        ReadProcessingInstructions = true,
        ReadXmlDeclaration = true,
        PreserveWhitespace = true,
    };

    private static string Describe(ref Utf8XmlReader reader, bool withOffsets)
    {
        var sb = new StringBuilder().Append(reader.TokenType).Append('|').Append(reader.CurrentDepth);
        switch (reader.TokenType)
        {
            case XmlTokenType.StartElement:
                sb.Append('|').Append(reader.GetName()).Append('|').Append(reader.IsEmptyElement);
                if (withOffsets && reader.TryGetAttribute("last", out string? last)) // complete input only
                {
                    sb.Append("|last=").Append(last); // every attribute of the tag is visible from its StartElement
                }

                break;
            case XmlTokenType.EndElement:
                sb.Append('|').Append(reader.GetName());
                break;
            case XmlTokenType.Attribute:
            case XmlTokenType.ProcessingInstruction:
                sb.Append('|').Append(reader.GetName()).Append('=').Append(reader.GetString());
                break;
            case XmlTokenType.Text:
            case XmlTokenType.Whitespace:
            case XmlTokenType.CData:
            case XmlTokenType.Comment:
                sb.Append('|').Append(reader.GetString()).Append('|').Append(Encoding.UTF8.GetString(reader.ValueSpan));
                break;
        }

        if (withOffsets)
        {
            sb.Append('@').Append(reader.TokenStartIndex).Append('-').Append(reader.BytesConsumed);
        }

        return sb.ToString();
    }

    private static List<string> ReadSpan(byte[] data)
    {
        var tokens = new List<string>();
        var reader = new Utf8XmlReader(data, s_allTokens);
        while (reader.Read())
        {
            tokens.Add(Describe(ref reader, withOffsets: true));
        }

        return tokens;
    }

    private static List<string> ReadSequence(ReadOnlySequence<byte> data)
    {
        var tokens = new List<string>();
        var reader = new Utf8XmlReader(data, s_allTokens);
        while (reader.Read())
        {
            tokens.Add(Describe(ref reader, withOffsets: true));
        }

        Assert.AreEqual(data.Length, reader.BytesConsumed);
        Assert.IsTrue(data.Slice(reader.Position).IsEmpty);
        return tokens;
    }

    private static string Document()
    {
        var sb = new StringBuilder("﻿<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<!-- head -->\n<root xmlns=\"urn:r\" xmlns:p=\"urn:p\">\n");
        for (int i = 0; i < 40; i++)
        {
            sb.Append($"  <p:item id=\"{i}\" note='a &gt; b \"q\" {i}' long=\"{new string('v', i * 7)}\" last=\"L{i}\">")
              .Append($"text &amp; more {i} é😀 {new string('t', i * 11)}")
              .Append($"<![CDATA[<raw> {i} ]]]]><?pi data {i}?><!-- c {i} --><empty a=\"{i}\"/>")
              .Append("</p:item>\n");
        }

        return sb.Append("</root>\n<!-- tail -->\n").ToString();
    }

    [TestMethod]
    public void TokensAreTheSameHoweverTheInputIsSplit()
    {
        byte[] data = Encoding.UTF8.GetBytes(Document());
        List<string> expected = ReadSpan(data);

        foreach (int size in s_segmentSizes)
        {
            CollectionAssert.AreEqual(expected, ReadSequence(Split(data, size)), $"segments of {size}");
            CollectionAssert.AreEqual(expected, ReadSequence(Split(data, size, withEmptySegments: true)), $"segments of {size} and empty ones");
        }

        CollectionAssert.AreEqual(expected, ReadSequence(new ReadOnlySequence<byte>(data)), "one segment");
    }

    [TestMethod]
    public void PartialSequencesContinueWithTheState()
    {
        byte[] data = Encoding.UTF8.GetBytes(Document());
        var expected = new List<string>();
        var whole = new Utf8XmlReader(data, s_allTokens);
        while (whole.Read())
        {
            expected.Add(Describe(ref whole, withOffsets: false));
        }

        foreach (int size in new[] { 1, 5, 64 })
        {
            ReadOnlySequence<byte> all = Split(data, size);
            var tokens = new List<string>();
            var state = new XmlReaderState(s_allTokens);
            long consumed = 0;
            long available = 0;
            while (true)
            {
                available = Math.Min(data.Length, available + 37);
                bool final = available == data.Length;
                ReadOnlySequence<byte> chunk = all.Slice(consumed, available - consumed);
                var reader = new Utf8XmlReader(chunk, final, state);
                while (reader.Read())
                {
                    tokens.Add(Describe(ref reader, withOffsets: false));
                }

                Assert.AreEqual(chunk.Slice(0, reader.BytesConsumed).Length, chunk.Slice(chunk.Start, reader.Position).Length);
                consumed += reader.BytesConsumed;
                state = reader.CurrentState;
                if (final)
                {
                    break;
                }
            }

            CollectionAssert.AreEqual(expected, tokens, $"segments of {size}");
        }
    }

    [TestMethod]
    public void ErrorsReportTheSameLine()
    {
        byte[] data = Encoding.UTF8.GetBytes("<a>\n  <b x='1'>\n   some text\n  </c>\n</a>");
        XmlException expected = Assert.ThrowsExactly<XmlException>(() => ReadSpan(data));
        foreach (int size in s_segmentSizes)
        {
            XmlException actual = Assert.ThrowsExactly<XmlException>(() => ReadSequence(Split(data, size)));
            Assert.AreEqual(expected.LineNumber, actual.LineNumber, $"segments of {size}");
            Assert.AreEqual(expected.BytePositionInLine, actual.BytePositionInLine, $"segments of {size}");
        }
    }

    [TestMethod]
    public void SkipAndTrySkipCrossSegments()
    {
        byte[] data = Encoding.UTF8.GetBytes(Document());
        foreach (int size in s_segmentSizes)
        {
            var reader = new Utf8XmlReader(Split(data, size));
            while (reader.Read() && reader.TokenType != XmlTokenType.StartElement)
            {
            }

            reader.Read(); // the first item (attributes of the root are not reported as elements)
            while (reader.TokenType != XmlTokenType.StartElement)
            {
                reader.Read();
            }

            reader.Skip();
            Assert.AreEqual(XmlTokenType.EndElement, reader.TokenType);
            Assert.AreEqual("p:item", reader.GetName());

            // Partial data: TrySkip of the root fails and leaves the reader where it was.
            ReadOnlySequence<byte> half = Split(data, size).Slice(0, data.Length / 2);
            var partial = new Utf8XmlReader(half, isFinalBlock: false, new XmlReaderState());
            while (partial.Read() && partial.TokenType != XmlTokenType.StartElement)
            {
            }

            long before = partial.BytesConsumed;
            Assert.IsFalse(partial.TrySkip());
            Assert.AreEqual(before, partial.BytesConsumed);
            Assert.AreEqual("root", partial.GetName());
            Assert.IsTrue(partial.Read());
        }
    }

    [TestMethod]
    public void SerializerReadsSequences()
    {
        var orders = new List<Order>();
        for (int i = 0; i < 30; i++)
        {
            orders.Add(new Order { Id = i, Customer = "Customer & " + i + new string('c', i * 13), Tags = ["a", "b" + i], Lines = { new Line { Sku = "S" + i, Quantity = i } } });
        }

        byte[] data = XmlSerializer.SerializeToUtf8Bytes(orders);
        string expected = XmlSerializer.Serialize(orders);
        foreach (int size in s_segmentSizes)
        {
            var reader = new Utf8XmlReader(Split(data, size));
            List<Order>? back = XmlSerializer.Deserialize<List<Order>>(ref reader);
            Assert.AreEqual(expected, XmlSerializer.Serialize(back), $"segments of {size}");
        }
    }

    [TestMethod]
    public void DocumentsFromSequences()
    {
        byte[] data = Encoding.UTF8.GetBytes(Document());
        string expected;
        string expectedValue;
        using (XmlDocument whole = XmlDocument.Parse(data))
        {
            expected = whole.RootElement.GetRawXml();
        }

        var spanReader = new Utf8XmlReader(data);
        expectedValue = ParseSecondItem(ref spanReader);

        foreach (int size in s_segmentSizes)
        {
            using (XmlDocument document = XmlDocument.Parse(Split(data, size)))
            {
                Assert.AreEqual(expected, document.RootElement.GetRawXml(), $"segments of {size}");
            }

            var reader = new Utf8XmlReader(Split(data, size));
            Assert.AreEqual(expectedValue, ParseSecondItem(ref reader), $"ParseValue, segments of {size}");
        }
    }

    private static string ParseSecondItem(ref Utf8XmlReader reader)
    {
        int items = 0;
        while (reader.Read())
        {
            if (reader.TokenType == XmlTokenType.StartElement && reader.GetName() == "p:item" && ++items == 2)
            {
                using XmlDocument value = XmlDocument.ParseValue(ref reader);
                return value.RootElement.GetRawXml();
            }
        }

        throw new AssertFailedException("The second item was not found.");
    }

    // ------------------------------------------------------------------ PipeReader

    private static string PeopleXml(int count, int nameLength = 0)
    {
        var sb = new StringBuilder("<?xml version=\"1.0\"?>\n<ArrayOfPerson>\n");
        for (int i = 0; i < count; i++)
        {
            sb.Append($"  <Person><Name>Person {i} &amp; {new string('n', nameLength)}</Name><Age>{i}</Age></Person>\n");
        }

        return sb.Append("</ArrayOfPerson>\n").ToString();
    }

    /// <summary>Writes the data to the pipe in chunks, flushing each, while it is being read.</summary>
    private static async Task WriteInChunks(PipeWriter writer, byte[] data, int chunk)
    {
        for (int i = 0; i < data.Length; i += chunk)
        {
            FlushResult result = await writer.WriteAsync(data.AsMemory(i, Math.Min(chunk, data.Length - i)));
            if (result.IsCompleted)
            {
                break; // the reader is done
            }
        }

        await writer.CompleteAsync();
    }

    private static async Task<T> WithTimeout<T>(Task<T> task)
    {
        Task finished = await Task.WhenAny(task, Task.Delay(TimeSpan.FromSeconds(60)));
        Assert.AreSame(task, finished, "The read did not finish (stalled pipe).");
        return await task;
    }

    [TestMethod]
    public async Task LivePipeIsReadAsDataArrives()
    {
        byte[] data = Encoding.UTF8.GetBytes(PeopleXml(3000));
        foreach (int chunk in new[] { 7, 100, 5000 })
        {
            foreach (int segment in new[] { 16, 4096 })
            {
                var pipe = new Pipe(new PipeOptions(minimumSegmentSize: segment, useSynchronizationContext: false));
                Task writing = WriteInChunks(pipe.Writer, data, chunk);
                List<Person>? people = await WithTimeout(XmlSerializer.DeserializeAsync<List<Person>>(pipe.Reader).AsTask());
                await writing;

                Assert.HasCount(3000, people!, $"chunks of {chunk}, segments of {segment}");
                Assert.AreEqual("Person 2999 & ", people![2999].Name);
                Assert.AreEqual(1234, people[1234].Age);
            }
        }
    }

    [TestMethod]
    public async Task CompletedPipeWithManySegments()
    {
        byte[] data = Encoding.UTF8.GetBytes(PeopleXml(100));
        var pipe = new Pipe(new PipeOptions(minimumSegmentSize: 16));
        await WriteInChunks(pipe.Writer, data, 10);

        List<Person>? people = await XmlSerializer.DeserializeAsync<List<Person>>(pipe.Reader, new XmlSerializerOptions { DefaultBufferSize = 1 << 20 });
        Assert.HasCount(100, people!);
        Assert.AreEqual("Person 99 & ", people![99].Name);
    }

    [TestMethod]
    public async Task LargeValueDoesNotStallAPausingWriter()
    {
        // A 200 KB name is read only once complete, and the writer pauses at 8 KB of unconsumed data: the reader must not
        // wait for the value inside the pipe.
        byte[] data = Encoding.UTF8.GetBytes(PeopleXml(3, nameLength: 200_000));
        var pipe = new Pipe(new PipeOptions(pauseWriterThreshold: 8192, resumeWriterThreshold: 4096, minimumSegmentSize: 512, useSynchronizationContext: false));
        Task writing = WriteInChunks(pipe.Writer, data, 1000);
        List<Person>? people = await WithTimeout(XmlSerializer.DeserializeAsync<List<Person>>(pipe.Reader, new XmlSerializerOptions { DefaultBufferSize = 1024 }).AsTask());
        await writing;

        Assert.HasCount(3, people!);
        Assert.AreEqual(200_000 + "Person 2 & ".Length, people![2].Name.Length);
    }

    [TestMethod]
    public async Task NonUtf8PipeIsConverted()
    {
        string xml = PeopleXml(500).Replace("<?xml version=\"1.0\"?>", "<?xml version=\"1.0\" encoding=\"utf-16\"?>");
        byte[] data = [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(xml)];
        var pipe = new Pipe(new PipeOptions(minimumSegmentSize: 64, useSynchronizationContext: false));
        Task writing = WriteInChunks(pipe.Writer, data, 333);
        List<Person>? people = await WithTimeout(XmlSerializer.DeserializeAsync<List<Person>>(pipe.Reader).AsTask());
        await writing;

        Assert.HasCount(500, people!);
        Assert.AreEqual("Person 499 & ", people![499].Name);
    }

    [TestMethod]
    public async Task MalformedPipeInputThrowsAndEndsTheRead()
    {
        byte[] data = Encoding.UTF8.GetBytes(PeopleXml(2000).Replace("<Age>1500</Age>", "<Age>1500</Agx>"));
        var pipe = new Pipe(new PipeOptions(minimumSegmentSize: 256, useSynchronizationContext: false));
        Task writing = WriteInChunks(pipe.Writer, data, 4000);
        await Assert.ThrowsAsync<XmlException>(async () => await XmlSerializer.DeserializeAsync<List<Person>>(pipe.Reader));

        // The read was ended: the caller can still read (and complete) the pipe.
        ReadResult rest = await pipe.Reader.ReadAsync();
        pipe.Reader.AdvanceTo(rest.Buffer.End);
        await pipe.Reader.CompleteAsync();
        await writing;
    }
}
