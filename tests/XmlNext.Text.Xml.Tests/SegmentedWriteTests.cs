using System.Buffers;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Tests;

/// <summary>Values written in segments (Utf8JsonWriter's WriteStringValueSegment / WriteBase64StringSegment).</summary>
[TestClass]
public class SegmentedWriteTests
{
    private static string Write(Action<Utf8XmlWriter> write)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8XmlWriter(buffer))
        {
            writer.WriteStartElement("r");
            write(writer);
            writer.WriteEndElement();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private static string Whole(string text) => Write(w => w.WriteStringValue(text));

    [TestMethod]
    public void TextSegmentsAreOneValue()
    {
        // Every split of a text with escapes and a surrogate pair gives what writing it at once gives.
        const string Text = "a<b & c>\r\n😀é\tend";
        string expected = Whole(Text);
        for (int split = 0; split <= Text.Length; split++)
        {
            int at = split;
            Assert.AreEqual(expected, Write(w =>
            {
                w.WriteStringValueSegment(Text.AsSpan(0, at), isFinalSegment: false);
                w.WriteStringValueSegment(Text.AsSpan(at), isFinalSegment: true);
            }), $"split at {at}");
        }

        // One character at a time, with empty parts.
        Assert.AreEqual(expected, Write(w =>
        {
            foreach (char c in Text)
            {
                w.WriteStringValueSegment([c], isFinalSegment: false);
                w.WriteStringValueSegment(ReadOnlySpan<char>.Empty, isFinalSegment: false);
            }

            w.WriteStringValueSegment(ReadOnlySpan<char>.Empty, isFinalSegment: true);
        }));

        byte[] utf8 = Encoding.UTF8.GetBytes(Text);
        for (int split = 0; split <= utf8.Length; split++)
        {
            int at = split;
            Assert.AreEqual(expected, Write(w =>
            {
                w.WriteStringValueSegment(utf8.AsSpan(0, at), isFinalSegment: false);
                w.WriteStringValueSegment(utf8.AsSpan(at), isFinalSegment: true);
            }), $"UTF-8 split at {at}");
        }
    }

    [TestMethod]
    public void Base64SegmentsAreOneValue()
    {
        byte[] data = new byte[50];
        new Random(5).NextBytes(data);
        string expected = Write(w => w.WriteBase64StringValue(data));
        Assert.AreEqual("<r>" + Convert.ToBase64String(data) + "</r>", expected);

        int[] sizes = [1, 2, 3, 4, 5, 7, 49];
        foreach (int size in sizes)
        {
            Assert.AreEqual(expected, Write(w =>
            {
                for (int i = 0; i < data.Length; i += size)
                {
                    w.WriteBase64StringSegment(data.AsSpan(i, Math.Min(size, data.Length - i)), isFinalSegment: false);
                }

                w.WriteBase64StringSegment(ReadOnlySpan<byte>.Empty, isFinalSegment: true);
            }), $"parts of {size}");
        }

        for (int split = 0; split <= data.Length; split++)
        {
            int at = split;
            Assert.AreEqual(expected, Write(w =>
            {
                w.WriteBase64StringSegment(data.AsSpan(0, at), isFinalSegment: false);
                w.WriteBase64StringSegment(data.AsSpan(at), isFinalSegment: true);
            }), $"split at {at}");
        }
    }

    [TestMethod]
    public void SegmentsMustBeFinishedAndOfOneKind()
    {
        Assert.ThrowsExactly<InvalidOperationException>(() => Write(w =>
        {
            w.WriteStringValueSegment("a".AsSpan(), isFinalSegment: false);
            w.WriteEndElement();
        }));
        Assert.ThrowsExactly<InvalidOperationException>(() => Write(w =>
        {
            w.WriteStringValueSegment("a".AsSpan(), isFinalSegment: false);
            w.WriteStringValue("b");
        }));
        Assert.ThrowsExactly<InvalidOperationException>(() => Write(w =>
        {
            w.WriteStringValueSegment("a".AsSpan(), isFinalSegment: false);
            w.WriteStartElement("x");
        }));
        Assert.ThrowsExactly<InvalidOperationException>(() => Write(w =>
        {
            w.WriteStringValueSegment("a".AsSpan(), isFinalSegment: false);
            w.WriteBase64StringSegment([1], isFinalSegment: true);
        }));

        // A high surrogate left unpaired at the end.
        Assert.ThrowsExactly<ArgumentException>(() => Write(w =>
        {
            w.WriteStringValueSegment("a\uD83D".AsSpan(), isFinalSegment: false);
            w.WriteStringValueSegment(ReadOnlySpan<char>.Empty, isFinalSegment: true);
        }));
        Assert.ThrowsExactly<ArgumentException>(() => Write(w =>
        {
            w.WriteStringValueSegment("a\uD83D".AsSpan(), isFinalSegment: false);
            w.WriteStringValueSegment("b".AsSpan(), isFinalSegment: true);
        }));

        // A segment outside the root element fails without leaving the writer in a segment.
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8XmlWriter(buffer))
        {
            Assert.ThrowsExactly<InvalidOperationException>(() => writer.WriteStringValueSegment("a".AsSpan(), isFinalSegment: false));
            writer.WriteStartElement("r");
            writer.WriteEndElement();
        }

        Assert.AreEqual("<r />", Encoding.UTF8.GetString(buffer.WrittenSpan));

        // After a final part the writer goes on normally.
        Assert.AreEqual("<r>ab<x /></r>", Write(w =>
        {
            w.WriteStringValueSegment("a".AsSpan(), isFinalSegment: false);
            w.WriteStringValueSegment("b".AsSpan(), isFinalSegment: true);
            w.WriteStartElement("x");
            w.WriteEndElement();
        }));
    }
}
