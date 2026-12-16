using System.Globalization;
using System.IO;
using XmlNext.Text.Xml;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Tests;

/// <summary>A hand-written System.Xml implementation, as found in existing code bases.</summary>
public class LegacyPoint : System.Xml.Serialization.IXmlSerializable
{
    public int X { get; set; }

    public int Y { get; set; }

    public string? Label { get; set; }

    public System.Xml.Schema.XmlSchema? GetSchema() => null;

    public void ReadXml(System.Xml.XmlReader reader)
    {
        X = int.Parse(reader.GetAttribute("x")!, CultureInfo.InvariantCulture);
        Y = int.Parse(reader.GetAttribute("y")!, CultureInfo.InvariantCulture);
        bool isEmpty = reader.IsEmptyElement;
        reader.ReadStartElement();
        if (!isEmpty)
        {
            reader.MoveToContent();
            if (reader.IsStartElement("Label"))
            {
                Label = reader.ReadElementContentAsString();
            }

            reader.ReadEndElement();
        }
    }

    public void WriteXml(System.Xml.XmlWriter writer)
    {
        writer.WriteAttributeString("x", X.ToString(CultureInfo.InvariantCulture));
        writer.WriteAttributeString("y", Y.ToString(CultureInfo.InvariantCulture));
        if (Label is not null)
        {
            writer.WriteElementString("Label", Label);
        }
    }
}

public class Shape
{
    public LegacyPoint? Origin { get; set; }

    public string Name { get; set; } = "";
}

/// <summary>Covers the <see cref="System.Xml.Serialization.IXmlSerializable"/> bridge.</summary>
[TestClass]
public class XmlSerializableBridgeTests
{
    [TestMethod]
    public void WriteXmlAndReadXmlAreUsedForMembers()
    {
        var shape = new Shape { Origin = new LegacyPoint { X = 1, Y = 2, Label = "o & p" }, Name = "s" };
        string xml = XmlSerializer.Serialize(shape);
        Assert.AreEqual("""<Shape><Origin x="1" y="2"><Label>o &amp; p</Label></Origin><Name>s</Name></Shape>""", xml);

        Shape back = XmlSerializer.Deserialize<Shape>(xml)!;
        Assert.AreEqual(1, back.Origin!.X);
        Assert.AreEqual(2, back.Origin.Y);
        Assert.AreEqual("o & p", back.Origin.Label);
        Assert.AreEqual("s", back.Name);
    }

    [TestMethod]
    public void WorksAsTheRootAndForEmptyElements()
    {
        string xml = XmlSerializer.Serialize(new LegacyPoint { X = 3, Y = 4 });
        Assert.AreEqual("""<LegacyPoint x="3" y="4" />""", xml);

        LegacyPoint back = XmlSerializer.Deserialize<LegacyPoint>(xml)!;
        Assert.AreEqual(3, back.X);
        Assert.IsNull(back.Label);
    }

    [TestMethod]
    public void ReadsWhatSystemXmlWrites()
    {
        var shape = new Shape { Origin = new LegacyPoint { X = 5, Y = 6, Label = "l" }, Name = "n" };
        var systemXml = new System.Xml.Serialization.XmlSerializer(typeof(Shape));
        using var text = new StringWriter(CultureInfo.InvariantCulture);
        systemXml.Serialize(text, shape);

        Shape back = XmlSerializer.Deserialize<Shape>(text.ToString())!;
        Assert.AreEqual(5, back.Origin!.X);
        Assert.AreEqual("l", back.Origin.Label);
        Assert.AreEqual("n", back.Name);

        // And System.Xml reads what XmlNext.Text.Xml writes.
        using var reader = new StringReader(XmlSerializer.Serialize(shape));
        var fromSystemXml = (Shape)systemXml.Deserialize(reader)!;
        Assert.AreEqual(6, fromSystemXml.Origin!.Y);
        Assert.AreEqual("l", fromSystemXml.Origin.Label);
    }
}
