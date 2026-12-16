using System.Buffers;
using System.Text;
using XmlNext.Text.Xml;
using XmlNext.Text.Xml.Nodes;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Tests;

[TestClass]
public class XmlDocumentTests
{
    private const string Sample = "<root xmlns:p='urn:p' a='1'><p:child>hi</p:child><child2/>tail<n>42</n></root>";

    [TestMethod]
    public void NavigatesElementsAndAttributes()
    {
        using XmlDocument doc = XmlDocument.Parse(Sample);
        XmlElement root = doc.RootElement;

        Assert.AreEqual("root", root.Name);
        Assert.AreEqual("1", root.GetAttribute("a"));
        Assert.IsNull(root.GetAttribute("missing"));
        Assert.AreEqual(2, root.GetAttributeCount());

        XmlElement child = root.GetElement("p:child");
        Assert.AreEqual("child", child.LocalName);
        Assert.AreEqual("p", child.Prefix);
        Assert.AreEqual("urn:p", child.NamespaceUri);
        Assert.AreEqual("hi", child.GetString());

        Assert.HasCount(3, root.EnumerateElements());
        Assert.HasCount(4, root.EnumerateChildren());
        Assert.AreEqual("hitail42", root.GetString());
        Assert.AreEqual(42, root["n"].GetInt32());
        Assert.IsFalse(root.TryGetElement("nope", out _));
    }

    [TestMethod]
    public void EnumeratesAttributesWithNamespaces()
    {
        using XmlDocument doc = XmlDocument.Parse("<a xmlns:x='urn:x' x:k='v' plain='p'/>");
        XmlAttribute[] attributes = [.. doc.RootElement.EnumerateAttributes()];
        Assert.HasCount(3, attributes);
        Assert.AreEqual("http://www.w3.org/2000/xmlns/", attributes[0].NamespaceUri);
        Assert.AreEqual("urn:x", attributes[1].NamespaceUri);
        Assert.AreEqual("k", attributes[1].LocalName);
        Assert.AreEqual("", attributes[2].NamespaceUri);
        Assert.IsTrue(attributes[2].ValueEquals("p"));
    }

    [TestMethod]
    public void WriteToProducesEquivalentXml()
    {
        using XmlDocument doc = XmlDocument.Parse(Sample);
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8XmlWriter(buffer))
        {
            doc.WriteTo(writer);
        }

        Assert.AreEqual("""<root xmlns:p="urn:p" a="1"><p:child>hi</p:child><child2 />tail<n>42</n></root>""", Encoding.UTF8.GetString(buffer.WrittenSpan));
    }

    [TestMethod]
    public void CloneOutlivesDocumentAndKeepsNamespaces()
    {
        XmlElement clone;
        using (XmlDocument doc = XmlDocument.Parse(Sample))
        {
            clone = doc.RootElement.GetElement("p:child").Clone();
        }

        Assert.AreEqual("urn:p", clone.NamespaceUri);
        Assert.AreEqual("hi", clone.GetString());
        Assert.AreEqual("""<p:child xmlns:p="urn:p">hi</p:child>""", clone.GetRawXml());
    }

    [TestMethod]
    public void ParseValueReadsOneElementFromReader()
    {
        var reader = new Utf8XmlReader(Encoding.UTF8.GetBytes("<r><item id='1'><v>x</v></item><item id='2'/></r>"));
        reader.Read(); // <r
        reader.Read(); // <item
        XmlElement first = XmlElement.ParseValue(ref reader);
        Assert.AreEqual(XmlTokenType.EndElement, reader.TokenType);
        Assert.AreEqual("1", first.GetAttribute("id"));
        Assert.AreEqual("x", first.GetElement("v").GetString());
        reader.Read();
        Assert.AreEqual("item", reader.GetName());
    }

    [TestMethod]
    public void ThrowsAfterDispose()
    {
        XmlDocument doc = XmlDocument.Parse("<a/>");
        XmlElement root = doc.RootElement;
        doc.Dispose();
        Assert.ThrowsExactly<ObjectDisposedException>(() => root.Name);
    }

    [TestMethod]
    public void ParsesFromStream()
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("<a><b>1</b></a>"));
        using XmlDocument doc = XmlDocument.Parse(stream);
        Assert.AreEqual(1, doc.RootElement.GetElement("b").GetInt32());
    }
}

[TestClass]
public class XmlNodeTests
{
    [TestMethod]
    public void ParsesModifiesAndWrites()
    {
        XmlElementNode root = XmlNode.Parse("<a x='1'><b>t</b></a>");
        Assert.AreEqual("t", root["b"]!.Text);

        root.SetAttribute("y", "2");
        root.AddElement("c", "v & w");
        root["b"]!.Text = "changed";

        Assert.AreEqual("""<a x="1" y="2"><b>changed</b><c>v &amp; w</c></a>""", root.ToXmlString());
    }

    [TestMethod]
    public void EnforcesSingleParent()
    {
        var a = new XmlElementNode("a");
        var b = new XmlElementNode("b");
        var child = new XmlElementNode("child");
        a.Add(child);
        Assert.AreSame(a, child.Parent);
        Assert.ThrowsExactly<InvalidOperationException>(() => b.Add(child));
        Assert.ThrowsExactly<InvalidOperationException>(() => child.Add(a));

        child.Remove();
        Assert.IsNull(child.Parent);
        b.Add(child);
        Assert.AreSame(b, child.Parent);
    }

    [TestMethod]
    public void DeepCloneCopiesTree()
    {
        XmlElementNode root = XmlNode.Parse("<a k='v'><b><c/></b>text</a>");
        var clone = (XmlElementNode)root.DeepClone();
        root.Element("b")!.Remove();
        Assert.AreEqual("""<a k="v"><b><c /></b>text</a>""", clone.ToXmlString());
    }

    [TestMethod]
    public void ResolvesNamespacesThroughAncestors()
    {
        XmlElementNode root = XmlNode.Parse("<r xmlns='urn:d' xmlns:p='urn:p'><p:x><y/></p:x></r>");
        XmlElementNode x = root.Element("p:x")!;
        Assert.AreEqual("urn:p", x.GetNamespaceUri());
        Assert.AreEqual("urn:d", x.Element("y")!.GetNamespaceUri());
    }

    [TestMethod]
    public void GetValueConvertsText()
    {
        Assert.AreEqual(42, new XmlElementNode("n", "42").GetValue<int>());
        Assert.AreEqual(5, new XmlTextNode("5").GetValue<int>());
    }
}
