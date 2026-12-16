using System.Diagnostics.CodeAnalysis;
using XmlNext.Text.Xml;
using XmlNext.Text.Xml.Serialization.Metadata;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Tests;

public class NrtModel
{
    private string _title = "";

    public string Name { get; set; } = "";

    public string? Nickname { get; set; }

    [AllowNull]
    public string Title
    {
        get => _title;
        set => _title = value ?? "(none)";
    }
}

public record NrtRecord(string Name, string? Note);

public record CtorRecord(int Id, string Name, int Count = 5);

/// <summary>Covers <see cref="XmlSerializerOptions.RespectNullableAnnotations"/> and <see cref="XmlSerializerOptions.RespectRequiredConstructorParameters"/>.</summary>
[TestClass]
public class NullableAnnotationTests
{
    private const string Xsi = "xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\"";

    private static readonly XmlSerializerOptions s_respect = new() { RespectNullableAnnotations = true };

    [TestMethod]
    public void AnnotationsAreIgnoredByDefault()
    {
        Assert.DoesNotContain("<Name", XmlSerializer.Serialize(new NrtModel { Name = null! }));
        Assert.IsNull(XmlSerializer.Deserialize<NrtModel>($"""<NrtModel><Name xsi:nil="true" {Xsi} /></NrtModel>""")!.Name);
    }

    [TestMethod]
    public void SerializingNullFromANonNullableMemberThrows()
    {
        XmlException ex = Assert.ThrowsExactly<XmlException>(() => XmlSerializer.Serialize(new NrtModel { Name = null! }, s_respect));
        Assert.Contains("Name", ex.Message);

        // Nullable members are fine.
        Assert.Contains("<Name>n</Name>", XmlSerializer.Serialize(new NrtModel { Name = "n" }, s_respect));

        Assert.ThrowsExactly<XmlException>(() => XmlSerializer.Serialize(new NrtRecord(null!, null), s_respect));
    }

    [TestMethod]
    public void DeserializingNilIntoANonNullableMemberThrows()
    {
        Assert.ThrowsExactly<XmlException>(() => XmlSerializer.Deserialize<NrtModel>($"""<NrtModel><Name xsi:nil="true" {Xsi} /></NrtModel>""", s_respect));

        NrtModel model = XmlSerializer.Deserialize<NrtModel>($"""<NrtModel {Xsi}><Nickname xsi:nil="true" /><Title xsi:nil="true" /></NrtModel>""", s_respect)!;
        Assert.IsNull(model.Nickname);
        Assert.AreEqual("(none)", model.Title); // [AllowNull]

        // Constructor parameters (general path).
        Assert.ThrowsExactly<XmlException>(() => XmlSerializer.Deserialize<NrtRecord>($"""<NrtRecord {Xsi}><Name xsi:nil="true" /></NrtRecord>""", s_respect));
        Assert.IsNull(XmlSerializer.Deserialize<NrtRecord>($"""<NrtRecord {Xsi}><Name>n</Name><Note xsi:nil="true" /></NrtRecord>""", s_respect)!.Note);
    }

    [TestMethod]
    public void ContractModifierCanSetNullability()
    {
        var resolver = new DefaultXmlTypeInfoResolver();
        resolver.Modifiers.Add(typeInfo =>
        {
            foreach (XmlPropertyInfo property in typeInfo.Properties)
            {
                if (property.Name == "Nickname")
                {
                    property.IsGetNullable = false;
                    property.IsSetNullable = false;
                }
            }
        });

        var options = new XmlSerializerOptions { TypeInfoResolver = resolver };
        Assert.ThrowsExactly<XmlException>(() => XmlSerializer.Serialize(new NrtModel(), options));
        Assert.ThrowsExactly<XmlException>(() => XmlSerializer.Deserialize<NrtModel>($"""<NrtModel><Nickname xsi:nil="true" {Xsi} /></NrtModel>""", options));
    }

    [TestMethod]
    public void RequiredConstructorParametersMustBePresent()
    {
        var options = new XmlSerializerOptions { RespectRequiredConstructorParameters = true };

        XmlException ex = Assert.ThrowsExactly<XmlException>(() => XmlSerializer.Deserialize<CtorRecord>("<CtorRecord><Id>1</Id></CtorRecord>", options));
        Assert.Contains("Name", ex.Message);

        // A parameter with a default value is optional.
        CtorRecord value = XmlSerializer.Deserialize<CtorRecord>("<CtorRecord><Id>1</Id><Name>n</Name></CtorRecord>", options)!;
        Assert.AreEqual(5, value.Count);

        // Without the option a missing parameter gets its default.
        Assert.IsNull(XmlSerializer.Deserialize<CtorRecord>("<CtorRecord><Id>1</Id></CtorRecord>")!.Name);
    }

    [TestMethod]
    public void OptionsAreCopied()
    {
        var options = new XmlSerializerOptions { RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true };
        var copy = new XmlSerializerOptions(options);
        Assert.IsTrue(copy.RespectNullableAnnotations);
        Assert.IsTrue(copy.RespectRequiredConstructorParameters);
    }
}
