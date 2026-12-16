using XmlNext.Text.Xml.Serialization;
using XmlNext.Text.Xml.Serialization.Metadata;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Tests;

// [XmlSourceGenerationOptions] parity with System.Text.Json's (MaxDepth, indentation, comments, converters) plus the
// reference handler, DOCTYPE handling and namespace prefixes; and [XmlUnmappedMemberHandling] on types.

public class GenOptionsModel
{
    public string? Name { get; set; }

    public GenOptionsInner? Child { get; set; }
}

public class GenOptionsInner
{
    public string? Value { get; set; }
}

[XmlSourceGenerationOptions(
    MaxDepth = 5,
    WriteIndented = true,
    IndentCharacter = '\t',
    IndentSize = 1,
    NewLine = "\n",
    ReadCommentHandling = XmlCommentHandling.Disallow,
    DocumentTypeHandling = XmlDocumentTypeHandling.Skip,
    Converters = new[] { typeof(UpperCaseConverter) },
    ReferenceHandler = XmlKnownReferenceHandler.Preserve,
    NamespacePrefixes = new[] { "o", "urn:o", "xsi", "http://www.w3.org/2001/XMLSchema-instance" })]
[XmlSerializable(typeof(GenOptionsModel))]
internal partial class GenOptionsContext : XmlSerializerContext
{
}

[XmlSourceGenerationOptions(XmlSerializerDefaults.SystemXml, ReferenceHandler = XmlKnownReferenceHandler.IgnoreCycles, NamespacePrefixes = new[] { "", "urn:default" })]
[XmlSerializable(typeof(GenOptionsModel))]
internal partial class GenOptionsPresetContext : XmlSerializerContext
{
}

[XmlUnmappedMemberHandling(XmlUnmappedMemberHandling.Disallow)]
public class UnmappedStrict
{
    public string? A { get; set; }
}

public class UnmappedStrictDerived : UnmappedStrict
{
    public string? B { get; set; }
}

[XmlUnmappedMemberHandling(XmlUnmappedMemberHandling.Skip)]
public class UnmappedLenientDerived : UnmappedStrict
{
}

public class UnmappedPlain
{
    public string? A { get; set; }
}

public class UnmappedHolder
{
    public UnmappedStrict? Strict { get; set; }

    public UnmappedPlain? Plain { get; set; }
}

[XmlSerializable(typeof(UnmappedStrict))]
[XmlSerializable(typeof(UnmappedStrictDerived))]
[XmlSerializable(typeof(UnmappedLenientDerived))]
[XmlSerializable(typeof(UnmappedPlain))]
[XmlSerializable(typeof(UnmappedHolder))]
internal partial class UnmappedContext : XmlSerializerContext
{
}

[XmlSourceGenerationOptions(UnmappedMemberHandling = XmlUnmappedMemberHandling.Disallow)]
[XmlSerializable(typeof(UnmappedLenientDerived))]
[XmlSerializable(typeof(UnmappedPlain))]
internal partial class UnmappedDisallowContext : XmlSerializerContext
{
}

[TestClass]
public class SourceGenerationOptionsTests
{
    [TestMethod]
    public void TheAttributeSetsTheOptions()
    {
        XmlSerializerOptions options = GenOptionsContext.Default.Options;
        Assert.AreEqual(5, options.MaxDepth);
        Assert.IsTrue(options.WriteIndented);
        Assert.AreEqual('\t', options.IndentCharacter);
        Assert.AreEqual(1, options.IndentSize);
        Assert.AreEqual("\n", options.NewLine);
        Assert.AreEqual(XmlCommentHandling.Disallow, options.ReadCommentHandling);
        Assert.AreEqual(XmlDocumentTypeHandling.Skip, options.DocumentTypeHandling);
        Assert.IsInstanceOfType<UpperCaseConverter>(AssertEx.Single(options.Converters));
        Assert.AreSame(XmlReferenceHandler.Preserve, options.ReferenceHandler);
        Assert.IsNotNull(options.Namespaces);
        Assert.AreEqual("o=urn:o xsi=http://www.w3.org/2001/XMLSchema-instance", string.Join(" ", options.Namespaces.Select(n => n.Key + "=" + n.Value)));

        // A context created without options gets its own copy of the same settings.
        var context = new GenOptionsContext();
        Assert.AreNotSame(options, context.Options);
        Assert.AreEqual('\t', context.Options.IndentCharacter);
        Assert.IsInstanceOfType<UpperCaseConverter>(AssertEx.Single(context.Options.Converters));

        // A preset, then the attribute's properties: the preset's prefixes are replaced.
        XmlSerializerOptions preset = GenOptionsPresetContext.Default.Options;
        Assert.IsTrue(preset.SystemXmlRules);
        Assert.AreSame(XmlReferenceHandler.IgnoreCycles, preset.ReferenceHandler);
        Assert.AreEqual("=urn:default", string.Join(" ", preset.Namespaces!.Select(n => n.Key + "=" + n.Value)));
    }

    [TestMethod]
    public void TheOptionsApply()
    {
        var model = new GenOptionsModel { Name = "ann", Child = new GenOptionsInner { Value = "v" } };
        string xml = XmlSerializer.Serialize(model, GenOptionsContext.Default.GenOptionsModel);

        StringAssertContains(xml, "\n\t<Name>ANN</Name>"); // the converter, a tab per level and "\n"
        StringAssertContains(xml, "\n\t\t<Value>V</Value>");
        StringAssertContains(xml, "xmlns:o=\"urn:o\"");
        StringAssertContains(xml, "z:Id=\""); // Preserve
        Assert.IsFalse(xml.Contains('\r'), xml);

        GenOptionsModel? read = XmlSerializer.Deserialize(xml, GenOptionsContext.Default.GenOptionsModel);
        Assert.AreEqual("ann", read!.Name); // the converter reads lower case
        Assert.AreEqual("v", read.Child!.Value);

        // Comments are refused, a DOCTYPE is skipped.
        Assert.ThrowsExactly<XmlException>(() => XmlSerializer.Deserialize("<GenOptionsModel><!-- c --><Name>x</Name></GenOptionsModel>", GenOptionsContext.Default.GenOptionsModel));
        Assert.AreEqual("x", XmlSerializer.Deserialize("<!DOCTYPE GenOptionsModel><GenOptionsModel><Name>X</Name></GenOptionsModel>", GenOptionsContext.Default.GenOptionsModel)!.Name);
    }

    private static void StringAssertContains(string value, string part) => Assert.IsTrue(value.Contains(part, StringComparison.Ordinal), $"'{part}' not in:\n{value}");

    // ------------------------------------------------------------------ [XmlUnmappedMemberHandling]

    private static IEnumerable<(string Name, XmlSerializerOptions Options)> Paths()
    {
        yield return ("reflection", new XmlSerializerOptions());
        yield return ("generated", UnmappedContext.Default.Options);
    }

    [TestMethod]
    public void TypesCanRefuseUnmappedMembers()
    {
        foreach ((string name, XmlSerializerOptions options) in Paths())
        {
            Assert.ThrowsExactly<XmlException>(() => XmlSerializer.Deserialize<UnmappedStrict>("<UnmappedStrict><A>a</A><X/></UnmappedStrict>", options), name);
            Assert.ThrowsExactly<XmlException>(() => XmlSerializer.Deserialize<UnmappedStrict>("<UnmappedStrict bogus=\"1\"><A>a</A></UnmappedStrict>", options), name);
            Assert.ThrowsExactly<XmlException>(() => XmlSerializer.Deserialize<UnmappedStrictDerived>("<UnmappedStrictDerived><X/></UnmappedStrictDerived>", options), $"{name}: inherited");
            Assert.AreEqual("a", XmlSerializer.Deserialize<UnmappedLenientDerived>("<UnmappedLenientDerived><A>a</A><X/></UnmappedLenientDerived>", options)!.A, $"{name}: overridden by the derived type");
            Assert.AreEqual("a", XmlSerializer.Deserialize<UnmappedPlain>("<UnmappedPlain><A>a</A><X/></UnmappedPlain>", options)!.A, $"{name}: no attribute");

            // As a member: the member's type decides.
            Assert.ThrowsExactly<XmlException>(() => XmlSerializer.Deserialize<UnmappedHolder>("<UnmappedHolder><Strict><X/></Strict></UnmappedHolder>", options), $"{name}: member");
            Assert.IsNotNull(XmlSerializer.Deserialize<UnmappedHolder>("<UnmappedHolder><Plain><X/></Plain></UnmappedHolder>", options), $"{name}: member");
        }
    }

    [TestMethod]
    public void TheTypeWinsOverTheOptions()
    {
        foreach ((string name, XmlSerializerOptions options) in new[]
        {
            ("reflection", new XmlSerializerOptions { UnmappedMemberHandling = XmlUnmappedMemberHandling.Disallow }),
            ("generated", UnmappedDisallowContext.Default.Options),
        })
        {
            Assert.AreEqual("a", XmlSerializer.Deserialize<UnmappedLenientDerived>("<UnmappedLenientDerived><A>a</A><X/></UnmappedLenientDerived>", options)!.A, name);
            Assert.ThrowsExactly<XmlException>(() => XmlSerializer.Deserialize<UnmappedPlain>("<UnmappedPlain><A>a</A><X/></UnmappedPlain>", options), name);
        }

        // The contract shows it, and a modifier can still change it.
        XmlTypeInfo strict = new XmlSerializerOptions().GetTypeInfo(typeof(UnmappedStrict));
        Assert.AreEqual(XmlUnmappedMemberHandling.Disallow, strict.UnmappedMemberHandling);
        var modified = new XmlSerializerOptions
        {
            TypeInfoResolver = new DefaultXmlTypeInfoResolver
            {
                Modifiers = { info => { if (info.Type == typeof(UnmappedStrict)) { info.UnmappedMemberHandling = null; } } },
            },
        };
        Assert.AreEqual("a", XmlSerializer.Deserialize<UnmappedStrict>("<UnmappedStrict><A>a</A><X/></UnmappedStrict>", modified)!.A);
    }
}
