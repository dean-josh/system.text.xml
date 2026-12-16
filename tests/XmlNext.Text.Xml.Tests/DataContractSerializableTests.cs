using System.Runtime.Serialization;
using XmlNext.Text.Xml.Serialization;
using System.Xml;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Tests;

// [Serializable] types and IExtensibleDataObject under DataContractSerializer's rules, compared with
// DataContractSerializer itself. Reflection only: a source-generated context cannot reach non-public fields.

[Serializable]
public class SerPoint
{
    private int x;

    public int Y;

    [NonSerialized]
    public int Cache;

    public string? Label { get; set; }

    public int X => x;

    public void SetX(int value) => x = value;
}

[DataContract(Name = "Versioned", Namespace = "urn:ver")]
public class VersionedV1 : IExtensibleDataObject
{
    [DataMember]
    public string? Name { get; set; }

    public ExtensionDataObject? ExtensionData { get; set; }
}

[DataContract(Name = "Versioned", Namespace = "urn:ver")]
public class VersionedV2
{
    [DataMember]
    public string? Name { get; set; }

    [DataMember]
    public int Zcount { get; set; }

    [DataMember]
    public VersionedPart? Zpart { get; set; }
}

[DataContract(Namespace = "urn:ver")]
public class VersionedPart
{
    [DataMember]
    public string? Text { get; set; }
}

[TestClass]
public class DataContractSerializableTests
{
    private static readonly XmlSerializerOptions s_rules = new() { DataContractRules = true };

    private static string DcsWrite<T>(T value)
    {
        var text = new StringWriter();
        using (XmlWriter writer = XmlWriter.Create(text, new XmlWriterSettings { OmitXmlDeclaration = true }))
        {
            new DataContractSerializer(typeof(T)).WriteObject(writer, value);
        }

        return text.ToString();
    }

    private static T DcsRead<T>(string xml)
    {
        using XmlReader reader = XmlReader.Create(new StringReader(xml));
        return (T)new DataContractSerializer(typeof(T)).ReadObject(reader)!;
    }

    private static string Normalize(string xml)
    {
        XDocument document = XDocument.Parse(xml);
        foreach (XElement element in document.Descendants().ToList())
        {
            element.Attributes().Where(a => a.IsNamespaceDeclaration).Remove();
        }

        return document.Root!.ToString(SaveOptions.DisableFormatting);
    }

    [TestMethod]
    public void SerializableTypesWriteTheirFieldsAsDataContractSerializerDoes()
    {
        var point = new SerPoint { Y = 2, Cache = 99, Label = "p" };
        point.SetX(1);

        string expected = DcsWrite(point);
        string ours = XmlSerializer.Serialize(point, s_rules);
        Assert.AreEqual(Normalize(expected), Normalize(ours), $"DataContractSerializer: {expected}\nXmlNext.Text.Xml: {ours}");
        Assert.Contains("_x003C_Label_x003E_k__BackingField", ours);
        Assert.DoesNotContain("Cache", ours);

        SerPoint back = XmlSerializer.Deserialize<SerPoint>(expected, s_rules)!;
        Assert.AreEqual(1, back.X);
        Assert.AreEqual(2, back.Y);
        Assert.AreEqual(0, back.Cache);
        Assert.AreEqual("p", back.Label);

        SerPoint dcs = DcsRead<SerPoint>(ours);
        Assert.AreEqual(1, dcs.X);
        Assert.AreEqual("p", dcs.Label);
    }

    [TestMethod]
    public void SerializableTypesKeepTheirPropertiesWithoutDataContractRules()
    {
        var point = new SerPoint { Y = 2, Label = "p" };
        string xml = XmlSerializer.Serialize(point);
        Assert.Contains("<Label>p</Label>", xml);
        Assert.DoesNotContain("BackingField", xml);
    }

    [TestMethod]
    public void ExtensibleDataObjectsKeepUnknownMembers()
    {
        string newer = DcsWrite(new VersionedV2 { Name = "n", Zcount = 3, Zpart = new VersionedPart { Text = "t" } });

        VersionedV1 old = XmlSerializer.Deserialize<VersionedV1>(newer)!;
        Assert.AreEqual("n", old.Name);

        old.Name = "renamed";
        string written = XmlSerializer.Serialize(old);
        VersionedV2 back = DcsRead<VersionedV2>(written);
        Assert.AreEqual("renamed", back.Name);
        Assert.AreEqual(3, back.Zcount);
        Assert.AreEqual("t", back.Zpart!.Text);

        // Without unknown members nothing extra is written.
        string plain = XmlSerializer.Serialize(new VersionedV1 { Name = "a" });
        Assert.AreEqual(Normalize(DcsWrite(new VersionedV1 { Name = "a" })), Normalize(plain));
    }
}
