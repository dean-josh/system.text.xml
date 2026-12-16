using System.Collections.Generic;
using System.IO;
using XmlNext.Text.Xml.Nodes;
using XmlNext.Text.Xml.Serialization;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Sxs = System.Xml.Serialization;

namespace XmlNext.Text.Xml.Tests;

public class UnmappedPerson
{
    [Sxs.XmlAttribute]
    public int Id { get; set; }

    public string? Name { get; set; }

    public List<string> Tags { get; set; } = new();
}

public class UnmappedCapture
{
    public string? Name { get; set; }

    [Serialization.XmlAnyElement]
    public List<XmlElementNode> Extra { get; set; } = new();

    [Serialization.XmlAnyAttribute]
    public List<KeyValuePair<string, string>>? ExtraAttributes { get; set; }
}

/// <summary>XmlSerializerOptions.OnUnmappedNode, compared with the Unknown* events of System.Xml's XmlSerializer.</summary>
[TestClass]
public class UnmappedNodeTests
{
    private const string Xml =
        "<UnmappedPerson Id=\"1\" extra=\"x\" xmlns:p=\"urn:p\" p:other=\"y\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\">\n" +
        "  <Name>Ann</Name>loose<p:Age>3</p:Age>\n" +
        "  <Tags><string>a</string><bogus x=\"1\"><deep/></bogus>more<string>b</string></Tags>\n" +
        "  <Name>again</Name>\n" +
        "</UnmappedPerson>";

    private static List<(XmlUnmappedNodeType Type, string Name)> Theirs()
    {
        var events = new List<(XmlUnmappedNodeType, string)>();
        var serializer = new Sxs.XmlSerializer(typeof(UnmappedPerson));
        serializer.UnknownElement += (_, e) => events.Add((XmlUnmappedNodeType.Element, e.Element.Name));
        serializer.UnknownAttribute += (_, e) => events.Add((XmlUnmappedNodeType.Attribute, e.Attr.Name));
        serializer.Deserialize(new StringReader(Xml));
        return events;
    }

    private static List<XmlUnmappedNode> Ours(Func<XmlSerializerOptions, UnmappedPerson?> read)
    {
        var events = new List<XmlUnmappedNode>();
        var options = new XmlSerializerOptions { OnUnmappedNode = events.Add };
        UnmappedPerson? person = read(options);
        Assert.IsNotNull(person);
        Assert.AreEqual("Ann", person.Name);
        CollectionAssert.AreEqual(new[] { "a", "b" }, person.Tags);
        return events;
    }

    private static List<(XmlUnmappedNodeType, string)> ElementsAndAttributes(List<XmlUnmappedNode> events)
    {
        var result = new List<(XmlUnmappedNodeType, string)>();
        foreach (XmlUnmappedNode node in events)
        {
            if (node.NodeType != XmlUnmappedNodeType.Text)
            {
                result.Add((node.NodeType, node.Name));
            }
        }

        return result;
    }

    [TestMethod]
    public void ReportsWhatSystemXmlReports()
    {
        List<(XmlUnmappedNodeType Type, string Name)> expected = Theirs();
        CollectionAssert.AreEqual(new[]
        {
            (XmlUnmappedNodeType.Attribute, "extra"), (XmlUnmappedNodeType.Attribute, "p:other"),
            (XmlUnmappedNodeType.Element, "p:Age"), (XmlUnmappedNodeType.Element, "bogus"), (XmlUnmappedNodeType.Element, "Name"),
        }, expected, "System.Xml's events");

        List<XmlUnmappedNode> events = Ours(options => XmlSerializer.Deserialize<UnmappedPerson>(Xml, options));
        CollectionAssert.AreEqual(expected, ElementsAndAttributes(events));

        XmlUnmappedNode other = events[1];
        Assert.AreEqual("other", other.LocalName);
        Assert.AreEqual("urn:p", other.NamespaceUri);
        Assert.AreEqual("y", other.Value);
        Assert.AreEqual(typeof(UnmappedPerson), other.DeclaringType);
        Assert.AreEqual(0L, other.LineNumber);

        XmlUnmappedNode age = events.Find(e => e.Name == "p:Age");
        Assert.IsNull(age.Value);
        Assert.AreEqual(1L, age.LineNumber);
        Assert.AreEqual(23L, age.CharPositionInLine);

        XmlUnmappedNode bogus = events.Find(e => e.Name == "bogus");
        Assert.AreEqual(typeof(List<string>), bogus.DeclaringType);

        // Text: in the object and in the collection.
        List<XmlUnmappedNode> texts = events.FindAll(e => e.NodeType == XmlUnmappedNodeType.Text);
        Assert.HasCount(2, texts);
        Assert.AreEqual("loose", texts[0].Value);
        Assert.AreEqual(typeof(UnmappedPerson), texts[0].DeclaringType);
        Assert.AreEqual("more", texts[1].Value);
        Assert.AreEqual(typeof(List<string>), texts[1].DeclaringType);
    }

    [TestMethod]
    public void StreamingReportsTheSameNodesOnce()
    {
        List<XmlUnmappedNode> inMemory = Ours(options => XmlSerializer.Deserialize<UnmappedPerson>(Xml, options));
        byte[] utf8 = Encoding.UTF8.GetBytes(Xml);
        foreach (int size in new[] { 1, 7, 64 })
        {
            List<XmlUnmappedNode> streamed = Ours(options =>
            {
                options.DefaultBufferSize = size;
                return XmlSerializer.Deserialize<UnmappedPerson>(new MemoryStream(utf8), options);
            });
            CollectionAssert.AreEqual(ElementsAndAttributes(inMemory), ElementsAndAttributes(streamed), $"buffer {size}");
            Assert.HasCount(inMemory.Count, streamed, $"buffer {size}");
        }
    }

    [TestMethod]
    public void CapturedAndReservedContentIsNotReported()
    {
        var events = new List<XmlUnmappedNode>();
        var options = new XmlSerializerOptions { OnUnmappedNode = events.Add };
        UnmappedCapture? value = XmlSerializer.Deserialize<UnmappedCapture>(
            "<UnmappedCapture a=\"1\" xml:lang=\"en\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\" xsi:noNamespaceSchemaLocation=\"x.xsd\"><Name>n</Name><Other/>  </UnmappedCapture>", options);
        Assert.IsNotNull(value);
        Assert.HasCount(1, value.Extra);
        Assert.IsEmpty(events);
    }

    [TestMethod]
    public void OptionsAndErrors()
    {
        Action<XmlUnmappedNode> handler = _ => throw new InvalidOperationException("stop");
        var options = new XmlSerializerOptions { OnUnmappedNode = handler };
        Assert.AreSame(handler, new XmlSerializerOptions(options).OnUnmappedNode);

        Exception error = Assert.Throws<Exception>(() => XmlSerializer.Deserialize<UnmappedPerson>(Xml, options));
        Assert.IsTrue(error is InvalidOperationException || error.InnerException is InvalidOperationException, error.ToString());

        // Disallow still throws, without reporting.
        var events = new List<XmlUnmappedNode>();
        var strict = new XmlSerializerOptions { OnUnmappedNode = events.Add, UnmappedMemberHandling = XmlUnmappedMemberHandling.Disallow };
        Assert.ThrowsExactly<XmlException>(() => XmlSerializer.Deserialize<UnmappedPerson>(Xml, strict));
        Assert.IsEmpty(events);

        _ = XmlSerializer.Deserialize<UnmappedPerson>("<UnmappedPerson/>", options);
        options.MakeReadOnly();
        Assert.ThrowsExactly<InvalidOperationException>(() => options.OnUnmappedNode = null);
    }
}
