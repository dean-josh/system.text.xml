using XmlNext.Text.Xml.Serialization;
using XmlNext.Text.Xml.Serialization.Metadata;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SX = System.Xml.Serialization;

namespace XmlNext.Text.Xml.Tests;

// Differential tests: XmlNext.Text.Xml against System.Xml's XmlSerializer itself (the expected output is whatever
// XmlSerializer writes, never hand-written). Each model is checked three ways:
//   1. what we write equals what XmlSerializer writes (exact text with the SystemXml preset; the same infoset otherwise);
//   2. XmlSerializer's document read by us and written again by XmlSerializer is unchanged;
//   3. our document read by XmlSerializer and written again by XmlSerializer is unchanged.
// Both with reflection and with a source-generated context.

// ---------------------------------------------------------------------- plain models (no attributes): SystemXml preset

public enum CompatColor
{
    Red,
    Green,
    Blue,
}

[Flags]
public enum CompatAccess
{
    None = 0,
    Read = 1,
    Write = 2,
    Delete = 4,
}

public class CompatPerson
{
    public string? Name;
    public char Initial;
    public string Empty = "";
    public readonly int ReadOnlyField = 5; // not a member (read-only field)

    public int Age { get; set; }
    public int? Score { get; set; }        // null: xsi:nil
    public int? Rank { get; set; }         // set
    public string? Nickname { get; set; }  // null: omitted
    public DateTime Born { get; set; }
    public DateTime BornUtc { get; set; }
    public DateTimeOffset Seen { get; set; }
    public decimal Amount { get; set; }
    public double Ratio { get; set; }
    public float Weight { get; set; }
    public bool Active { get; set; }
    public Guid Id { get; set; }
    public TimeSpan Duration { get; set; }
    public byte[]? Data { get; set; }
    public CompatColor Favorite { get; set; }
    public CompatAccess Access { get; set; }
    public List<string> Tags { get; } = new();   // get-only collection: filled in place
    public int[]? Numbers { get; set; }
    public int[][]? Matrix { get; set; }
    public string Computed => "computed";       // get-only: not a member
}

public class CompatPair<TKey, TValue>
{
    public TKey? Key { get; set; }
    public TValue? Value { get; set; }
}

public class CompatItem
{
    public string? Sku { get; set; }
}

public class CompatItems : List<CompatItem>
{
}

public class CompatBase
{
    public string? BaseField;
    public string? BaseProperty { get; set; }
}

public class CompatDerived : CompatBase
{
    public string? DerivedField;
    public string? DerivedProperty { get; set; }
}

// ---------------------------------------------------------------------- System.Xml models (attributes): default options

[SX.XmlType(Namespace = "urn:inv")]
[SX.XmlRoot("Invoice", Namespace = "urn:inv")]
[SX.XmlInclude(typeof(SxPayload))]
public class SxInvoice
{
    [SX.XmlAttribute]
    public string? Number;

    public string? Customer;                 // a public field without attributes

    [SX.XmlElement("Qty")]
    public int Quantity;

    public int? Discount;                    // null: xsi:nil

    [SX.XmlElement(IsNullable = true)]
    public string? Note;                     // null: xsi:nil

    public char Grade = 'B';

    public decimal Total;

    [SX.XmlIgnore]
    public bool TotalSpecified;

    public CompatColor Color;

    [SX.XmlIgnore]
    public bool ColorSpecified;              // false: Color not written

    public object? Extra;                    // an int: xsi:type="xsd:int"

    public object? Payload;                  // an included type: xsi:type="SxPayload"

    public string Computed => "computed";    // get-only: not a member

    public List<string> Notes { get; } = new();

    [SX.XmlArrayItem("Line")]
    public SxLine[]? Lines { get; set; }
}

[SX.XmlType(Namespace = "urn:inv")]
public class SxLine
{
    [SX.XmlAttribute("sku")]
    public string? Sku;

    [SX.XmlText]
    public string? Text;
}

[SX.XmlType(Namespace = "urn:inv")]
public class SxPayload
{
    public string? Code;
}

/// <summary>xsd.exe's mixed content: text and elements in document order.</summary>
[SX.XmlRoot("Para")]
public class SxPara
{
    [SX.XmlText]
    [SX.XmlAnyElement]
    public System.Xml.XmlNode[]? Content;
}

/// <summary>An object member read without xsi:type: XmlNode[] of its attributes and child nodes.</summary>
[SX.XmlRoot("Holder")]
public class SxAnyHolder
{
    public object? Value;
}

[XmlSourceGenerationOptions(XmlSerializerDefaults.SystemXml)]
[XmlSerializable(typeof(CompatPerson))]
[XmlSerializable(typeof(CompatPair<int, string>))]
[XmlSerializable(typeof(List<CompatPair<int, string>>))]
[XmlSerializable(typeof(CompatItems))]
[XmlSerializable(typeof(CompatDerived))]
internal partial class CompatPresetContext : XmlSerializerContext
{
}

[XmlSerializable(typeof(SxInvoice))]
[XmlSerializable(typeof(SxPayload))]
[XmlSerializable(typeof(SxPara))]
[XmlSerializable(typeof(SxAnyHolder))]
internal partial class SxCompatContext : XmlSerializerContext
{
}

[TestClass]
public class SystemXmlCompatibilityTests
{
    private static readonly XmlSerializerOptions s_preset = new(XmlSerializerDefaults.SystemXml);

    // ------------------------------------------------------------------ helpers

    private static string SystemXmlWrite<T>(T value)
    {
        var writer = new StringWriter();
        new SX.XmlSerializer(typeof(T)).Serialize(writer, value);
        return writer.ToString();
    }

    private static T SystemXmlRead<T>(string xml) => (T)new SX.XmlSerializer(typeof(T)).Deserialize(new StringReader(xml))!;

    private static XmlTypeInfo<T> Generated<T>(XmlSerializerContext context) => (XmlTypeInfo<T>)context.GetTypeInfo(typeof(T))!;

    /// <summary>The three checks, with reflection (<paramref name="options"/>) and with the generated contract.</summary>
    private static void AssertCompatible<T>(T value, XmlSerializerOptions options, XmlTypeInfo<T> generated, bool exactText)
    {
        string expected = SystemXmlWrite(value);
        var paths = new (string Name, Func<T, string> Write, Func<string, T?> Read)[]
        {
            ("reflection", v => XmlSerializer.Serialize(v, options), xml => XmlSerializer.Deserialize<T>(xml, options)),
            ("generated", v => XmlSerializer.Serialize(v, generated), xml => XmlSerializer.Deserialize(xml, generated)),
        };

        foreach ((string name, Func<T, string> write, Func<string, T?> read) in paths)
        {
            string ours = write(value);
            if (exactText)
            {
                Assert.AreEqual(expected, ours, $"{name}: the text differs from XmlSerializer's.");
            }
            else
            {
                Assert.AreEqual(Normalize(expected), Normalize(ours), $"{name}: the document differs from XmlSerializer's.\nXmlSerializer: {expected}\nXmlNext.Text.Xml: {ours}");
            }

            Assert.AreEqual(expected, SystemXmlWrite(read(expected)!), $"{name}: XmlSerializer's document read by XmlNext.Text.Xml lost or changed data.");
            Assert.AreEqual(expected, SystemXmlWrite(SystemXmlRead<T>(ours)), $"{name}: XmlNext.Text.Xml's document read by XmlSerializer lost or changed data.");
        }
    }

    /// <summary>
    /// The document's infoset as text: no XML declaration, no insignificant whitespace, no namespace declarations, and
    /// <c>xsi:type</c> values as <c>{namespace}name</c>, so prefixes and where namespaces are declared do not matter.
    /// </summary>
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
            element.Attributes().Where(a => a.IsNamespaceDeclaration).Remove(); // after every xsi:type was resolved
        }

        return document.Root!.ToString(SaveOptions.DisableFormatting);
    }

    private static CompatPerson CreatePerson()
    {
        var person = new CompatPerson
        {
            Name = "Ann & <Co>",
            Initial = 'A',
            Age = 42,
            Rank = 3,
            Born = new DateTime(2026, 10, 11, 9, 30, 0),
            BornUtc = new DateTime(2026, 10, 11, 9, 30, 0, 123, DateTimeKind.Utc),
            Seen = new DateTimeOffset(2026, 10, 11, 9, 30, 0, TimeSpan.FromHours(2)),
            Amount = 12.50m,
            Ratio = 0.1,
            Weight = 1.5f,
            Active = true,
            Id = new Guid("6f9619ff-8b86-d011-b42d-00c04fc964ff"),
            Duration = TimeSpan.FromMinutes(90),
            Data = [1, 2, 3],
            Favorite = CompatColor.Blue,
            Access = CompatAccess.Read | CompatAccess.Write,
            Numbers = [1, 2],
            Matrix = [[1, 2], [3]],
        };
        person.Tags.Add("a");
        person.Tags.Add("b");
        return person;
    }

    // ------------------------------------------------------------------ the SystemXml preset on plain models

    [TestMethod]
    public void PresetWritesWhatXmlSerializerWrites()
    {
        AssertCompatible(CreatePerson(), s_preset, Generated<CompatPerson>(CompatPresetContext.Default), exactText: true);
    }

    [TestMethod]
    public void PresetNamesGenericTypesAndCollectionsAsXmlSerializer()
    {
        AssertCompatible(new CompatPair<int, string> { Key = 1, Value = "one" }, s_preset, Generated<CompatPair<int, string>>(CompatPresetContext.Default), exactText: true);
        AssertCompatible(new List<CompatPair<int, string>> { new() { Key = 2, Value = "two" } }, s_preset, Generated<List<CompatPair<int, string>>>(CompatPresetContext.Default), exactText: true);
        AssertCompatible(new CompatItems { new CompatItem { Sku = "x" } }, s_preset, Generated<CompatItems>(CompatPresetContext.Default), exactText: true);
    }

    [TestMethod]
    public void PresetOrdersBaseFirstThenFieldsBeforeProperties()
    {
        var value = new CompatDerived { BaseField = "1", BaseProperty = "2", DerivedField = "3", DerivedProperty = "4" };
        AssertCompatible(value, s_preset, Generated<CompatDerived>(CompatPresetContext.Default), exactText: true);
    }

    [TestMethod]
    public void PresetOptionsAreXmlSerializers()
    {
        Assert.IsTrue(s_preset.SystemXmlRules);
        Assert.IsTrue(s_preset.WriteXmlDeclaration);
        Assert.IsTrue(s_preset.WriteIndented);
        Assert.IsTrue(CompatPresetContext.Default.Options.SystemXmlRules);
    }

    // ------------------------------------------------------------------ System.Xml models with the default options

    [TestMethod]
    public void SystemXmlModelsMatchWithDefaultOptions()
    {
        var invoice = new SxInvoice
        {
            Number = "INV-1",
            Customer = "Ann",
            Quantity = 2,
            Total = 9.5m,
            TotalSpecified = true,
            Color = CompatColor.Green,
            ColorSpecified = false,
            Extra = 5,
            Payload = new SxPayload { Code = "P" },
            Lines = [new SxLine { Sku = "A", Text = "first" }],
        };
        invoice.Notes.Add("n1");

        AssertCompatible(invoice, XmlSerializerOptions.Default, Generated<SxInvoice>(SxCompatContext.Default), exactText: false);
    }

    [TestMethod]
    public void MixedContentIsKeptInDocumentOrder()
    {
        var document = new System.Xml.XmlDocument();
        System.Xml.XmlElement bold = document.CreateElement("b");
        bold.InnerText = "world";
        var para = new SxPara { Content = [document.CreateTextNode("Hello "), bold, document.CreateTextNode("!")] };

        AssertCompatible(para, XmlSerializerOptions.Default, Generated<SxPara>(SxCompatContext.Default), exactText: false);
    }

    [TestMethod]
    public void ObjectMembersWithoutTypeAreXmlNodes()
    {
        const string Xml = """<Holder><Value kind="raw">text<child>1</child></Value></Holder>""";
        SxAnyHolder expected = SystemXmlRead<SxAnyHolder>(Xml);
        foreach (SxAnyHolder ours in new[] { XmlSerializer.Deserialize<SxAnyHolder>(Xml)!, XmlSerializer.Deserialize(Xml, Generated<SxAnyHolder>(SxCompatContext.Default))! })
        {
            var nodes = (System.Xml.XmlNode[])ours.Value!;
            var reference = (System.Xml.XmlNode[])expected.Value!;
            CollectionAssert.AreEqual(reference.Select(n => n.OuterXml).ToArray(), nodes.Select(n => n.OuterXml).ToArray());
            Assert.AreEqual(SystemXmlWrite(expected), SystemXmlWrite(ours));
        }
    }
}

// ---------------------------------------------------------------------- an enum value that is the empty string

public enum CompatBlankKind
{
    [SX.XmlEnum("")]
    Blank,
    [SX.XmlEnum("a-b")]
    AB,
}

public class CompatBlankHolder
{
    public CompatBlankKind Kind { get; set; }

    [SX.XmlAttribute]
    public CompatBlankKind Mode { get; set; }
}

/// <summary>An enum member named "" (<c>[XmlEnum("")]</c>, as code generated from an <c>xs:enumeration value=""</c>): read and written as XmlSerializer does.</summary>
[TestClass]
public class EmptyEnumValueCompatibilityTests
{
    [TestMethod]
    public void EmptyTextIsTheMemberNamedEmpty()
    {
        var value = new CompatBlankHolder { Kind = CompatBlankKind.Blank, Mode = CompatBlankKind.Blank };
        var writer = new StringWriter();
        new SX.XmlSerializer(typeof(CompatBlankHolder)).Serialize(writer, value);
        string expected = writer.ToString();

        var options = new XmlSerializerOptions(XmlSerializerDefaults.SystemXml);
        CompatBlankHolder read = XmlSerializer.Deserialize<CompatBlankHolder>(expected, options)!;
        Assert.AreEqual(CompatBlankKind.Blank, read.Kind);
        Assert.AreEqual(CompatBlankKind.Blank, read.Mode);
        Assert.AreEqual(expected, XmlSerializer.Serialize(value, options));

        CompatBlankHolder other = XmlSerializer.Deserialize<CompatBlankHolder>("<CompatBlankHolder Mode=\"a-b\"><Kind>a-b</Kind></CompatBlankHolder>")!;
        Assert.AreEqual(CompatBlankKind.AB, other.Kind);
        Assert.AreEqual(CompatBlankKind.AB, other.Mode);
    }
}
