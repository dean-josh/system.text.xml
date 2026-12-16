using System.ComponentModel;
using XmlNext.Text.Xml;
using XmlNext.Text.Xml.Nodes;
using XmlNext.Text.Xml.Serialization;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Tests;

// ---------------------------------------------------------------------- models

public abstract class ShapeBase
{
}

public class Circle : ShapeBase
{
    public double Radius { get; set; }
}

public class Square : ShapeBase
{
    public double Side { get; set; }
}

public class SingleShape
{
    [XmlElement("circle", typeof(Circle))]
    [XmlElement("square", typeof(Square))]
    public ShapeBase? Item { get; set; }
}

public class Drawing
{
    [XmlElement("circle", typeof(Circle))]
    [XmlElement("square", typeof(Square))]
    public List<ShapeBase> Shapes { get; set; } = [];
}

public class Book
{
    public string Title { get; set; } = "";
}

public class Novel : Book
{
    public string Author { get; set; } = "";
}

public class Manual : Book
{
    public int Version { get; set; }
}

public class Library
{
    [XmlArray("books")]
    [XmlArrayItem("novel", typeof(Novel))]
    [XmlArrayItem("manual", typeof(Manual))]
    public List<Book> Items { get; set; } = [];
}

[XmlRoot("doc", Namespace = "urn:a")]
public class NamespacedDoc
{
    public string? Plain { get; set; }

    [XmlElement(Namespace = "urn:b")]
    public string? Other { get; set; }

    [XmlAttribute(Namespace = "urn:c")]
    public string? Attr { get; set; }

    [XmlElement(Form = XmlSchemaForm.Unqualified)]
    public string? Local { get; set; }
}

public class Extensible
{
    public string? Known { get; set; }

    [XmlAnyElement]
    public List<XmlElementNode> Extra { get; set; } = [];

    [XmlAnyAttribute]
    public Dictionary<string, string> ExtraAttributes { get; set; } = [];
}

public class WithNamespaces
{
    [XmlNamespaceDeclarations]
    public XmlSerializerNamespaces Xmlns { get; set; } = [];

    [XmlAttribute(Namespace = "urn:p")]
    public string? A { get; set; }
}

public enum ValueKind
{
    text,
    number,
}

public class ChoiceHolder
{
    [XmlChoiceIdentifier(nameof(Kind))]
    [XmlElement("text", typeof(string))]
    [XmlElement("number", typeof(string))]
    public string? Value { get; set; }

    [XmlIgnore]
    public ValueKind Kind { get; set; }
}

public class Defaults
{
    [DefaultValue(5)]
    public int Count { get; set; } = 5;

    [DefaultValue("x")]
    public string Label { get; set; } = "x";
}

public class Dates
{
    [XmlElement(DataType = "date")]
    public DateTime Day { get; set; }

    [XmlAttribute(DataType = "hexBinary")]
    public byte[]? Hash { get; set; }

    [XmlElement(DataType = "duration")]
    public TimeSpan Span { get; set; }
}

[XmlType("item")]
public class Thing
{
    public int N { get; set; }
}

public class ThingHolder
{
    public List<Thing> Things { get; set; } = [];
}

public class Ordered
{
    [XmlElement(Order = 2)]
    public string A { get; set; } = "a";

    [XmlElement(Order = 1)]
    public string B { get; set; } = "b";
}

public class NullableElement
{
    [XmlElement(IsNullable = true)]
    public string? Note { get; set; }

    [XmlElement("renamed")]
    public string? Other { get; set; }

    [XmlIgnore]
    public string Ignored { get; set; } = "ignored";
}

public class Grid
{
    [XmlArrayItem("row")]
    [XmlArrayItem("cell", NestingLevel = 1)]
    public List<List<int>> Rows { get; set; } = [];
}

// ---------------------------------------------------------------------- tests

[TestClass]
public class XmlSerializationAttributeTests
{
    private const string Xsi = "xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\"";

    [TestMethod]
    public void XmlElementWithTypesSelectsElementNameByType()
    {
        string xml = XmlSerializer.Serialize(new SingleShape { Item = new Square { Side = 2 } });
        Assert.AreEqual("<SingleShape><square><Side>2</Side></square></SingleShape>", xml);
        Assert.AreEqual(2, AssertEx.IsType<Square>(XmlSerializer.Deserialize<SingleShape>(xml)!.Item).Side);
    }

    [TestMethod]
    public void XmlElementOnCollectionWritesInlineChoices()
    {
        var drawing = new Drawing { Shapes = { new Circle { Radius = 1 }, new Square { Side = 2.5 } } };
        string xml = XmlSerializer.Serialize(drawing);
        Assert.AreEqual("<Drawing><circle><Radius>1</Radius></circle><square><Side>2.5</Side></square></Drawing>", xml);

        Drawing back = XmlSerializer.Deserialize<Drawing>(xml)!;
        Assert.HasCount(2, back.Shapes);
        AssertEx.IsType<Circle>(back.Shapes[0]);
        Assert.AreEqual(2.5, AssertEx.IsType<Square>(back.Shapes[1]).Side);
    }

    [TestMethod]
    public void XmlArrayAndXmlArrayItemControlWrapperAndItems()
    {
        var library = new Library { Items = { new Novel { Title = "A", Author = "B" }, new Manual { Title = "C", Version = 2 } } };
        string xml = XmlSerializer.Serialize(library);
        Assert.AreEqual("<Library><books><novel><Title>A</Title><Author>B</Author></novel><manual><Title>C</Title><Version>2</Version></manual></books></Library>", xml);

        Library back = XmlSerializer.Deserialize<Library>(xml)!;
        Assert.AreEqual("B", AssertEx.IsType<Novel>(back.Items[0]).Author);
        Assert.AreEqual(2, AssertEx.IsType<Manual>(back.Items[1]).Version);
    }

    [TestMethod]
    public void XmlArrayItemNestingLevelNamesJaggedItems()
    {
        var grid = new Grid { Rows = { new List<int> { 1, 2 }, new List<int> { 3 } } };
        string xml = XmlSerializer.Serialize(grid);
        Assert.AreEqual("<Grid><Rows><row><cell>1</cell><cell>2</cell></row><row><cell>3</cell></row></Rows></Grid>", xml);
        Assert.AreSequenceEqual([1, 2], (XmlSerializer.Deserialize<Grid>(xml)!.Rows[0]).ToList());
    }

    [TestMethod]
    public void WritesAndMatchesNamespaces()
    {
        var doc = new NamespacedDoc { Plain = "p", Other = "o", Attr = "x", Local = "l" };
        string xml = XmlSerializer.Serialize(doc);
        Assert.AreEqual("""<doc xmlns="urn:a" xmlns:q1="urn:c" q1:Attr="x"><Plain>p</Plain><Other xmlns="urn:b">o</Other><Local xmlns="">l</Local></doc>""", xml);

        NamespacedDoc back = XmlSerializer.Deserialize<NamespacedDoc>(xml)!;
        Assert.AreEqual("p", back.Plain);
        Assert.AreEqual("o", back.Other);
        Assert.AreEqual("x", back.Attr);
        Assert.AreEqual("l", back.Local);

        // Strict matching: <Other> in the wrong namespace is not the Other member.
        NamespacedDoc wrong = XmlSerializer.Deserialize<NamespacedDoc>("<doc xmlns='urn:a'><Other>o</Other><Plain>p</Plain></doc>")!;
        Assert.IsNull(wrong.Other);
        Assert.AreEqual("p", wrong.Plain);
    }

    [TestMethod]
    public void CapturesUnknownElementsAndAttributes()
    {
        Extensible value = XmlSerializer.Deserialize<Extensible>("<Extensible a='1' b='2'><Known>k</Known><x>1</x><y z='q'/></Extensible>")!;
        Assert.AreEqual("k", value.Known);
        Assert.HasCount(2, value.Extra);
        Assert.AreEqual("x", value.Extra[0].Name);
        Assert.AreEqual("q", value.Extra[1].GetAttribute("z"));
        Assert.AreEqual("2", value.ExtraAttributes["b"]);

        Assert.AreEqual("""<Extensible a="1" b="2"><Known>k</Known><x>1</x><y z="q" /></Extensible>""", XmlSerializer.Serialize(value));
    }

    [TestMethod]
    public void DeclaresNamespacesFromXmlNamespaceDeclarations()
    {
        var value = new WithNamespaces { A = "1" };
        value.Xmlns.Add("p", "urn:p");
        string xml = XmlSerializer.Serialize(value);
        Assert.AreEqual("""<WithNamespaces xmlns:p="urn:p" p:A="1" />""", xml);

        WithNamespaces back = XmlSerializer.Deserialize<WithNamespaces>(xml)!;
        Assert.AreEqual("1", back.A);
        Assert.AreEqual(1, back.Xmlns.Count);
        Assert.AreEqual("urn:p", back.Xmlns.ToArray()[0].Namespace);
    }

    [TestMethod]
    public void RootNamespacesFromOptions()
    {
        var namespaces = new XmlSerializerNamespaces
        {
            { "x", "urn:x" }
        };
        var options = new XmlSerializerOptions { Namespaces = namespaces };
        Assert.AreEqual("""<Person xmlns:x="urn:x"><Name>A</Name><Age>1</Age></Person>""", XmlSerializer.Serialize(new Person { Name = "A", Age = 1 }, options));
    }

    [TestMethod]
    public void ChoiceIdentifierSelectsAndRecordsTheElement()
    {
        string xml = XmlSerializer.Serialize(new ChoiceHolder { Value = "5", Kind = ValueKind.number });
        Assert.AreEqual("<ChoiceHolder><number>5</number></ChoiceHolder>", xml);

        ChoiceHolder back = XmlSerializer.Deserialize<ChoiceHolder>("<ChoiceHolder><text>hi</text></ChoiceHolder>")!;
        Assert.AreEqual("hi", back.Value);
        Assert.AreEqual(ValueKind.text, back.Kind);
    }

    [TestMethod]
    public void OmitsMembersEqualToDefaultValue()
    {
        Assert.AreEqual("<Defaults />", XmlSerializer.Serialize(new Defaults()));
        Assert.AreEqual("<Defaults><Count>6</Count></Defaults>", XmlSerializer.Serialize(new Defaults { Count = 6 }));
    }

    [TestMethod]
    public void AppliesSchemaDataTypes()
    {
        var value = new Dates { Day = new DateTime(2024, 5, 6), Hash = [0xAB, 0x01], Span = TimeSpan.FromMinutes(90) };
        string xml = XmlSerializer.Serialize(value);
        Assert.AreEqual("""<Dates Hash="AB01"><Day>2024-05-06</Day><Span>PT1H30M</Span></Dates>""", xml);

        Dates back = XmlSerializer.Deserialize<Dates>(xml)!;
        Assert.AreEqual(value.Day, back.Day);
        Assert.AreSequenceEqual(value.Hash, back.Hash);
        Assert.AreEqual(value.Span, back.Span);
    }

    [TestMethod]
    public void XmlTypeNamesCollectionItems()
    {
        string xml = XmlSerializer.Serialize(new ThingHolder { Things = { new Thing { N = 1 } } });
        Assert.AreEqual("<ThingHolder><Things><item><N>1</N></item></Things></ThingHolder>", xml);
        Assert.AreEqual(1, XmlSerializer.Deserialize<ThingHolder>(xml)!.Things[0].N);
        Assert.AreEqual("<item><N>2</N></item>", XmlSerializer.Serialize(new Thing { N = 2 }));
    }

    [TestMethod]
    public void XmlElementOrderIsRespected()
    {
        Assert.AreEqual("<Ordered><B>b</B><A>a</A></Ordered>", XmlSerializer.Serialize(new Ordered()));
    }

    [TestMethod]
    public void XmlElementIsNullableRenameAndIgnore()
    {
        string xml = XmlSerializer.Serialize(new NullableElement { Other = "o" });
        Assert.AreEqual($"""<NullableElement><Note xsi:nil="true" {Xsi} /><renamed>o</renamed></NullableElement>""", xml);

        NullableElement back = XmlSerializer.Deserialize<NullableElement>("<NullableElement><Ignored>x</Ignored><renamed>r</renamed></NullableElement>")!;
        Assert.AreEqual("r", back.Other);
        Assert.AreEqual("ignored", back.Ignored);
    }
}
