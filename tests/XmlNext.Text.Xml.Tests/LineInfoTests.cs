using System.Buffers;
using System.IO;
using System.Threading.Tasks;
using XmlNext.Text.Xml.Nodes;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Sxml = System.Xml;

namespace XmlNext.Text.Xml.Tests;

// Line information while reading (step 3 of the production list): the reader's LineNumber / BytePositionInLine /
// CharPositionInLine of the current token, the same whether the document is read at once, in chunks or as segments,
// and on XmlException. All zero-based, as System.Text.Json's; characters are UTF-16 code units.

public class LineInfoOrder
{
    public int Id { get; set; }

    public string? Name { get; set; }
}

[TestClass]
public class LineInfoTests
{
    // Multi-byte characters before tokens: é (2 bytes, 1 char), 😀 (4 bytes, 2 chars).
    private const string Document = "<r>\n  <a x=\"é\" y='2'>té</a>\n  <b>😀<c/></b>\n<!-- end -->\n</r>";

    private readonly record struct Position(string Token, long Line, long Byte, long Char);

    /// <summary>The position of the first <paramref name="marker"/> in <see cref="Document"/>, computed from the string.</summary>
    private static (long Line, long Byte, long Char) Expected(string marker)
    {
        int index = Document.IndexOf(marker, StringComparison.Ordinal);
        Assert.IsGreaterThanOrEqualTo(0, index, marker);
        string before = Document.Substring(0, index);
        int lastNewLine = before.LastIndexOf('\n');
        string inLine = before.Substring(lastNewLine + 1);
        return (before.Split('\n').Length - 1, Encoding.UTF8.GetByteCount(inLine), inLine.Length);
    }

    private static string Describe(ref Utf8XmlReader reader) => reader.TokenType switch
    {
        XmlTokenType.StartElement or XmlTokenType.Attribute => $"{reader.TokenType}:{reader.GetName()}",
        XmlTokenType.EndElement => $"End:{reader.GetName()}",
        _ => reader.TokenType.ToString(),
    };

    private static XmlReaderOptions Options => new() { CommentHandling = XmlCommentHandling.Allow };

    private static List<Position> ReadAll(byte[] data)
    {
        var positions = new List<Position>();
        var reader = new Utf8XmlReader(data, Options);
        while (reader.Read())
        {
            positions.Add(new Position(Describe(ref reader), reader.LineNumber, reader.BytePositionInLine, reader.CharPositionInLine));
        }

        return positions;
    }

    [TestMethod]
    public void TokensKnowWhereTheyStart()
    {
        List<Position> positions = ReadAll(Encoding.UTF8.GetBytes(Document));
        void Check(string token, string marker)
        {
            Position actual = positions.Find(p => p.Token == token);
            Assert.IsNotNull(actual.Token, token);
            (long line, long bytes, long chars) = Expected(marker);
            Assert.AreEqual(new Position(token, line, bytes, chars), actual);
        }

        Check("StartElement:r", "<r>");
        Check("StartElement:a", "<a ");
        Check("Attribute:x", "x=");
        Check("Attribute:y", "y=");
        Check("Text", "té<");
        Check("End:a", "</a>");
        Check("StartElement:b", "<b>");
        Check("StartElement:c", "<c/>");
        Check("End:b", "</b>");
        Check("Comment", "<!--");
        Check("End:r", "</r>");
    }

    [TestMethod]
    public void PositionsCanBeAskedInAnyOrder()
    {
        var reader = new Utf8XmlReader(Encoding.UTF8.GetBytes(Document), Options);
        reader.Read();
        reader.Read();
        Utf8XmlReader early = reader; // a copy on <a> (it shares the reader's line count)
        while (reader.Read() && !(reader.TokenType == XmlTokenType.StartElement && reader.GetName() == "c"))
        {
        }

        (long line, long bytes, long chars) = Expected("<c/>");
        Assert.AreEqual(line, reader.LineNumber);
        Assert.AreEqual(chars, reader.CharPositionInLine);
        Assert.AreEqual(bytes, reader.BytePositionInLine);

        // The copy is asked after the reader went further: the count starts again and is still right.
        // (Only its position: a copy shares the reader's element stack, so its element name follows the reader.)
        (line, bytes, chars) = Expected("<a ");
        Assert.AreEqual(line, early.LineNumber);
        Assert.AreEqual(chars, early.CharPositionInLine);
        Assert.AreEqual(bytes, early.BytePositionInLine);

        // And the reader again, after the copy.
        (line, bytes, chars) = Expected("<c/>");
        Assert.AreEqual(chars, reader.CharPositionInLine);
    }

    [TestMethod]
    public void TheByteOrderMarkIsNotACharacter()
    {
        byte[] data = [0xEF, 0xBB, 0xBF, .. "<r/>"u8];
        var reader = new Utf8XmlReader(data);
        Assert.IsTrue(reader.Read());
        Assert.AreEqual(0L, reader.CharPositionInLine);
        Assert.AreEqual(3L, reader.BytePositionInLine); // bytes count it, as System.Text.Json's
    }

    [TestMethod]
    public void ChunksGiveTheSamePositions()
    {
        byte[] data = Encoding.UTF8.GetBytes(Document);
        List<Position> expected = ReadAll(data);
        for (int chunk = 1; chunk <= data.Length; chunk++)
        {
            var positions = new List<Position>();
            var state = new XmlReaderState(Options);
            int consumed = 0;
            int available = 0;
            while (true)
            {
                available = Math.Min(data.Length, available + chunk);
                bool isFinal = available == data.Length;
                var reader = new Utf8XmlReader(data.AsSpan(consumed, available - consumed), isFinal, state);
                while (reader.Read())
                {
                    positions.Add(new Position(Describe(ref reader), reader.LineNumber, reader.BytePositionInLine, reader.CharPositionInLine));
                }

                consumed += (int)reader.BytesConsumed;
                state = reader.CurrentState;
                if (isFinal)
                {
                    break;
                }
            }

            CollectionAssert.AreEqual(expected, positions, $"chunks of {chunk}");
        }
    }

    [TestMethod]
    public void SegmentsGiveTheSamePositions()
    {
        byte[] data = Encoding.UTF8.GetBytes(Document);
        List<Position> expected = ReadAll(data);
        foreach (int size in new[] { 1, 2, 3, 5, 8, 64 })
        {
            var positions = new List<Position>();
            var reader = new Utf8XmlReader(Split(data, size), isFinalBlock: true, new XmlReaderState(Options));
            while (reader.Read())
            {
                positions.Add(new Position(Describe(ref reader), reader.LineNumber, reader.BytePositionInLine, reader.CharPositionInLine));
            }

            CollectionAssert.AreEqual(expected, positions, $"segments of {size}");
        }
    }

    [TestMethod]
    public void ErrorsHaveTheCharacterPosition()
    {
        const string Malformed = "<r>\n  <é>😀</ë>\n</r>";
        var error = Assert.ThrowsExactly<XmlException>(() => ReadAllStrict(Encoding.UTF8.GetBytes(Malformed)));
        Assert.AreEqual(1L, error.LineNumber);
        Assert.IsNotNull(error.CharPositionInLine);
        Assert.IsNotNull(error.BytePositionInLine);
        Assert.IsLessThan(error.BytePositionInLine!.Value, error.CharPositionInLine!.Value); // multi-byte characters before it
    }

    private static void ReadAllStrict(byte[] data)
    {
        var reader = new Utf8XmlReader(data);
        while (reader.Read())
        {
        }
    }

    [TestMethod]
    public async Task ConversionErrorsPointAtTheValue()
    {
        const string Xml = "<LineInfoOrder>\n  <Name>Ann</Name>\n  <Id>abc</Id>\n</LineInfoOrder>";
        byte[] data = Encoding.UTF8.GetBytes(Xml);

        // The value's text, or the end tag right after it (when the value was read with its element).
        void Check(XmlException error)
        {
            Assert.AreEqual(2L, error.LineNumber, error.Message);
            Assert.IsNotNull(error.CharPositionInLine);
            Assert.IsTrue(error.CharPositionInLine >= "  <Id>".Length && error.CharPositionInLine <= "  <Id>abc".Length, error.CharPositionInLine.ToString());
        }

        Check(Assert.ThrowsExactly<XmlException>(() => XmlSerializer.Deserialize<LineInfoOrder>(Xml)));
        Check(await Assert.ThrowsExactlyAsync<XmlException>(
            async () => await XmlSerializer.DeserializeAsync<LineInfoOrder>(new MemoryStream(data), new XmlSerializerOptions { DefaultBufferSize = 8 })));
    }

    private static XmlLineInfo ExpectedInfo(string marker)
    {
        (long line, long bytes, long chars) = Expected(marker);
        return new XmlLineInfo(line, bytes, chars);
    }

    private static XmlDocumentOptions DomOptions => new() { CommentHandling = XmlCommentHandling.Allow, PreserveLineInfo = true };

    [TestMethod]
    public void TheReadOnlyDomKnowsWhereNodesStart()
    {
        using XmlDocument document = XmlDocument.Parse(Document, new XmlDocumentOptions { CommentHandling = XmlCommentHandling.Allow });
        XmlElement root = document.RootElement;
        XmlElement a = root.EnumerateElements("a").First();
        XmlElement b = root.EnumerateElements("b").First();
        XmlElement c = b.EnumerateElements("c").First();
        XmlAttribute y = a.EnumerateAttributes().First(attribute => attribute.Name == "y");
        XmlElement text = a.EnumerateChildren().First();
        XmlElement comment = root.EnumerateChildren().First(node => node.NodeKind == XmlNodeKind.Comment);

        void Check(string marker, bool found, XmlLineInfo actual)
        {
            Assert.IsTrue(found, marker);
            Assert.AreEqual(ExpectedInfo(marker), actual, marker);
        }

        Check("<r>", root.TryGetLineInfo(out XmlLineInfo info), info);
        Check("<a ", a.TryGetLineInfo(out info), info);
        Check("<c/>", c.TryGetLineInfo(out info), info);
        Check("y=", y.TryGetLineInfo(out info), info);
        Check("té<", text.TryGetLineInfo(out info), info);
        Check("<!--", comment.TryGetLineInfo(out info), info);

        // A clone keeps the lines of the original, although it has the inherited declarations inserted.
        XmlElement clone = b.Clone();
        Check("<b>", clone.TryGetLineInfo(out info), info);
        Check("<c/>", clone.EnumerateElements("c").First().TryGetLineInfo(out info), info);
    }

    [TestMethod]
    public void CopiedElementsKeepTheOriginalLines()
    {
        const string Xml = "<r xmlns:p=\"urn:p\">\n  <p:b q=\"1\">\n    <c/>\n  </p:b>\n</r>";
        var reader = new Utf8XmlReader(Encoding.UTF8.GetBytes(Xml));
        while (reader.Read())
        {
            if (reader.TokenType == XmlTokenType.StartElement && reader.GetName() == "p:b")
            {
                break;
            }
        }

        using XmlDocument copy = XmlDocument.ParseValue(ref reader); // xmlns:p is inserted into the copy's start tag
        XmlElement b = copy.RootElement;
        Assert.IsTrue(b.TryGetLineInfo(out XmlLineInfo info));
        Assert.AreEqual(new XmlLineInfo(1, 2, 2), info);
        Assert.IsTrue(b.EnumerateAttributes().First(attribute => attribute.Name == "q").TryGetLineInfo(out info));
        Assert.AreEqual(new XmlLineInfo(1, "  <p:b ".Length, "  <p:b ".Length), info);
        Assert.IsTrue(b.EnumerateElements("c").First().TryGetLineInfo(out info));
        Assert.AreEqual(new XmlLineInfo(2, 4, 4), info);

        // The inserted declaration is not in the original: it has no position.
        Assert.IsFalse(b.EnumerateAttributes().First(attribute => attribute.Name == "xmlns:p").TryGetLineInfo(out _));

        // A clone of the copy's root (whose start tag already has the inserted declaration) still counts the original.
        XmlElement clone = b.Clone();
        Assert.IsTrue(clone.EnumerateAttributes().First(attribute => attribute.Name == "q").TryGetLineInfo(out info));
        Assert.AreEqual(new XmlLineInfo(1, "  <p:b ".Length, "  <p:b ".Length), info);

        // And a clone of an element that inherits the declaration.
        using XmlDocument original = XmlDocument.Parse(Xml);
        XmlElement inner = original.RootElement.EnumerateElements("p:b").First().Clone();
        Assert.IsTrue(inner.EnumerateAttributes().First(attribute => attribute.Name == "q").TryGetLineInfo(out info));
        Assert.AreEqual(new XmlLineInfo(1, "  <p:b ".Length, "  <p:b ".Length), info);
        Assert.IsTrue(inner.EnumerateElements("c").First().TryGetLineInfo(out info));
        Assert.AreEqual(new XmlLineInfo(2, 4, 4), info);
    }

    [TestMethod]
    public void TheByteOrderMarkIsNotACharacterInTheDom()
    {
        byte[] data = [0xEF, 0xBB, 0xBF, .. "<r><a/></r>"u8];
        using XmlDocument document = XmlDocument.Parse(data);
        Assert.IsTrue(document.RootElement.TryGetLineInfo(out XmlLineInfo info));
        Assert.AreEqual(new XmlLineInfo(0, 3, 0), info);
        Assert.IsTrue(document.RootElement.EnumerateElements("a").First().TryGetLineInfo(out info));
        Assert.AreEqual(new XmlLineInfo(0, 6, 3), info);
    }

    [TestMethod]
    public void TheMutableDomRecordsLinesWhenAsked()
    {
        XmlDocumentNode document = XmlDocumentNode.Parse(Document, DomOptions);
        XmlElementNode root = document.DocumentElement!;
        Assert.IsTrue(root.TryGetLineInfo(out XmlLineInfo info));
        Assert.AreEqual(ExpectedInfo("<r>"), info);
        XmlElementNode c = root.Elements("b").First().Elements("c").First();
        Assert.IsTrue(c.TryGetLineInfo(out info));
        Assert.AreEqual(ExpectedInfo("<c/>"), info);
        XmlNode comment = root.ChildNodes.First(node => node.Kind == XmlNodeKind.Comment);
        Assert.IsTrue(comment.TryGetLineInfo(out info));
        Assert.AreEqual(ExpectedInfo("<!--"), info);

        XmlElementNode element = XmlNode.Parse(Document, DomOptions);
        Assert.IsTrue(element.Elements("a").First().TryGetLineInfo(out info));
        Assert.AreEqual(ExpectedInfo("<a "), info);

        // Off by default, and never for nodes built in code.
        Assert.IsFalse(XmlDocumentNode.Parse(Document).DocumentElement!.TryGetLineInfo(out _));
        Assert.IsFalse(new XmlElementNode("e").TryGetLineInfo(out _));
    }

    [TestMethod]
    public void DocumentsFromSystemXmlHaveNoLines()
    {
        using Sxml.XmlReader source = Sxml.XmlReader.Create(new StringReader(Document));
        using XmlDocument document = XmlDocument.Parse(source);
        Assert.IsFalse(document.RootElement.TryGetLineInfo(out _));
    }

    [TestMethod]
    public void SystemXmlReadersOverTheDomsReportLines()
    {
        // One-based, as System.Xml: an element's position is its name's (after '<').
        (long line, _, long chars) = Expected("<c/>");
        void Check(Sxml.XmlReader reader, string kind)
        {
            using (reader)
            {
                var info = (Sxml.IXmlLineInfo)reader;
                while (reader.Read() && !(reader.NodeType == Sxml.XmlNodeType.Element && reader.LocalName == "c"))
                {
                }

                Assert.IsTrue(info.HasLineInfo(), kind);
                Assert.AreEqual((int)line + 1, info.LineNumber, kind);
                Assert.AreEqual((int)chars + 2, info.LinePosition, kind);
            }
        }

        using XmlDocument readOnly = XmlDocument.Parse(Document);
        Check(readOnly.CreateReader(), "read-only document");
        Check(readOnly.RootElement.CreateReader(), "read-only element");
        Check(XmlDocumentNode.Parse(Document, DomOptions).CreateReader(), "mutable document");

        using Sxml.XmlReader withoutLines = XmlDocumentNode.Parse(Document).CreateReader();
        withoutLines.Read();
        Assert.IsFalse(((Sxml.IXmlLineInfo)withoutLines).HasLineInfo());
    }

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

    private static ReadOnlySequence<byte> Split(byte[] data, int size)
    {
        Segment? first = null;
        Segment? last = null;
        for (int i = 0; i < data.Length; i += size)
        {
            last = new Segment(data.AsMemory(i, Math.Min(size, data.Length - i)).ToArray(), last);
            first ??= last;
        }

        return new ReadOnlySequence<byte>(first!, 0, last!, last!.Memory.Length);
    }
}
