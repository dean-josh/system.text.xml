using ComponentDescription = System.ComponentModel.DescriptionAttribute;
using System.Reflection;
using XmlNext.Text.Xml.Nodes;
using XmlNext.Text.Xml.Serialization;
using XmlNext.Text.Xml.Serialization.Metadata;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Tests;

public class UnknownHolder
{
    public object? Data { get; set; }
}

public record CtorLabel(int X, [ComponentDescription("why")] string Label = "none")
{
    public string? Extra { get; set; }
}

[XmlSerializable(typeof(UnknownHolder))]
[XmlSerializable(typeof(CtorLabel))]
[XmlSourceGenerationOptions(UnknownTypeHandling = XmlUnknownTypeHandling.XmlNode)]
internal partial class StjMetadataContext : XmlSerializerContext
{
}

/// <summary>JsonUnknownTypeHandling, constructor metadata for modifiers (JsonParameterInfo) and JsonMarshal counterparts.</summary>
[TestClass]
public class StjMetadataTests
{
    private const string Holder = "<UnknownHolder><Data><a x=\"1\">t</a><b /></Data></UnknownHolder>";

    [TestMethod]
    public void UnknownObjectsAreElementsOrNodes()
    {
        object? data = XmlSerializer.Deserialize<UnknownHolder>(Holder)!.Data;
        Assert.IsInstanceOfType<XmlElement>(data);
        Assert.AreEqual(2, ((XmlElement)data).GetElementCount());

        var nodes = new XmlSerializerOptions { UnknownTypeHandling = XmlUnknownTypeHandling.XmlNode };
        UnknownHolder holder = XmlSerializer.Deserialize<UnknownHolder>(Holder, nodes)!;
        Assert.IsInstanceOfType<XmlElementNode>(holder.Data);
        var node = (XmlElementNode)holder.Data;
        Assert.AreEqual("t", node.Element("a")!.Text);
        Assert.AreEqual(Holder, XmlSerializer.Serialize(holder, nodes), "a node is written back as it was read");

        // Primitives with xsi:type are still primitives.
        const string Typed = "<UnknownHolder xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\" xmlns:xsd=\"http://www.w3.org/2001/XMLSchema\"><Data xsi:type=\"xsd:int\">5</Data></UnknownHolder>";
        Assert.AreEqual(5, XmlSerializer.Deserialize<UnknownHolder>(Typed, nodes)!.Data);

        // The option is copied and set by generated options.
        Assert.AreEqual(XmlUnknownTypeHandling.XmlNode, new XmlSerializerOptions(nodes).UnknownTypeHandling);
        Assert.AreEqual(XmlUnknownTypeHandling.XmlNode, StjMetadataContext.Default.Options.UnknownTypeHandling);
        Assert.IsInstanceOfType<XmlElementNode>(XmlSerializer.Deserialize(Holder, StjMetadataContext.Default.UnknownHolder)!.Data);
    }

    [TestMethod]
    public void ModifiersSeeTheConstructorParameters()
    {
        var seen = new Dictionary<string, XmlParameterInfo?>();
        ICustomAttributeProvider? constructor = null;
        var options = new XmlSerializerOptions
        {
            TypeInfoResolver = new DefaultXmlTypeInfoResolver().WithAddedModifier(typeInfo =>
            {
                if (typeInfo.Type == typeof(CtorLabel))
                {
                    constructor = typeInfo.ConstructorAttributeProvider;
                    foreach (XmlPropertyInfo property in typeInfo.Properties)
                    {
                        seen[property.Name] = property.AssociatedParameter;
                    }
                }
            }),
        };

        CtorLabel value = XmlSerializer.Deserialize<CtorLabel>("<CtorLabel><X>3</X></CtorLabel>", options)!;
        Assert.AreEqual(new CtorLabel(3), value);

        Assert.IsInstanceOfType<ConstructorInfo>(constructor);
        Assert.IsNull(seen["Extra"]);
        XmlParameterInfo x = seen["X"]!;
        Assert.AreEqual(0, x.Position);
        Assert.AreEqual("X", x.Name);
        Assert.AreEqual(typeof(int), x.ParameterType);
        Assert.IsFalse(x.HasDefaultValue);
        Assert.AreEqual(typeof(CtorLabel), x.DeclaringType);

        XmlParameterInfo label = seen["Label"]!;
        Assert.AreEqual(1, label.Position);
        Assert.IsTrue(label.HasDefaultValue);
        Assert.AreEqual("none", label.DefaultValue);
        Assert.AreEqual("why", ((ComponentDescription)label.AttributeProvider!.GetCustomAttributes(typeof(ComponentDescription), false)[0]).Description);

        // Generated contracts know the parameters too (without attribute providers).
        XmlTypeInfo generated = StjMetadataContext.Default.CtorLabel;
        XmlParameterInfo generatedLabel = generated.Properties.Single(p => p.Name == "Label").AssociatedParameter!;
        Assert.AreEqual(1, generatedLabel.Position);
        Assert.AreEqual("none", generatedLabel.DefaultValue);
        Assert.IsNull(generatedLabel.AttributeProvider);
        Assert.IsNull(generated.ConstructorAttributeProvider);
    }

    [TestMethod]
    public void RawUtf8IsTheParsedText()
    {
        using XmlDocument document = XmlDocument.Parse("<r xmlns:p=\"urn:p\"><p:item a=\"1\">x &amp; y</p:item></r>");
        XmlElement item = document.RootElement.EnumerateElements().First();
        Assert.AreEqual("<p:item a=\"1\">x &amp; y</p:item>", Encoding.UTF8.GetString(XmlMarshal.GetRawUtf8Xml(item)));
        Assert.AreEqual("p:item", Encoding.UTF8.GetString(XmlMarshal.GetRawUtf8Name(item)));
        Assert.AreEqual(item.GetRawXml(), Encoding.UTF8.GetString(XmlMarshal.GetRawUtf8Xml(item)));
        Assert.ThrowsExactly<InvalidOperationException>(() => XmlMarshal.GetRawUtf8Xml(default));
    }
}
