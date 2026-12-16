using System.Runtime.Serialization;
using XmlNext.Text.Xml.Serialization;
using XmlNext.Text.Xml.Serialization.Metadata;
using System.Xml;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Tests;

// Differential tests against DataContractSerializer itself (WCF's default format): the expected output is whatever it
// writes. Each model is checked three ways: the same infoset; DataContractSerializer's document read by us and written
// again by DataContractSerializer is unchanged; ours read by DataContractSerializer and written again is unchanged.
// Both with reflection and with a source-generated context.

[DataContract]
public enum DcColor
{
    [EnumMember]
    Red,

    [EnumMember(Value = "verde")]
    Green,

    Blue, // not a member of the data contract
}

[DataContract(Name = "Address", Namespace = "urn:addr")]
public class DcAddress
{
    [DataMember]
    public string? Street { get; set; }

    [DataMember]
    public string? City { get; set; }
}

[DataContract]
public class DcPerson
{
    [DataMember]
    private int secret = 7;

    [DataMember]
    public string? Name { get; set; }

    [DataMember]
    public int Age;

    [DataMember(Name = "mail", Order = 1)]
    public string? Email { get; set; }

    [DataMember(Order = 1)]
    public string? Alias { get; set; }

    [DataMember(EmitDefaultValue = false)]
    public string? Nick { get; set; }

    [DataMember(EmitDefaultValue = false)]
    public int Zero { get; set; }

    public string? NotAMember { get; set; }

    [DataMember]
    public DateTime Born { get; set; }

    [DataMember]
    public DateTimeOffset Seen { get; set; }

    [DataMember]
    public char Initial { get; set; }

    [DataMember]
    public DcColor Color { get; set; }

    [DataMember]
    public List<string>? Tags { get; set; }

    [DataMember]
    public int[]? Scores { get; set; }

    [DataMember]
    public List<DcAddress>? Addresses { get; set; }

    [DataMember]
    public Dictionary<string, int>? Counts { get; set; }

    [DataMember]
    public decimal? Balance { get; set; }

    [DataMember]
    public double Ratio { get; set; }

    [DataMember]
    public bool Active { get; set; }

    [DataMember]
    public Guid Id { get; set; }

    [DataMember]
    public TimeSpan Duration { get; set; }

    [DataMember]
    public byte[]? Photo { get; set; }

    [DataMember]
    public DcAddress? Home { get; set; }

    [DataMember]
    public DcAddress? Work { get; set; } // null: xsi:nil

    public int Secret => secret;

    public void SetSecret(int value) => secret = value;
}

[DataContract]
public class DcBase
{
    [DataMember]
    public string? Zeta { get; set; }

    [DataMember]
    public string? BaseName { get; set; }
}

[DataContract(Namespace = "urn:derived")]
public class DcDerived : DcBase
{
    [DataMember]
    public int Extra { get; set; }

    [DataMember]
    public string? Aaa { get; set; }
}

[DataContract]
public class DcRequired
{
    [DataMember(IsRequired = true)]
    public string? Must { get; set; }
}

public class DcOuter
{
    [DataContract]
    public class Inner
    {
        [DataMember]
        public int X { get; set; }
    }
}

/// <summary>No attributes: DataContractSerializer's POCO rules (with <see cref="XmlSerializerOptions.DataContractRules"/>).</summary>
public class PocoOrder
{
    public string? Field;

    public readonly int ReadOnlyField = 1; // not a member

    public string? Customer { get; set; }

    public List<int>? Quantities { get; set; }

    public DcAddress? Ship { get; set; }

    [IgnoreDataMember]
    public int Ignored { get; set; }

    public int Computed => 3; // get-only: not a member
}

[DataContract]
[KnownType(typeof(DcCircle))]
[KnownType(typeof(DcSquare))]
public class DcShape
{
    [DataMember]
    public string? Name { get; set; }
}

[DataContract(Namespace = "urn:shapes")]
public class DcCircle : DcShape
{
    [DataMember]
    public double Radius { get; set; }
}

[DataContract]
public class DcSquare : DcShape
{
    [DataMember]
    public double Side { get; set; }
}

[DataContract]
public class DcDrawing
{
    [DataMember]
    public DcShape? Main { get; set; }

    [DataMember]
    public List<DcShape>? Shapes { get; set; }
}

[DataContract(IsReference = true)]
public class DcNode
{
    [DataMember]
    public string? Name { get; set; }

    [DataMember]
    public DcNode? Next { get; set; }
}

[DataContract]
public class DcGraph
{
    [DataMember]
    public DcNode? First { get; set; }

    [DataMember]
    public List<DcNode>? All { get; set; }

    [DataMember]
    public DcAddress? Plain { get; set; } // not IsReference: written in full each time

    [DataMember]
    public DcAddress? PlainAgain { get; set; }
}

[XmlSerializable(typeof(DcDrawing))]
[XmlSerializable(typeof(DcShape))]
[XmlSerializable(typeof(DcGraph))]
[XmlSerializable(typeof(DcPerson))]
[XmlSerializable(typeof(DcDerived))]
[XmlSerializable(typeof(DcRequired))]
[XmlSerializable(typeof(DcOuter.Inner))]
internal partial class DataContractTestContext : XmlSerializerContext
{
}

[XmlSerializable(typeof(PocoOrder))]
[XmlSerializable(typeof(List<string>))]
[XmlSerializable(typeof(int[]))]
[XmlSerializable(typeof(List<DcAddress>))]
[XmlSerializable(typeof(int))]
[XmlSerializable(typeof(string))]
internal partial class DataContractPocoContext : XmlSerializerContext
{
}

[TestClass]
public class DataContractCompatibilityTests
{
    private static readonly XmlSerializerOptions s_dataContractRules = new() { DataContractRules = true };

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

    private static XmlTypeInfo<T> Generated<T>(XmlSerializerContext context) => (XmlTypeInfo<T>)context.GetTypeInfo(typeof(T))!;

    private static void AssertCompatible<T>(T value, XmlSerializerOptions options, XmlTypeInfo<T> generated)
    {
        string expected = DcsWrite(value);
        var paths = new (string Name, Func<T, string> Write, Func<string, T?> Read)[]
        {
            ("reflection", v => XmlSerializer.Serialize(v, options), xml => XmlSerializer.Deserialize<T>(xml, options)),
            ("generated", v => XmlSerializer.Serialize(v, generated), xml => XmlSerializer.Deserialize(xml, generated)),
        };

        foreach ((string name, Func<T, string> write, Func<string, T?> read) in paths)
        {
            string ours = write(value);
            Assert.AreEqual(Normalize(expected), Normalize(ours), $"{name}: the document differs from DataContractSerializer's.\nDataContractSerializer: {expected}\nXmlNext.Text.Xml: {ours}");
            Assert.AreEqual(expected, DcsWrite(read(expected)!), $"{name}: DataContractSerializer's document read by XmlNext.Text.Xml lost or changed data.");
            Assert.AreEqual(expected, DcsWrite(DcsRead<T>(ours)), $"{name}: XmlNext.Text.Xml's document read by DataContractSerializer lost or changed data.");
        }
    }

    /// <summary>The infoset as text: namespace declarations and prefixes do not matter (xsi:type values are resolved).</summary>
    private static string Normalize(string xml)
    {
        XDocument document = XDocument.Parse(xml);
        XNamespace xsi = "http://www.w3.org/2001/XMLSchema-instance";
        List<XElement> elements = document.Descendants().ToList();
        foreach (XElement element in elements)
        {
            if (element.Attribute(xsi + "type") is { } type)
            {
                string value = type.Value;
                int colon = value.IndexOf(':');
                XNamespace ns = colon < 0 ? element.GetDefaultNamespace() : element.GetNamespaceOfPrefix(value.Substring(0, colon)) ?? XNamespace.None;
                type.Value = "{" + ns.NamespaceName + "}" + value.Substring(colon + 1);
            }
        }

        foreach (XElement element in elements)
        {
            element.Attributes().Where(a => a.IsNamespaceDeclaration).Remove();
        }

        return document.Root!.ToString(SaveOptions.DisableFormatting);
    }

    private static DcPerson CreatePerson()
    {
        var person = new DcPerson
        {
            Name = "Ann & <Co>",
            Age = 42,
            Email = "ann@example.com",
            Alias = "A",
            Born = new DateTime(2026, 10, 12, 8, 30, 15, 500),
            Seen = new DateTimeOffset(2026, 10, 12, 8, 0, 0, TimeSpan.FromHours(2)),
            Initial = 'A',
            Color = DcColor.Green,
            Tags = ["a", "b"],
            Scores = [1, 2],
            Addresses = [new DcAddress { Street = "Main", City = "X" }],
            Counts = new Dictionary<string, int> { ["one"] = 1, ["two"] = 2 },
            Balance = 12.5m,
            Ratio = 0.1,
            Active = true,
            Id = new Guid("6f9619ff-8b86-d011-b42d-00c04fc964ff"),
            Duration = TimeSpan.FromMinutes(90),
            Photo = [1, 2, 3],
            Home = new DcAddress { Street = "Home", City = null },
        };
        person.SetSecret(9);
        return person;
    }

    // ------------------------------------------------------------------ [DataContract] types (always DataContractSerializer's rules)

    [TestMethod]
    public void DataContractsAreWrittenAsDataContractSerializerWritesThem()
    {
        AssertCompatible(CreatePerson(), XmlSerializerOptions.Default, Generated<DcPerson>(DataContractTestContext.Default));
        AssertCompatible(new DcPerson(), XmlSerializerOptions.Default, Generated<DcPerson>(DataContractTestContext.Default));
    }

    [TestMethod]
    public void BaseClassMembersComeFirstInTheirOwnNamespace()
    {
        AssertCompatible(new DcDerived { Zeta = "z", BaseName = "b", Extra = 1, Aaa = "a" }, XmlSerializerOptions.Default, Generated<DcDerived>(DataContractTestContext.Default));
    }

    [TestMethod]
    public void NestedTypesAreNamedAfterTheirOuterType()
    {
        AssertCompatible(new DcOuter.Inner { X = 1 }, XmlSerializerOptions.Default, Generated<DcOuter.Inner>(DataContractTestContext.Default));
    }

    [TestMethod]
    public void RequiredMembersMustBePresent()
    {
        AssertCompatible(new DcRequired { Must = "m" }, XmlSerializerOptions.Default, Generated<DcRequired>(DataContractTestContext.Default));
        const string missing = "<DcRequired xmlns=\"http://schemas.datacontract.org/2004/07/XmlNext.Text.Xml.Tests\" />";
        Assert.Throws<Exception>(() => DcsRead<DcRequired>(missing)); // as DataContractSerializer
        Assert.Throws<Exception>(() => XmlSerializer.Deserialize<DcRequired>(missing));
    }

    [TestMethod]
    public void OnlyDataMembersAreSerialized()
    {
        string xml = XmlSerializer.Serialize(CreatePerson());
        Assert.DoesNotContain("NotAMember", xml);
        Assert.Contains("secret>9<", xml);
        Assert.AreEqual(9, XmlSerializer.Deserialize<DcPerson>(xml)!.Secret);
    }

    // ------------------------------------------------------------------ [KnownType] and IsReference

    [TestMethod]
    public void KnownTypesAreWrittenWithXsiType()
    {
        var drawing = new DcDrawing
        {
            Main = new DcCircle { Name = "c", Radius = 1.5 },
            Shapes = [new DcSquare { Name = "s", Side = 2 }, new DcShape { Name = "plain" }, new DcCircle { Radius = 3 }],
        };
        AssertCompatible(drawing, XmlSerializerOptions.Default, Generated<DcDrawing>(DataContractTestContext.Default));
        AssertCompatible<DcShape>(new DcSquare { Name = "root", Side = 4 }, XmlSerializerOptions.Default, Generated<DcShape>(DataContractTestContext.Default));
    }

    [TestMethod]
    public void IsReferenceTypesAreWrittenOnceWithIds()
    {
        var a = new DcNode { Name = "a" };
        var b = new DcNode { Name = "b", Next = a };
        a.Next = b; // a cycle
        var address = new DcAddress { Street = "s" };
        var graph = new DcGraph { First = a, All = [a, b], Plain = address, PlainAgain = address };
        AssertCompatible(graph, XmlSerializerOptions.Default, Generated<DcGraph>(DataContractTestContext.Default));

        DcGraph back = XmlSerializer.Deserialize<DcGraph>(XmlSerializer.Serialize(graph))!;
        Assert.AreSame(back.First, back.All![0]);
        Assert.AreSame(back.First, back.All[1].Next);
        Assert.AreSame(back.All[1], back.First!.Next);
        Assert.AreNotSame(back.Plain, back.PlainAgain);
    }

    // ------------------------------------------------------------------ DataContractRules: every type (POCO rules)

    [TestMethod]
    public void DataContractRulesApplyToPlainTypes()
    {
        var order = new PocoOrder { Field = "f", Customer = "c", Quantities = [1, 2], Ship = new DcAddress { Street = "s" }, Ignored = 5 };
        AssertCompatible(order, s_dataContractRules, Generated<PocoOrder>(new DataContractPocoContext(new XmlSerializerOptions { DataContractRules = true })));
    }

    [TestMethod]
    public void DataContractRulesNameRootsAsDataContractSerializer()
    {
        var context = new DataContractPocoContext(new XmlSerializerOptions { DataContractRules = true });
        AssertCompatible(new List<string> { "a", "b" }, s_dataContractRules, Generated<List<string>>(context));
        AssertCompatible(new[] { 1, 2 }, s_dataContractRules, Generated<int[]>(context));
        AssertCompatible(new List<DcAddress> { new() { Street = "s" } }, s_dataContractRules, Generated<List<DcAddress>>(context));
        AssertCompatible(5, s_dataContractRules, Generated<int>(context));
        AssertCompatible("text", s_dataContractRules, Generated<string>(context));
    }
}
