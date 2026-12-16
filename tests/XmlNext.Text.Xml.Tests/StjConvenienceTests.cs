using System.IO;
using XmlNext.Text.Xml.Nodes;
using XmlNext.Text.Xml.Serialization;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Tests;

public class SpanPerson
{
    public string? Name { get; set; }

    public int Age { get; set; }
}

[XmlSerializable(typeof(SpanPerson))]
internal partial class SpanPersonContext : XmlSerializerContext
{
}

/// <summary>Counterparts of System.Text.Json conveniences: JsonNode.ParseAsync, Deserialize(ReadOnlySpan&lt;char&gt;), GetArrayLength.</summary>
[TestClass]
public class StjConvenienceTests
{
    private const string Person = "<SpanPerson><Name>Ann</Name><Age>42</Age></SpanPerson>";

    [TestMethod]
    public async Task MutableTreesParseAsynchronously()
    {
        XmlElementNode root = await XmlNode.ParseAsync(new MemoryStream(Encoding.UTF8.GetBytes("<a><b>hi</b></a>")));
        Assert.AreEqual("hi", root.Element("b")!.Text);

        // The encoding is detected (UTF-16 with a BOM).
        byte[] utf16 = [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes("<?xml version=\"1.0\" encoding=\"utf-16\"?><r>é</r>")];
        XmlDocumentNode document = await XmlDocumentNode.ParseAsync(new MemoryStream(utf16));
        Assert.AreEqual("é", document.DocumentElement!.Text);

        byte[] large = Encoding.UTF8.GetBytes("<r>" + new string('x', 10_000) + "</r>");
        var limited = new XmlDocumentOptions { MaxDocumentSize = 5000 };
        await Assert.ThrowsExactlyAsync<XmlException>(async () => await XmlNode.ParseAsync(new MemoryStream(large), limited));
        await Assert.ThrowsExactlyAsync<XmlException>(async () => await XmlDocumentNode.ParseAsync(new MemoryStream(large), limited));

        using var cancelled = new System.Threading.CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(async () => await XmlNode.ParseAsync(new MemoryStream(large), default, cancelled.Token));
    }

    [TestMethod]
    public void TextSpansDeserialize()
    {
        // A slice of a larger buffer, as text read into a char array.
        char[] buffer = ("[[" + Person + "]]").ToCharArray();
        ReadOnlySpan<char> xml = buffer.AsSpan(2, Person.Length);

        Assert.AreEqual("Ann", XmlSerializer.Deserialize<SpanPerson>(xml)!.Name);
        Assert.AreEqual(42, XmlSerializer.Deserialize<SpanPerson>(xml, SpanPersonContext.Default.SpanPerson)!.Age);
        Assert.AreEqual("Ann", ((SpanPerson)XmlSerializer.Deserialize(xml, typeof(SpanPerson))!).Name);
        Assert.AreEqual("Ann", ((SpanPerson)XmlSerializer.Deserialize(xml, (Serialization.Metadata.XmlTypeInfo)SpanPersonContext.Default.SpanPerson)!).Name);
        Assert.AreEqual("Ann", ((SpanPerson)XmlSerializer.Deserialize(xml, typeof(SpanPerson), SpanPersonContext.Default)!).Name);

        // Decoded text: a declared encoding does not matter, as for strings.
        Assert.AreEqual("Ann", XmlSerializer.Deserialize<SpanPerson>(("<?xml version=\"1.0\" encoding=\"utf-16\"?>" + Person).AsSpan())!.Name);
        Assert.ThrowsExactly<XmlException>(() => XmlSerializer.Deserialize<SpanPerson>("<SpanPerson>".AsSpan()));
    }

    [TestMethod]
    public void ElementsAreCountedWithoutEnumerating()
    {
        using XmlDocument document = XmlDocument.Parse("<r a=\"1\" b=\"2\">t<x><deep><er/></deep></x><!--c--><y/>u<z/></r>");
        XmlElement root = document.RootElement;
        Assert.AreEqual(3, root.GetElementCount());
        Assert.AreEqual(6, root.GetChildCount());
        Assert.AreEqual(2, root.GetAttributeCount());
        Assert.AreEqual(1, root.GetElement("x").GetElementCount());
        Assert.AreEqual(0, root.GetElement("y").GetElementCount());
        Assert.AreEqual(0, root.GetElement("y").GetChildCount());
    }
}
