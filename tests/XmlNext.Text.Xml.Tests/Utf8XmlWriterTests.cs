using System.Buffers;
using System.IO;
using System.Text;
using XmlNext.Text.Xml;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Tests;

[TestClass]
public class Utf8XmlWriterTests
{
    private static string Write(Action<Utf8XmlWriter> write, XmlWriterOptions options = default)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8XmlWriter(buffer, options))
        {
            write(writer);
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    [TestMethod]
    public void WritesElementsAttributesAndText()
    {
        string xml = Write(w =>
        {
            w.WriteStartElement("root");
            w.WriteAttributeString("id", "1");
            w.WriteStartElement("child");
            w.WriteStringValue("a<b & c>d");
            w.WriteEndElement();
            w.WriteStartElement("empty");
            w.WriteEndElement();
            w.WriteEndElement();
        });

        Assert.AreEqual("""<root id="1"><child>a&lt;b &amp; c&gt;d</child><empty /></root>""", xml);
    }

    [TestMethod]
    public void EscapesAttributeValues()
    {
        string xml = Write(w =>
        {
            w.WriteStartElement("a");
            w.WriteAttributeString("v", "\"q\" <&>\t\n\r");
            w.WriteEndElement();
        });

        Assert.AreEqual("""<a v="&quot;q&quot; &lt;&amp;&gt;&#x9;&#xA;&#xD;" />""", xml);
    }

    [TestMethod]
    public void WritesIndentedOutput()
    {
        var options = new XmlWriterOptions { Indented = true, NewLine = "\n" };
        string xml = Write(w =>
        {
            w.WriteXmlDeclaration();
            w.WriteStartElement("root");
            w.WriteAttributeString("id", "1");
            w.WriteElementString("child", "text");
            w.WriteStartElement("mixed");
            w.WriteStringValue("a");
            w.WriteStartElement("b");
            w.WriteEndElement();
            w.WriteEndElement();
            w.WriteStartElement("empty");
            w.WriteEndElement();
            w.WriteComment(" done ");
            w.WriteEndElement();
        }, options);

        Assert.AreEqual("<?xml version=\"1.0\" encoding=\"utf-8\"?>\n" +
            "<root id=\"1\">\n" +
            "  <child>text</child>\n" +
            "  <mixed>a<b /></mixed>\n" +
            "  <empty />\n" +
            "  <!-- done -->\n" +
            "</root>", xml);
    }

    [TestMethod]
    public void WritesTypedValues()
    {
        string xml = Write(w =>
        {
            w.WriteStartElement("v");
            w.WriteAttribute("i", 42);
            w.WriteAttribute("b", true);
            w.WriteAttribute("d", double.NegativeInfinity);
            w.WriteNumberValue(1.5m);
            w.WriteEndElement();
        });

        Assert.AreEqual("""<v i="42" b="true" d="-INF">1.5</v>""", xml);
    }

    [TestMethod]
    public void WritesNamespaces()
    {
        string xml = Write(w =>
        {
            w.WriteStartElement("p", "root", "urn:p");
            w.WriteStartElement("p", "child", "urn:p"); // already in scope: no redeclaration
            w.WriteEndElement();
            w.WriteEndElement();
        });

        Assert.AreEqual("""<p:root xmlns:p="urn:p"><p:child /></p:root>""", xml);
    }

    [TestMethod]
    public void WritesCDataSplittingTerminator()
    {
        string xml = Write(w =>
        {
            w.WriteStartElement("a");
            w.WriteCData("x]]>y");
            w.WriteEndElement();
        });

        Assert.AreEqual("<a><![CDATA[x]]]]><![CDATA[>y]]></a>", xml);
    }

    [TestMethod]
    public void ValidatesStructure()
    {
        Assert.ThrowsExactly<InvalidOperationException>(() => Write(w => w.WriteStringValue("text")));
        Assert.ThrowsExactly<InvalidOperationException>(() => Write(w => w.WriteEndElement()));
        Assert.ThrowsExactly<InvalidOperationException>(() => Write(w =>
        {
            w.WriteStartElement("a");
            w.WriteEndElement();
            w.WriteStartElement("b");
        }));
        Assert.ThrowsExactly<InvalidOperationException>(() => Write(w =>
        {
            w.WriteStartElement("a");
            w.WriteStringValue("x");
            w.WriteAttributeString("late", "1");
        }));
        Assert.ThrowsExactly<ArgumentException>(() => Write(w => w.WriteStartElement("1bad")));
        Assert.ThrowsExactly<ArgumentException>(() => Write(w =>
        {
            w.WriteStartElement("a");
            w.WriteStringValue("\u0001");
        }));
    }

    [TestMethod]
    public void WritesToStreamOnFlush()
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8XmlWriter(stream))
        {
            writer.WriteStartElement("a");
            writer.WriteEndElement();
            Assert.AreEqual(0, stream.Length);
            Assert.IsGreaterThan(0, writer.BytesPending);
        }

        Assert.AreEqual("<a />", Encoding.UTF8.GetString(stream.ToArray()));
    }

    [TestMethod]
    public void BuffersBufferWriterOutputUntilFlush()
    {
        // As Utf8JsonWriter: written bytes are pending until Flush (or a full buffer, or Dispose).
        var buffer = new ArrayBufferWriter<byte>();
        using var writer = new Utf8XmlWriter(buffer);
        writer.WriteStartElement("a");
        writer.WriteStringValue("x");
        writer.WriteEndElement();
        Assert.AreEqual(0, buffer.WrittenCount);
        Assert.AreEqual(8, writer.BytesPending);
        Assert.AreEqual(0L, writer.BytesCommitted);

        writer.Flush();
        Assert.AreEqual("<a>x</a>", Encoding.UTF8.GetString(buffer.WrittenSpan));
        Assert.AreEqual(0, writer.BytesPending);
        Assert.AreEqual(8L, writer.BytesCommitted);
    }

    [TestMethod]
    public void CommitsFullBuffersWhileWriting()
    {
        // More than one 4 KB buffer: full buffers are committed as writing goes on, and the output is unchanged.
        var expected = new StringBuilder("<r>");
        string xml = Write(w =>
        {
            w.WriteStartElement("r");
            for (int i = 0; i < 2000; i++)
            {
                w.WriteStartElement("i");
                w.WriteAttribute("n", (long)i);
                w.WriteStringValue("v" + i);
                w.WriteEndElement();
                expected.Append("<i n=\"").Append(i).Append("\">v").Append(i).Append("</i>");
            }

            w.WriteStartElement("big");
            w.WriteStringValue(new string('x', 10_000));
            w.WriteEndElement();
            w.WriteEndElement();
        });

        expected.Append("<big>").Append('x', 10_000).Append("</big></r>");
        Assert.AreEqual(expected.ToString(), xml);
    }

    [TestMethod]
    public void RoundTripsThroughReader()
    {
        string xml = Write(w =>
        {
            w.WriteStartElement("r");
            w.WriteAttributeString("a", """x"y""");
            w.WriteStringValue("1 < 2\r\n");
            w.WriteEndElement();
        });

        var reader = new Utf8XmlReader(Encoding.UTF8.GetBytes(xml));
        reader.Read();
        reader.Read();
        Assert.AreEqual("""x"y""", reader.GetString());
        reader.Read();
        Assert.AreEqual("1 < 2\r\n", reader.GetString());
    }
}
