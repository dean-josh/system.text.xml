using System.IO;
using System.IO.Pipelines;
using XmlNext.Text.Xml.Serialization;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Tests;

// Fragments (step 4 of the production list): XmlReaderOptions.AllowMultipleValues (several top-level elements, text and
// CDATA between them, empty input) and DeserializeAsyncEnumerable with topLevelValues (one item per top-level element).

public class FragmentItem
{
    public string? Name { get; set; }

    public int Count { get; set; }
}

[TestClass]
public class FragmentTests
{
    private static XmlReaderOptions Fragment => new() { AllowMultipleValues = true };

    private static List<string> Tokens(string xml, XmlReaderOptions options)
    {
        var tokens = new List<string>();
        var reader = new Utf8XmlReader(Encoding.UTF8.GetBytes(xml), options);
        while (reader.Read())
        {
            tokens.Add(reader.TokenType switch
            {
                XmlTokenType.StartElement => "<" + reader.GetName(),
                XmlTokenType.EndElement => "</" + reader.GetName(),
                XmlTokenType.Attribute => "@" + reader.GetName(),
                _ => reader.TokenType + ":" + reader.GetString(),
            });
        }

        return tokens;
    }

    [TestMethod]
    public void TheReaderReadsFragmentsWhenAllowed()
    {
        const string Xml = "<a/>text<b x='1'>in</b><![CDATA[raw]]><a/>";
        CollectionAssert.AreEqual(
            new[] { "<a", "</a", "Text:text", "<b", "@x", "Text:in", "</b", "CData:raw", "<a", "</a" },
            Tokens(Xml, Fragment));

        // A document still has one root element and no text outside it.
        Assert.ThrowsExactly<XmlException>(() => Tokens("<a/><a/>", default));
        Assert.ThrowsExactly<XmlException>(() => Tokens("<a/>text", default));
        Assert.ThrowsExactly<XmlException>(() => Tokens("<a/><![CDATA[x]]>", default));
    }

    [TestMethod]
    public void EmptyInputIsAnEmptyFragment()
    {
        Assert.IsEmpty(Tokens("", Fragment));
        Assert.IsEmpty(Tokens("  \n ", Fragment));
        Assert.IsEmpty(Tokens("<!-- nothing -->", Fragment));
        Assert.ThrowsExactly<XmlException>(() => Tokens("", default));
    }

    [TestMethod]
    public void DeclarationsAndDoctypesKeepTheirPlace()
    {
        CollectionAssert.AreEqual(new[] { "<a", "</a", "<b", "</b" }, Tokens("<?xml version=\"1.0\"?><a/><b/>", Fragment));
        Assert.ThrowsExactly<XmlException>(() => Tokens("<a/><?xml version=\"1.0\"?><b/>", Fragment));
        Assert.ThrowsExactly<XmlException>(() => Tokens("<a/><!DOCTYPE a><b/>", new XmlReaderOptions { AllowMultipleValues = true, DocumentTypeHandling = XmlDocumentTypeHandling.Skip }));
    }

    [TestMethod]
    public void TopLevelWhitespaceIsReportedOnlyWhenPreserved()
    {
        Assert.AreEqual(4, Tokens("<a/>\n<b/>", Fragment).Count);
        List<string> preserved = Tokens("<a/>\n<b/>", new XmlReaderOptions { AllowMultipleValues = true, PreserveWhitespace = true });
        CollectionAssert.AreEqual(new[] { "<a", "</a", "Whitespace:\n", "<b", "</b" }, preserved);
    }

    [TestMethod]
    public void FragmentsReadInChunksGiveTheSameTokens()
    {
        const string Xml = "<a>1</a>\n<b>2</b>tail<c/>";
        byte[] data = Encoding.UTF8.GetBytes(Xml);
        List<string> expected = Tokens(Xml, Fragment);
        for (int chunk = 1; chunk <= data.Length; chunk++)
        {
            var tokens = new List<string>();
            var state = new XmlReaderState(Fragment);
            int consumed = 0;
            int available = 0;
            while (true)
            {
                available = Math.Min(data.Length, available + chunk);
                bool isFinal = available == data.Length;
                var reader = new Utf8XmlReader(data.AsSpan(consumed, available - consumed), isFinal, state);
                while (reader.Read())
                {
                    tokens.Add(reader.TokenType switch
                    {
                        XmlTokenType.StartElement => "<" + reader.GetName(),
                        XmlTokenType.EndElement => "</" + reader.GetName(),
                        _ => reader.TokenType + ":" + reader.GetString(),
                    });
                }

                consumed += (int)reader.BytesConsumed;
                state = reader.CurrentState;
                if (isFinal)
                {
                    break;
                }
            }

            CollectionAssert.AreEqual(expected, tokens, $"chunks of {chunk}");
        }
    }

    private static async Task<List<FragmentItem?>> ReadAll(IAsyncEnumerable<FragmentItem?> items)
    {
        var list = new List<FragmentItem?>();
        await foreach (FragmentItem? item in items)
        {
            list.Add(item);
        }

        return list;
    }

    private const string Items = "<FragmentItem><Name>a</Name><Count>1</Count></FragmentItem>\n<FragmentItem><Name>b</Name><Count>2</Count></FragmentItem>\n<FragmentItem><Name>c</Name><Count>3</Count></FragmentItem>\n";

    [TestMethod]
    public async Task TopLevelValuesAreItems()
    {
        foreach (int bufferSize in new[] { 1, 7, 64, 16 * 1024 })
        {
            var options = new XmlSerializerOptions { DefaultBufferSize = bufferSize };
            List<FragmentItem?> items = await ReadAll(XmlSerializer.DeserializeAsyncEnumerable<FragmentItem>(
                new MemoryStream(Encoding.UTF8.GetBytes("<?xml version=\"1.0\"?>\n" + Items)), topLevelValues: true, options));
            Assert.HasCount(3, items, $"buffer {bufferSize}");
            Assert.AreEqual("b", items[1]!.Name);
            Assert.AreEqual(3, items[2]!.Count);
        }

        var pipe = new Pipe();
        await pipe.Writer.WriteAsync(Encoding.UTF8.GetBytes(Items));
        await pipe.Writer.CompleteAsync();
        Assert.HasCount(3, await ReadAll(XmlSerializer.DeserializeAsyncEnumerable<FragmentItem>(pipe.Reader, topLevelValues: true)));

        Assert.IsEmpty(await ReadAll(XmlSerializer.DeserializeAsyncEnumerable<FragmentItem>(new MemoryStream(), topLevelValues: true)));

        // Without topLevelValues the input is one document: the elements are not the children of one root.
        await Assert.ThrowsAsync<XmlException>(async () => await ReadAll(XmlSerializer.DeserializeAsyncEnumerable<FragmentItem>(
            new MemoryStream(Encoding.UTF8.GetBytes(Items)), topLevelValues: false)));
    }

    [TestMethod]
    public async Task TopLevelValuesMustBeNamedAsTheRoot()
    {
        const string Mixed = "<FragmentItem><Name>a</Name></FragmentItem><Other/>";
        XmlException error = await Assert.ThrowsExactlyAsync<XmlException>(async () => await ReadAll(
            XmlSerializer.DeserializeAsyncEnumerable<FragmentItem>(new MemoryStream(Encoding.UTF8.GetBytes(Mixed)), topLevelValues: true)));
        Assert.Contains("was not expected", error.Message);
        Assert.AreEqual(0L, error.LineNumber);

        // Text between items is ignored, or rejected when unmapped content is disallowed.
        const string WithText = "<FragmentItem/>noise<FragmentItem/>";
        Assert.HasCount(2, await ReadAll(XmlSerializer.DeserializeAsyncEnumerable<FragmentItem>(new MemoryStream(Encoding.UTF8.GetBytes(WithText)), topLevelValues: true)));
        var strict = new XmlSerializerOptions { UnmappedMemberHandling = XmlUnmappedMemberHandling.Disallow };
        await Assert.ThrowsExactlyAsync<XmlException>(async () => await ReadAll(
            XmlSerializer.DeserializeAsyncEnumerable<FragmentItem>(new MemoryStream(Encoding.UTF8.GetBytes(WithText)), topLevelValues: true, strict)));
    }

    [TestMethod]
    public void ElementsOfAFragmentCanBeParsedOneByOne()
    {
        var reader = new Utf8XmlReader(Encoding.UTF8.GetBytes(Items), Fragment);
        var names = new List<string>();
        while (reader.Read())
        {
            if (reader.TokenType == XmlTokenType.StartElement)
            {
                names.Add(XmlSerializer.Deserialize<FragmentItem>(ref reader)!.Name!);
            }
        }

        CollectionAssert.AreEqual(new[] { "a", "b", "c" }, names);
    }
}
