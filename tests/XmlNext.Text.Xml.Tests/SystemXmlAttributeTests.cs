using System.IO;
using System.Linq;
using XmlNext.Text.Xml.Serialization;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SX = System.Xml.Serialization;

namespace XmlNext.Text.Xml.Tests;

// A model written the way dotnet-svcutil / xsd.exe write them: System.Xml.Serialization attributes only, backing fields,
// XSpecified flags for optional value types, a ShouldSerialize method, xs:any and xs:anyAttribute as System.Xml DOM types.

[SX.XmlType(Namespace = "urn:orders")]
[SX.XmlRoot("Order", Namespace = "urn:orders", IsNullable = false)]
public partial class SvcOrder
{
    private int idField;
    private decimal totalField;
    private bool totalFieldSpecified;
    private SvcStatus statusField;
    private bool statusFieldSpecified;

    [SX.XmlElement(Order = 0)]
    public int Id { get => idField; set => idField = value; }

    [SX.XmlElement(Order = 1)]
    public string? Customer { get; set; }

    [SX.XmlElement(DataType = "date", Order = 2)]
    public DateTime Date { get; set; }

    [SX.XmlElement(Order = 3)]
    public decimal Total { get => totalField; set => totalField = value; }

    [SX.XmlIgnore]
    public bool TotalSpecified { get => totalFieldSpecified; set => totalFieldSpecified = value; }

    [SX.XmlElement("Line", Order = 4)]
    public SvcLine[]? Lines { get; set; }

    [SX.XmlArray(Order = 5)]
    [SX.XmlArrayItem("Tag", IsNullable = false)]
    public string[]? Tags { get; set; }

    [SX.XmlElement(Order = 6)]
    public SvcStatus Status { get => statusField; set => statusField = value; }

    [SX.XmlIgnore]
    public bool StatusSpecified { get => statusFieldSpecified; set => statusFieldSpecified = value; }

    [SX.XmlElement(Order = 7)]
    public int Priority { get; set; }

    public bool ShouldSerializePriority() => Priority > 0;

    [SX.XmlAnyElement(Order = 8)]
    public System.Xml.XmlElement[]? Any { get; set; }

    [SX.XmlAttribute]
    public string? Version { get; set; }

    [SX.XmlAnyAttribute]
    public System.Xml.XmlAttribute[]? AnyAttr { get; set; }
}

[SX.XmlType(Namespace = "urn:orders")]
public enum SvcStatus
{
    [SX.XmlEnum("open")]
    Open,

    [SX.XmlEnum("closed")]
    Closed,
}

[SX.XmlType(Namespace = "urn:orders")]
[SX.XmlInclude(typeof(SvcSpecialLine))]
public partial class SvcLine
{
    [SX.XmlElement(Order = 0)]
    public string? Sku { get; set; }

    [SX.XmlElement(Order = 1)]
    public int Quantity { get; set; }
}

[SX.XmlType(Namespace = "urn:orders")]
public partial class SvcSpecialLine : SvcLine
{
    [SX.XmlElement(Order = 0)]
    public string? Note { get; set; }
}

[XmlSerializable(typeof(SvcOrder))]
internal partial class SvcModelContext : XmlSerializerContext
{
}

[TestClass]
public class SystemXmlAttributeTests
{
    private static SvcOrder CreateOrder()
    {
        var document = new System.Xml.XmlDocument();
        System.Xml.XmlElement extension = document.CreateElement("x", "Extension", "urn:ext");
        extension.InnerText = "more";
        System.Xml.XmlAttribute extra = document.CreateAttribute("x", "trace", "urn:ext");
        extra.Value = "t1";

        return new SvcOrder
        {
            Id = 7,
            Customer = "Ann",
            Date = new DateTime(2026, 10, 11),
            Total = 12.50m,
            TotalSpecified = true,
            Lines = [new SvcLine { Sku = "A", Quantity = 2 }, new SvcSpecialLine { Sku = "B", Quantity = 1, Note = "gift" }],
            Tags = ["new", "web"],
            Status = SvcStatus.Closed,
            StatusSpecified = true,
            Priority = 0, // ShouldSerializePriority() is false: not written
            Any = [extension],
            Version = "2",
            AnyAttr = [extra],
        };
    }

    private static string SystemXmlSerialize(SvcOrder order)
    {
        var writer = new StringWriter();
        new SX.XmlSerializer(typeof(SvcOrder)).Serialize(writer, order);
        return writer.ToString();
    }

    private static SvcOrder SystemXmlDeserialize(string xml) => (SvcOrder)new SX.XmlSerializer(typeof(SvcOrder)).Deserialize(new StringReader(xml))!;

    private static void AssertSame(SvcOrder expected, SvcOrder actual)
    {
        Assert.AreEqual(expected.Id, actual.Id);
        Assert.AreEqual(expected.Customer, actual.Customer);
        Assert.AreEqual(expected.Date, actual.Date);
        Assert.AreEqual(expected.Total, actual.Total);
        Assert.AreEqual(expected.TotalSpecified, actual.TotalSpecified);
        Assert.HasCount(expected.Lines!.Length, actual.Lines!);
        Assert.AreEqual("A", actual.Lines![0].Sku);
        Assert.AreEqual(2, actual.Lines[0].Quantity);
        Assert.IsInstanceOfType<SvcSpecialLine>(actual.Lines[1]);
        Assert.AreEqual("gift", ((SvcSpecialLine)actual.Lines[1]).Note);
        CollectionAssert.AreEqual(expected.Tags, actual.Tags);
        Assert.AreEqual(expected.Status, actual.Status);
        Assert.AreEqual(expected.StatusSpecified, actual.StatusSpecified);
        Assert.AreEqual(expected.Priority, actual.Priority);
        Assert.AreEqual(expected.Version, actual.Version);
        Assert.HasCount(1, actual.Any!);
        Assert.AreEqual("Extension", actual.Any![0].LocalName);
        Assert.AreEqual("urn:ext", actual.Any[0].NamespaceURI);
        Assert.AreEqual("more", actual.Any[0].InnerText);
        System.Xml.XmlAttribute attribute = actual.AnyAttr!.Single();
        Assert.AreEqual("trace", attribute.LocalName);
        Assert.AreEqual("urn:ext", attribute.NamespaceURI);
        Assert.AreEqual("t1", attribute.Value);
    }

    [TestMethod]
    public void UnchangedSvcutilModelsRoundTripWithSystemXml()
    {
        SvcOrder order = CreateOrder();

        foreach (string ours in new[] { XmlSerializer.Serialize(order), XmlSerializer.Serialize(order, SvcModelContext.Default.SvcOrder) })
        {
            Assert.StartsWith("<Order ", ours);
            Assert.Contains("<Status>closed</Status>", ours);
            Assert.Contains("<Date>2026-10-11</Date>", ours);
            Assert.DoesNotContain("Priority", ours);    // ShouldSerializePriority() is false
            Assert.DoesNotContain("Specified", ours);   // the flags are not members
            AssertSame(order, SystemXmlDeserialize(ours)); // System.Xml reads what we write
        }

        string systemXml = SystemXmlSerialize(order);
        AssertSame(order, XmlSerializer.Deserialize<SvcOrder>(systemXml)!); // and we read what it writes
        AssertSame(order, XmlSerializer.Deserialize(systemXml, SvcModelContext.Default.SvcOrder)!);
    }

    [TestMethod]
    public void SpecifiedFlagsDecideWhatIsWrittenAndAreSetWhenRead()
    {
        var order = new SvcOrder { Id = 1, Total = 5m, TotalSpecified = false, Status = SvcStatus.Closed, StatusSpecified = false, Priority = 3 };

        foreach (string xml in new[] { XmlSerializer.Serialize(order), XmlSerializer.Serialize(order, SvcModelContext.Default.SvcOrder) })
        {
            Assert.DoesNotContain("<Total>", xml);
            Assert.DoesNotContain("<Status>", xml);
            Assert.Contains("<Priority>3</Priority>", xml);

            SvcOrder fromSystemXml = SystemXmlDeserialize(xml);
            Assert.IsFalse(fromSystemXml.TotalSpecified);
            Assert.AreEqual(3, fromSystemXml.Priority);
        }

        const string Xml = """<Order xmlns="urn:orders"><Id>1</Id><Total>5</Total></Order>""";
        foreach (SvcOrder read in new[] { XmlSerializer.Deserialize<SvcOrder>(Xml)!, XmlSerializer.Deserialize(Xml, SvcModelContext.Default.SvcOrder)! })
        {
            Assert.IsTrue(read.TotalSpecified);   // read, so specified
            Assert.IsFalse(read.StatusSpecified); // absent
            Assert.AreEqual(5m, read.Total);
        }
    }

    [TestMethod]
    public void OwnAttributesWinOverSystemXmlOnes()
    {
        Assert.AreEqual("<Mixed><own>1</own></Mixed>", XmlSerializer.Serialize(new Mixed { Value = 1 }));
    }

    public class Mixed
    {
        [XmlElement("own")]
        [SX.XmlElement("theirs")]
        public int Value { get; set; }
    }
}
