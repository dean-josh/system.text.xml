using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using XmlNext.Text.Xml.Serialization;
using XmlNext.Text.Xml.Serialization.Metadata;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Tests;

public class GeneratedWriteModel
{
    [XmlAttribute]
    public int Id { get; set; }

    [XmlAttribute("code")]
    public string? Code { get; set; }

    public string? Name { get; set; }
    public int Count { get; set; }
    public long Big { get; set; }
    public decimal Price { get; set; }
    public double Ratio { get; set; }
    public float Small { get; set; }
    public bool Flag { get; set; }
    public uint Unsigned { get; set; }
    public ulong Huge { get; set; }
    public DateTime When { get; set; }
    public DateTimeOffset At { get; set; }
    public Guid Key { get; set; }
    public int? Maybe { get; set; }
    public TimeSpan Span { get; set; }
    public char Letter { get; set; }
    public Line? Child { get; set; }
    public List<Line> Lines { get; set; } = [];

    [XmlElement("Tag")]
    public List<string> Tags { get; set; } = []; // inline collection: the general path

    [DefaultValue(5)]
    public int Five { get; set; } = 5; // default value: the general path

    public string? Optional { get; set; }

    public bool ShouldSerializeOptional() => Optional != "skip"; // honored only where System.Xml.Serialization rules apply
}

public class GeneratedWriteBase
{
    public string? Label { get; set; }
    public int Level { get; set; }
}

public class GeneratedWriteDerived : GeneratedWriteBase
{
    public new string? Label { get; set; } // hides the base member
    public string? Extra { get; set; }
}

public class GeneratedWriteNonNullable
{
    public string Required { get; set; } = "";
}

[XmlSerializable(typeof(GeneratedWriteModel))]
[XmlSerializable(typeof(GeneratedWriteDerived))]
[XmlSerializable(typeof(GeneratedWriteNonNullable))]
internal partial class GeneratedWriteContext : XmlSerializerContext
{
}

[XmlSourceGenerationOptions(GenerationMode = XmlSourceGenerationMode.Metadata)]
[XmlSerializable(typeof(GeneratedWriteModel))]
internal partial class GeneratedMetadataOnlyContext : XmlSerializerContext
{
}

[XmlSerializable(typeof(GeneratedWriteModel), GenerationMode = XmlSourceGenerationMode.Metadata)]
[XmlSerializable(typeof(Person))]
internal partial class GeneratedMixedModeContext : XmlSerializerContext
{
}

/// <summary>
/// The generated serialization fast path (XmlSourceGenerationMode.Serialization): it must write exactly what the general
/// path writes, for every member kind, option and contract modifier.
/// </summary>
[TestClass]
public class GeneratedSerializationTests
{
    private static GeneratedWriteModel Full() => new()
    {
        Id = 7,
        Code = "a&b",
        Name = "<name>",
        Count = -3,
        Big = long.MinValue,
        Price = 12.50m,
        Ratio = 0.1,
        Small = 1.5f,
        Flag = true,
        Unsigned = uint.MaxValue,
        Huge = ulong.MaxValue,
        When = new DateTime(2026, 10, 14, 9, 30, 0, DateTimeKind.Utc),
        At = new DateTimeOffset(2026, 10, 14, 9, 30, 0, TimeSpan.FromHours(2)),
        Key = new Guid("6f9619ff-8b86-d011-b42d-00c04fc964ff"),
        Maybe = 4,
        Span = TimeSpan.FromMinutes(90),
        Letter = 'x',
        Child = new Line { Sku = "c", Quantity = 1 },
        Lines = [new Line { Sku = "l1", Quantity = 2 }, new Line { Sku = "l2", Quantity = 3 }],
        Tags = ["t1", "t2"],
        Five = 6,
        Optional = "o",
    };

    private static GeneratedWriteModel Empty() => new() { Five = 5, Optional = "skip", Letter = 'a' }; // U+0000 cannot be written as text

    private static XmlSerializerOptions[] OptionVariants() =>
    [
        new XmlSerializerOptions(),
        new XmlSerializerOptions { WriteNullAsNil = true },
        new XmlSerializerOptions { DefaultIgnoreCondition = XmlIgnoreCondition.WhenWritingDefault },
        new XmlSerializerOptions { DefaultIgnoreCondition = XmlIgnoreCondition.Never },
        new XmlSerializerOptions { PropertyNamingPolicy = XmlNamingPolicy.CamelCase, WriteIndented = true },
        new XmlSerializerOptions(XmlSerializerDefaults.SystemXml),
    ];

    private static void AssertSame<T>(T value, Func<XmlSerializerOptions, XmlTypeInfo<T>> generated, Func<XmlSerializerOptions, XmlTypeInfo<T>> metadataOnly)
    {
        XmlSerializerOptions[] variants = OptionVariants();
        for (int v = 0; v < variants.Length; v++)
        {
            string reflection = XmlSerializer.Serialize(value, new XmlSerializerOptions(variants[v]));
            string fast = XmlSerializer.Serialize(value, generated(new XmlSerializerOptions(variants[v])));
            string general = XmlSerializer.Serialize(value, metadataOnly(new XmlSerializerOptions(variants[v])));
            Assert.AreEqual(reflection, general, $"metadata only, options {v}");
            Assert.AreEqual(reflection, fast, $"fast path, options {v}");

            // UTF-8 in memory, and streamed (where only objects with simple members are written whole).
            string utf8 = Encoding.UTF8.GetString(XmlSerializer.SerializeToUtf8Bytes(value, new XmlSerializerOptions(variants[v])));
            Assert.AreEqual(utf8, Encoding.UTF8.GetString(XmlSerializer.SerializeToUtf8Bytes(value, generated(new XmlSerializerOptions(variants[v])))), $"fast path to bytes, options {v}");
            using var stream = new System.IO.MemoryStream();
            XmlSerializer.Serialize(stream, value, generated(new XmlSerializerOptions(variants[v])));
            Assert.AreEqual(utf8, Encoding.UTF8.GetString(stream.ToArray()), $"fast path to a stream, options {v}");
        }
    }

    [TestMethod]
    public void WritesTheSameXmlAsTheGeneralPath()
    {
        AssertSame(Full(), o => new GeneratedWriteContext(o).GeneratedWriteModel, o => new GeneratedMetadataOnlyContext(o).GeneratedWriteModel);
        AssertSame(Empty(), o => new GeneratedWriteContext(o).GeneratedWriteModel, o => new GeneratedMetadataOnlyContext(o).GeneratedWriteModel);
    }

    [TestMethod]
    public void WritesHiddenAndInheritedMembers()
    {
        var value = new GeneratedWriteDerived { Label = "derived", Level = 2, Extra = "e" };
        ((GeneratedWriteBase)value).Label = "base";
        string reflection = XmlSerializer.Serialize(value);
        Assert.AreEqual(reflection, XmlSerializer.Serialize(value, GeneratedWriteContext.Default.GeneratedWriteDerived));
        Assert.IsNotNull(Configured(GeneratedWriteContext.Default.GeneratedWriteDerived).ObjectWriter);
    }

    private static XmlTypeInfo Configured(XmlTypeInfo typeInfo)
    {
        typeInfo.EnsureConfigured();
        return typeInfo;
    }

    [TestMethod]
    public void UsesTheFastPathForTheMembersItHandles()
    {
        XmlObjectWriter writer = Configured(GeneratedWriteContext.Default.GeneratedWriteModel).ObjectWriter!;
        Assert.IsNotNull(writer);
        Assert.AreEqual(2, writer.AttributeCount);

        var cases = new Dictionary<string, int>();
        XmlTypeInfo typeInfo = GeneratedWriteContext.Default.GeneratedWriteModel;
        XmlPropertyInfo[] members = [.. typeInfo.AttributeProperties, .. typeInfo.ElementProperties];
        for (int i = 0; i < members.Length; i++)
        {
            cases[members[i].MemberName] = writer.GetCase(i);
        }

        Assert.IsGreaterThanOrEqualTo(0, cases["Id"]);
        Assert.IsGreaterThanOrEqualTo(0, cases["Code"]);
        Assert.IsGreaterThanOrEqualTo(0, cases["Name"]);
        Assert.IsGreaterThanOrEqualTo(0, cases["Price"]);
        Assert.IsGreaterThanOrEqualTo(0, cases["Lines"]);
        Assert.AreEqual(-1, cases["Tags"], "inline collection");
        Assert.AreEqual(-1, cases["Five"], "default value");
    }

    [TestMethod]
    public void GenerationModeMetadataLeavesTheGeneralPath()
    {
        Assert.IsNull(Configured(GeneratedMetadataOnlyContext.Default.GeneratedWriteModel).ObjectWriter);
        Assert.IsNull(Configured(GeneratedMixedModeContext.Default.GeneratedWriteModel).ObjectWriter, "the root's own GenerationMode");
        Assert.IsNotNull(Configured(GeneratedMixedModeContext.Default.Person).ObjectWriter, "the context's default");
    }

    [TestMethod]
    public void ContractModifiersStillApply()
    {
        static void Modify(XmlTypeInfo typeInfo)
        {
            if (typeInfo.Type != typeof(GeneratedWriteModel))
            {
                return;
            }

            foreach (XmlPropertyInfo property in typeInfo.Properties)
            {
                switch (property.Name)
                {
                    case "Name":
                        property.Name = "Title";
                        break;
                    case "Count":
                        property.Get = _ => 42; // a replaced accessor: the general path
                        break;
                    case "Big":
                        property.Kind = XmlPropertyKind.Attribute;
                        break;
                }
            }

            typeInfo.Properties.Remove(typeInfo.Properties.First(p => p.Name == "Ratio"));
        }

        var reflection = new XmlSerializerOptions { TypeInfoResolver = new DefaultXmlTypeInfoResolver().WithAddedModifier(Modify) };
        var generated = new XmlSerializerOptions { TypeInfoResolver = new GeneratedWriteContext().WithAddedModifier(Modify) };
        string expected = XmlSerializer.Serialize(Full(), reflection);
        Assert.Contains("<Title>", expected);
        Assert.Contains("<Count>42</Count>", expected);
        Assert.Contains(" Big=\"", expected);
        Assert.DoesNotContain("<Ratio>", expected);
        Assert.AreEqual(expected, XmlSerializer.Serialize(Full(), generated));
    }

    [TestMethod]
    public void ReportsTheMemberPathAsTheGeneralPath()
    {
        var value = new GeneratedWriteNonNullable { Required = null! };
        var options = new XmlSerializerOptions { RespectNullableAnnotations = true };
        XmlException reflection = Assert.ThrowsExactly<XmlException>(() => XmlSerializer.Serialize(value, options));
        XmlException fast = Assert.ThrowsExactly<XmlException>(
            () => XmlSerializer.Serialize(value, new GeneratedWriteContext(new XmlSerializerOptions { RespectNullableAnnotations = true }).GeneratedWriteNonNullable));
        Assert.AreEqual(reflection.Message, fast.Message);
    }
}
