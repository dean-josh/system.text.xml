using System.ComponentModel;
using XmlNext.Text.Xml;
using XmlNext.Text.Xml.Nodes;
using XmlNext.Text.Xml.Serialization;
using XmlNext.Text.Xml.Serialization.Metadata;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Tests;

public class Person
{
    public string Name { get; set; } = "";
    public int Age { get; set; }
}

public class Order
{
    [XmlAttribute]
    public int Id { get; set; }

    public string? Customer { get; set; }

    public List<Line> Lines { get; set; } = [];

    [XmlElement]
    public List<string> Tags { get; set; } = [];
}

public class Line
{
    [XmlAttribute("sku")]
    public string Sku { get; set; } = "";

    [XmlText]
    public int Quantity { get; set; }
}

[XmlRoot("invoice", Namespace = "urn:invoices")]
public class Invoice
{
    [XmlArrayItem("amount")]
    public decimal[] Amounts { get; set; } = [];
}

[Flags]
public enum Permissions
{
    None = 0,
    Read = 1,
    Write = 2,
    [XmlEnum("exec")]
    Execute = 4,
}

public class EnumHolder
{
    public Permissions Permissions { get; set; }
    public DayOfWeek Day { get; set; }
}

public record Point(int X, int Y);

public struct Size
{
    public int Width { get; set; }
    public int Height { get; set; }
}

[XmlInclude(typeof(Dog))]
[XmlInclude(typeof(Cat))]
public class Animal
{
    public string Name { get; set; } = "";
}

public class Dog : Animal
{
    public bool Barks { get; set; }
}

public class Cat : Animal
{
    public int Lives { get; set; }
}

public class Puppy : Dog
{
}

public class Zoo
{
    public List<Animal> Animals { get; set; } = [];
}

public class NullableHolder
{
    public int? A { get; set; }
    public DateTime? When { get; set; }
}

public class Bag
{
    public List<int> Items { get; } = [];
}

public class Envelope
{
    public object? Payload { get; set; }
}

public class RequiredHolder
{
    [XmlRequired]
    public string? A { get; set; }
}

public class Shouty
{
    [XmlConverter(typeof(UpperCaseConverter))]
    public string Word { get; set; } = "";
}

public sealed class UpperCaseConverter : XmlConverter<string>
{
    public override string? Read(ref Utf8XmlReader reader, Type typeToConvert, XmlSerializerOptions options) =>
        reader.ReadContentAsString().ToLowerInvariant();

    public override void Write(Utf8XmlWriter writer, string value, XmlSerializerOptions options) =>
        writer.WriteStringValue(value.ToUpperInvariant());
}

public class Primitives
{
    public bool B { get; set; }
    public byte U8 { get; set; }
    public long L { get; set; }
    public double D { get; set; }
    public float F { get; set; }
    public decimal M { get; set; }
    public char C { get; set; }
    public Guid G { get; set; }
    public DateTime Dt { get; set; }
    public DateTimeOffset Dto { get; set; }
    public TimeSpan Ts { get; set; }
    public byte[] Bytes { get; set; } = [];
    public Uri? Link { get; set; }
    public DateOnly Date { get; set; }
}

public class DictionaryHolder
{
    public Dictionary<string, int> Counts { get; set; } = [];
}

[TestClass]
public class XmlSerializerTests
{
    [TestMethod]
    public void SerializesSimpleObject()
    {
        string xml = XmlSerializer.Serialize(new Person { Name = "Ann", Age = 30 });
        Assert.AreEqual("<Person><Name>Ann</Name><Age>30</Age></Person>", xml);

        Person? back = XmlSerializer.Deserialize<Person>(xml);
        Assert.IsNotNull(back);
        Assert.AreEqual("Ann", back!.Name);
        Assert.AreEqual(30, back.Age);
    }

    [TestMethod]
    public void HandlesAttributesTextAndCollections()
    {
        var order = new Order
        {
            Id = 7,
            Customer = "Ann & Bob",
            Lines = { new Line { Sku = "A1", Quantity = 2 }, new Line { Sku = "B2", Quantity = 5 } },
            Tags = { "x", "y" },
        };

        string xml = XmlSerializer.Serialize(order);
        Assert.AreEqual("""<Order Id="7"><Customer>Ann &amp; Bob</Customer><Lines><Line sku="A1">2</Line><Line sku="B2">5</Line></Lines><Tags>x</Tags><Tags>y</Tags></Order>""", xml);

        Order back = XmlSerializer.Deserialize<Order>(xml)!;
        Assert.AreEqual(7, back.Id);
        Assert.AreEqual("Ann & Bob", back.Customer);
        Assert.HasCount(2, back.Lines);
        Assert.AreEqual("B2", back.Lines[1].Sku);
        Assert.AreEqual(5, back.Lines[1].Quantity);
        Assert.AreSequenceEqual(["x", "y"], back.Tags.ToList());
    }

    [TestMethod]
    public void OmitsNullsByDefaultAndWritesNilWhenRequested()
    {
        Assert.AreEqual("""<Order Id="1"><Lines /></Order>""", XmlSerializer.Serialize(new Order { Id = 1 }));

        var options = new XmlSerializerOptions { DefaultIgnoreCondition = XmlIgnoreCondition.Never };
        string xml = XmlSerializer.Serialize(new Order { Id = 1 }, options);
        Assert.AreEqual("""<Order Id="1"><Customer xsi:nil="true" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" /><Lines /></Order>""", xml);

        Order back = XmlSerializer.Deserialize<Order>(xml)!;
        Assert.IsNull(back.Customer);
    }

    [TestMethod]
    public void UsesRootNameNamespaceAndItemNames()
    {
        string xml = XmlSerializer.Serialize(new Invoice { Amounts = [1.5m, 2m] });
        Assert.AreEqual("""<invoice xmlns="urn:invoices"><Amounts><amount>1.5</amount><amount>2</amount></Amounts></invoice>""", xml);
        Assert.AreSequenceEqual([1.5m, 2m], (XmlSerializer.Deserialize<Invoice>(xml)!.Amounts).ToList());
    }

    [TestMethod]
    public void SerializesRootCollectionsAndPrimitives()
    {
        Assert.AreEqual("<ArrayOfInt><int>1</int><int>2</int></ArrayOfInt>", XmlSerializer.Serialize(new List<int> { 1, 2 }));
        Assert.AreSequenceEqual(new List<int> { 1, 2 }, [.. XmlSerializer.Deserialize<List<int>>("<ArrayOfInt><int>1</int><int>2</int></ArrayOfInt>")!]);
        Assert.AreEqual("<string>hi</string>", XmlSerializer.Serialize("hi"));
        Assert.AreEqual(42, XmlSerializer.Deserialize<int>("<int> 42 </int>"));
    }

    [TestMethod]
    public void SerializesDictionaries()
    {
        var holder = new DictionaryHolder { Counts = { ["a"] = 1, ["b"] = 2 } };
        string xml = XmlSerializer.Serialize(holder);
        Assert.AreEqual("<DictionaryHolder><Counts><Item><Key>a</Key><Value>1</Value></Item><Item><Key>b</Key><Value>2</Value></Item></Counts></DictionaryHolder>", xml);
        DictionaryHolder back = XmlSerializer.Deserialize<DictionaryHolder>(xml)!;
        Assert.AreEqual(2, back.Counts["b"]);
    }

    [TestMethod]
    public void SerializesEnumsByName()
    {
        var holder = new EnumHolder { Permissions = Permissions.Read | Permissions.Execute, Day = DayOfWeek.Friday };
        string xml = XmlSerializer.Serialize(holder);
        Assert.AreEqual("<EnumHolder><Permissions>Read exec</Permissions><Day>Friday</Day></EnumHolder>", xml);

        EnumHolder back = XmlSerializer.Deserialize<EnumHolder>(xml)!;
        Assert.AreEqual(Permissions.Read | Permissions.Execute, back.Permissions);
        Assert.AreEqual(DayOfWeek.Friday, back.Day);

        Assert.AreEqual(DayOfWeek.Monday, XmlSerializer.Deserialize<EnumHolder>("<EnumHolder><Day>1</Day></EnumHolder>")!.Day);
    }

    [TestMethod]
    public void RoundTripsRecordsAndStructs()
    {
        string xml = XmlSerializer.Serialize(new Point(1, 2));
        Assert.AreEqual("<Point><X>1</X><Y>2</Y></Point>", xml);
        Assert.AreEqual(new Point(1, 2), XmlSerializer.Deserialize<Point>(xml));

        Size size = XmlSerializer.Deserialize<Size>(XmlSerializer.Serialize(new Size { Width = 3, Height = 4 }));
        Assert.AreEqual(3, size.Width);
        Assert.AreEqual(4, size.Height);
    }

    private const string Xsi = "xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\"";

    [TestMethod]
    public void SupportsPolymorphismWithXmlIncludeAndXsiType()
    {
        var zoo = new Zoo { Animals = { new Dog { Name = "Rex", Barks = true }, new Cat { Name = "Tom", Lives = 9 }, new Animal { Name = "Generic" } } };
        string xml = XmlSerializer.Serialize(zoo);
        Assert.AreEqual($"""<Zoo><Animals><Animal xsi:type="Dog" {Xsi}><Name>Rex</Name><Barks>true</Barks></Animal><Animal xsi:type="Cat" {Xsi}><Name>Tom</Name><Lives>9</Lives></Animal><Animal><Name>Generic</Name></Animal></Animals></Zoo>""", xml);

        Zoo back = XmlSerializer.Deserialize<Zoo>(xml)!;
        AssertEx.IsType<Dog>(back.Animals[0]);
        Assert.IsTrue(((Dog)back.Animals[0]).Barks);
        Assert.AreEqual(9, AssertEx.IsType<Cat>(back.Animals[1]).Lives);
        AssertEx.IsType<Animal>(back.Animals[2]);

        var strict = new XmlSerializerOptions { UnmappedMemberHandling = XmlUnmappedMemberHandling.Disallow };
        AssertEx.IsType<Dog>(XmlSerializer.Deserialize<Animal>($"<Animal xsi:type='Dog' {Xsi}><Name>x</Name></Animal>", strict));
        Assert.ThrowsExactly<XmlException>(() => XmlSerializer.Deserialize<Animal>($"<Animal xsi:type='Fish' {Xsi}/>"));
    }

    [TestMethod]
    public void RejectsUnregisteredDerivedTypes()
    {
        Assert.ThrowsExactly<InvalidOperationException>(() => XmlSerializer.Serialize<Animal>(new Puppy()));
    }

    [TestMethod]
    public void AppliesNamingPolicyAndCaseSensitivity()
    {
        var options = new XmlSerializerOptions { PropertyNamingPolicy = XmlNamingPolicy.KebabCaseLower };
        Assert.AreEqual("<NullableHolder><a>5</a></NullableHolder>", XmlSerializer.Serialize(new NullableHolder { A = 5 }, options));

        var camel = new XmlSerializerOptions { PropertyNamingPolicy = XmlNamingPolicy.CamelCase };
        Assert.AreEqual("<Person><name>Ann</name><age>1</age></Person>", XmlSerializer.Serialize(new Person { Name = "Ann", Age = 1 }, camel));

        // Names are case-sensitive, as in XmlSerializer: <NAME> is not the Name member.
        Assert.AreEqual("", XmlSerializer.Deserialize<Person>("<Person><NAME>Ann</NAME></Person>")!.Name);
    }

    [TestMethod]
    public void ValidatesRootElementNameAndNamespace()
    {
        var ex = Assert.ThrowsExactly<XmlException>(() => XmlSerializer.Deserialize<Person>("<Persn><Name>A</Name></Persn>"));
        Assert.Contains("<Persn xmlns=''> was not expected", ex.Message);
        Assert.ThrowsExactly<XmlException>(() => XmlSerializer.Deserialize<Person>("<person/>"));
        Assert.ThrowsExactly<XmlException>(() => XmlSerializer.Deserialize<Person>("<Person xmlns='urn:other'/>"));
        Assert.ThrowsExactly<XmlException>(() => XmlSerializer.Deserialize<Invoice>("<invoice/>")); // [XmlRoot] namespace required
        Assert.IsNotNull(XmlSerializer.Deserialize<Invoice>("<invoice xmlns='urn:invoices'/>"));
        Assert.ThrowsExactly<XmlException>(() => XmlSerializer.Deserialize<int>("<long>1</long>"));
    }

    [TestMethod]
    public void ReadsNullableValues()
    {
        Assert.IsNull(XmlSerializer.Deserialize<NullableHolder>("<NullableHolder><A></A></NullableHolder>")!.A);
        Assert.AreEqual(5, XmlSerializer.Deserialize<NullableHolder>("<NullableHolder><A>5</A></NullableHolder>")!.A);
    }

    [TestMethod]
    public void PopulatesGetOnlyCollections()
    {
        Bag bag = XmlSerializer.Deserialize<Bag>("<Bag><Items><int>1</int><int>2</int></Items></Bag>")!;
        Assert.AreSequenceEqual([1, 2], bag.Items.ToList());
    }

    [TestMethod]
    public void ReadsObjectPropertiesAsXmlElement()
    {
        Envelope envelope = XmlSerializer.Deserialize<Envelope>("<Envelope><Payload kind='k'><a>1</a></Payload></Envelope>")!;
        XmlElement payload = AssertEx.IsType<XmlElement>(envelope.Payload);
        Assert.AreEqual("k", payload.GetAttribute("kind"));
        Assert.AreEqual(1, payload.GetElement("a").GetInt32());

        Assert.AreEqual($"""<Envelope><Payload xsi:type="Person" {Xsi}><Name>A</Name><Age>0</Age></Payload></Envelope>""", XmlSerializer.Serialize(new Envelope { Payload = new Person { Name = "A" } }));

        string primitive = XmlSerializer.Serialize(new Envelope { Payload = 5 });
        Assert.AreEqual($"""<Envelope><Payload xsi:type="xsd:int" {Xsi} xmlns:xsd="http://www.w3.org/2001/XMLSchema">5</Payload></Envelope>""", primitive);
        Assert.AreEqual(5, XmlSerializer.Deserialize<Envelope>(primitive)!.Payload);
    }

    [TestMethod]
    public void EnforcesUnmappedAndRequiredMembers()
    {
        var strict = new XmlSerializerOptions { UnmappedMemberHandling = XmlUnmappedMemberHandling.Disallow };
        Assert.ThrowsExactly<XmlException>(() => XmlSerializer.Deserialize<Person>("<Person><Extra/></Person>", strict));
        Assert.ThrowsExactly<XmlException>(() => XmlSerializer.Deserialize<Person>("<Person bogus='1'/>", strict));
        Assert.IsNotNull(XmlSerializer.Deserialize<Person>("<Person><Extra><Deep/></Extra></Person>"));

        Assert.ThrowsExactly<XmlException>(() => XmlSerializer.Deserialize<RequiredHolder>("<RequiredHolder/>"));
        Assert.AreEqual("x", XmlSerializer.Deserialize<RequiredHolder>("<RequiredHolder><A>x</A></RequiredHolder>")!.A);
    }

    [TestMethod]
    public void ReportsPathOnConversionErrors()
    {
        var ex = Assert.ThrowsExactly<XmlException>(() => XmlSerializer.Deserialize<Order>("<Order Id='1'><Lines><Line sku='a'>oops</Line></Lines></Order>"));
        Assert.AreEqual("/Order/Lines/Line[0]/text()", ex.Path);

        ex = Assert.ThrowsExactly<XmlException>(() => XmlSerializer.Deserialize<Order>("<Order Id='x'/>"));
        Assert.AreEqual("/Order/@Id", ex.Path);
    }

    [TestMethod]
    public void UsesCustomConverters()
    {
        string xml = XmlSerializer.Serialize(new Shouty { Word = "hello" });
        Assert.AreEqual("<Shouty><Word>HELLO</Word></Shouty>", xml);
        Assert.AreEqual("hello", XmlSerializer.Deserialize<Shouty>(xml)!.Word);
    }

    [TestMethod]
    public void RoundTripsPrimitives()
    {
        var value = new Primitives
        {
            B = true,
            U8 = 200,
            L = long.MinValue,
            D = 0.1,
            F = 1.25f,
            M = 79228162514264337593543950335m,
            C = 'z',
            G = Guid.NewGuid(),
            Dt = new DateTime(2024, 2, 29, 13, 45, 10, DateTimeKind.Utc),
            Dto = new DateTimeOffset(2024, 2, 29, 13, 45, 10, TimeSpan.FromHours(-5)),
            Ts = TimeSpan.FromMinutes(90),
            Bytes = [1, 2, 3, 250],
            Link = new Uri("https://example.com/a?b=c&d=e"),
            Date = new DateOnly(2024, 12, 31),
        };

        Primitives back = XmlSerializer.Deserialize<Primitives>(XmlSerializer.Serialize(value))!;
        Assert.AreEqual(value.B, back.B);
        Assert.AreEqual(value.U8, back.U8);
        Assert.AreEqual(value.L, back.L);
        Assert.AreEqual(value.D, back.D);
        Assert.AreEqual(value.F, back.F);
        Assert.AreEqual(value.M, back.M);
        Assert.AreEqual(value.C, back.C);
        Assert.AreEqual(value.G, back.G);
        Assert.AreEqual(value.Dt, back.Dt);
        Assert.AreEqual(DateTimeKind.Utc, back.Dt.Kind);
        Assert.AreEqual(value.Dto, back.Dto);
        Assert.AreEqual(value.Ts, back.Ts);
        Assert.AreSequenceEqual(value.Bytes, back.Bytes);
        Assert.AreEqual(value.Link, back.Link);
        Assert.AreEqual(value.Date, back.Date);
    }

    [TestMethod]
    public void WritesIndentedDocumentWithDeclaration()
    {
        var options = new XmlSerializerOptions { WriteIndented = true, NewLine = "\n", WriteXmlDeclaration = true };
        string xml = XmlSerializer.Serialize(new Person { Name = "Ann", Age = 3 }, options);
        // A string is UTF-16 text, so the declaration says so (as XmlSerializer + StringWriter does); byte output says utf-8.
        Assert.AreEqual("<?xml version=\"1.0\" encoding=\"utf-16\"?>\n<Person>\n  <Name>Ann</Name>\n  <Age>3</Age>\n</Person>", xml);
        string utf8 = System.Text.Encoding.UTF8.GetString(XmlSerializer.SerializeToUtf8Bytes(new Person { Name = "Ann", Age = 3 }, options));
        Assert.StartsWith("""<?xml version="1.0" encoding="utf-8"?>""", utf8);
        Assert.AreEqual("Ann", XmlSerializer.Deserialize<Person>(xml)!.Name);
    }

    [TestMethod]
    public void SupportsContractModifiers()
    {
        var resolver = new DefaultXmlTypeInfoResolver();
        resolver.Modifiers.Add(typeInfo =>
        {
            if (typeInfo.Type == typeof(Person))
            {
                foreach (XmlPropertyInfo property in typeInfo.Properties)
                {
                    if (property.Name == "Age")
                    {
                        property.Kind = XmlPropertyKind.Attribute;
                        property.Name = "age";
                    }
                }
            }
        });

        var options = new XmlSerializerOptions { TypeInfoResolver = resolver };
        Assert.AreEqual("""<Person age="5"><Name>Bo</Name></Person>""", XmlSerializer.Serialize(new Person { Name = "Bo", Age = 5 }, options));
    }

    [TestMethod]
    public void DetectsCycles()
    {
        var node = new CyclicNode();
        node.Next = node;
        Assert.ThrowsExactly<XmlException>(() => XmlSerializer.Serialize(node));
    }

    [TestMethod]
    public void OptionsBecomeReadOnlyAfterUse()
    {
        var options = new XmlSerializerOptions();
        XmlSerializer.Serialize(1, options);
        Assert.ThrowsExactly<InvalidOperationException>(() => options.WriteIndented = true);
    }

    [TestMethod]
    public void DeserializesFromDomTypes()
    {
        using XmlDocument doc = XmlDocument.Parse("<Person><Name>Dom</Name><Age>9</Age></Person>");
        Assert.AreEqual("Dom", XmlSerializer.Deserialize<Person>(doc)!.Name);

        XmlElementNode node = XmlSerializer.SerializeToNode(new Person { Name = "Node", Age = 1 });
        Assert.AreEqual("Node", node["Name"]!.Text);
    }
}

public class CyclicNode
{
    public CyclicNode? Next { get; set; }
}
