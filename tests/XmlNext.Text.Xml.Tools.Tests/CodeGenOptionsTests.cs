using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Tools.Tests;

/// <summary>dotnet-xmlgen's collection types, namespace mappings and referenced types (as dotnet-svcutil's -ct, -n and -r).</summary>
[TestClass]
public class CodeGenOptionsTests
{
    private const string Orders = """
        <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema" targetNamespace="urn:a" xmlns="urn:a" xmlns:b="urn:b" elementFormDefault="qualified">
          <xs:import namespace="urn:b" schemaLocation="common.xsd"/>
          <xs:element name="order" type="Order"/>
          <xs:complexType name="Order">
            <xs:sequence>
              <xs:element name="shipTo" type="b:Address"/>
              <xs:element name="line" type="Line" maxOccurs="unbounded"/>
              <xs:element name="color" type="b:Color" minOccurs="0" default="red"/>
            </xs:sequence>
          </xs:complexType>
          <xs:complexType name="Line">
            <xs:sequence><xs:element name="sku" type="xs:string"/></xs:sequence>
          </xs:complexType>
        </xs:schema>
        """;

    private const string Common = """
        <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema" targetNamespace="urn:b" xmlns="urn:b" elementFormDefault="qualified">
          <xs:complexType name="Address">
            <xs:sequence><xs:element name="street" type="xs:string"/></xs:sequence>
          </xs:complexType>
          <xs:simpleType name="Color">
            <xs:restriction base="xs:string"><xs:enumeration value="red"/><xs:enumeration value="blue"/></xs:restriction>
          </xs:simpleType>
        </xs:schema>
        """;

    private const string Document =
        "<order xmlns=\"urn:a\" xmlns:b=\"urn:b\"><shipTo><b:street>Main</b:street></shipTo><line><sku>x</sku></line><line><sku>y</sku></line><color>blue</color></order>";

    private static GeneratedCode Generate(XmlCodeGeneratorOptions options, bool sourceGenerator = false) =>
        GeneratedCode.From(options, sourceGenerator, ("orders.xsd", Orders, true), ("common.xsd", Common, false));

    [TestMethod]
    [DataRow(XmlCollectionType.Array, "public Line[] Line { get; set; } = [];")]
    [DataRow(XmlCollectionType.Collection, "public Collection<Line> Line { get; set; } = [];")]
    [DataRow(XmlCollectionType.ObservableCollection, "public ObservableCollection<Line> Line { get; set; } = [];")]
    [DataRow(XmlCollectionType.List, "public List<Line> Line { get; set; } = [];")]
    public void CollectionTypes(XmlCollectionType collection, string expected)
    {
        GeneratedCode code = Generate(new XmlCodeGeneratorOptions { Namespace = "Collections" + collection, GenerateContext = false, CollectionType = collection });
        StringAssert.Contains(code.Code, expected);
        if (collection is XmlCollectionType.Collection or XmlCollectionType.ObservableCollection)
        {
            StringAssert.Contains(code.Code, "using System.Collections.ObjectModel;");
        }

        code.RoundTrip("Order", Document);
    }

    [TestMethod]
    public void NamespaceMappingsPlaceTypesByXmlNamespace()
    {
        var options = new XmlCodeGeneratorOptions { Namespace = "Shop" };
        options.NamespaceMappings["urn:a"] = "Shop.Orders";
        options.NamespaceMappings["urn:b"] = "Shop.Common";
        GeneratedCode code = Generate(options, sourceGenerator: true);

        StringAssert.Contains(code.Code, "namespace Shop.Orders\n{");
        StringAssert.Contains(code.Code, "namespace Shop.Common\n{");
        StringAssert.Contains(code.Code, "using Shop.Common;");
        Assert.AreEqual("Shop.Orders", code.TypeNamed("Order").Namespace);
        Assert.AreEqual("Shop.Common", code.TypeNamed("Address").Namespace);
        Assert.AreEqual("Shop.Common", code.TypeNamed("Color").Namespace);
        Assert.AreEqual("Shop", code.TypeNamed("ShopXmlContext").Namespace);
        code.RoundTrip("Order", Document);

        // "*" maps every other XML namespace.
        var all = new XmlCodeGeneratorOptions { Namespace = "Shop", GenerateContext = false };
        all.NamespaceMappings["urn:a"] = "Shop.Orders";
        all.NamespaceMappings["*"] = "Shop.Other";
        Assert.AreEqual("Shop.Other", Generate(all).TypeNamed("Address").Namespace);
    }

    [TestMethod]
    public void MappedNamespacesInFilesAndUpdates()
    {
        string directory = Path.Combine(Path.GetTempPath(), "xmlgen-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string orders = Path.Combine(directory, "orders.xsd");
        File.WriteAllText(orders, Orders);
        File.WriteAllText(Path.Combine(directory, "common.xsd"), Common);

        XmlCodeGeneratorOptions Options()
        {
            var options = new XmlCodeGeneratorOptions { Namespace = "Shop" };
            options.NamespaceMappings["urn:a"] = "Shop.Orders";
            options.NamespaceMappings["urn:b"] = "Shop.Common";
            return options;
        }

        // One file per type: each in its namespace.
        string models = Path.Combine(directory, "Models");
        XmlCodeGenerator.GenerateFiles([orders], models, XmlCodeLayout.FilePerType, Options()).Write();
        StringAssert.Contains(File.ReadAllText(Path.Combine(models, "Address.cs")), "namespace Shop.Common;");
        StringAssert.Contains(File.ReadAllText(Path.Combine(models, "Order.cs")), "namespace Shop.Orders;");
        StringAssert.Contains(File.ReadAllText(Path.Combine(models, "Order.cs")), "using Shop.Common;");
        GeneratedCode.FromFiles([orders], Directory.GetFiles(models, "*.cs"), sourceGenerator: true).RoundTrip("Order", Document);
        Assert.IsEmpty(XmlCodeGenerator.GenerateFiles([orders], models, XmlCodeLayout.FilePerType, Options()).Files, "an update with no change writes nothing");

        // One file: a new type of a namespace the file has no types of yet goes into a new block (types generated before
        // stay where they are).
        string single = Path.Combine(directory, "Shop.cs");
        var first = new XmlCodeGeneratorOptions { Namespace = "Shop" };
        first.NamespaceMappings["urn:a"] = "Shop.Orders";
        XmlCodeGenerator.GenerateFiles([orders], single, XmlCodeLayout.SingleFile, first).Write();
        File.WriteAllText(orders, Orders.Replace("<xs:element name=\"color\"", "<xs:element name=\"phone\" type=\"b:Phone\" minOccurs=\"0\"/><xs:element name=\"color\""));
        File.WriteAllText(Path.Combine(directory, "common.xsd"), Common.Replace("</xs:schema>",
            "<xs:complexType name=\"Phone\"><xs:sequence><xs:element name=\"number\" type=\"xs:string\"/></xs:sequence></xs:complexType></xs:schema>"));
        XmlCodeGenerator.GenerateFiles([orders], single, XmlCodeLayout.SingleFile, Options()).Write();
        string text = File.ReadAllText(single);
        StringAssert.Contains(text, "namespace Shop.Common");
        StringAssert.Contains(text, "class Phone");
        GeneratedCode updated = GeneratedCode.FromFiles([orders], [single], sourceGenerator: true);
        Assert.AreEqual("Shop.Common", updated.TypeNamed("Phone").Namespace);
        Assert.AreEqual("Shop", updated.TypeNamed("Address").Namespace, "a type generated before stays in its namespace");
        updated.RoundTrip("Order", Document.Replace("<color>", "<phone><b:number>1</b:number></phone><color>"));
    }

    [TestMethod]
    public void ReferencedTypesAreUsedNotGenerated()
    {
        string directory = Path.Combine(Path.GetTempPath(), "xmlgen-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string library = Path.Combine(directory, "Shared.Models.dll");
        GeneratedCode.EmitLibrary(library, """
            using XmlNext.Text.Xml.Serialization;

            namespace Shared.Models;

            [XmlType("Address", Namespace = "urn:b")]
            public class PostalAddress
            {
                [XmlElement("street")]
                public string Street { get; set; } = "";
            }

            [XmlType("Color", Namespace = "urn:b")]
            public enum Shade
            {
                [XmlEnum("red")] Crimson,
                [XmlEnum("blue")] Navy,
            }
            """);

        var options = new XmlCodeGeneratorOptions { Namespace = "Reuse", GenerateContext = false };
        options.References.Add(library);
        string orders = Path.Combine(directory, "orders.xsd");
        File.WriteAllText(orders, Orders);
        File.WriteAllText(Path.Combine(directory, "common.xsd"), Common);
        XmlCodeGenerationResult result = XmlCodeGenerator.Generate([orders], options);

        Assert.DoesNotContain("class Address", result.Code);
        Assert.DoesNotContain("enum Color", result.Code);
        StringAssert.Contains(result.Code, "public global::Shared.Models.PostalAddress ShipTo { get; set; }");
        StringAssert.Contains(result.Code, "public global::Shared.Models.Shade? Color { get; set; }");
        CollectionAssert.DoesNotContain(result.TypeNames.ToList(), "Address");
        GeneratedCode.Compile([("Reuse.cs", result.Code)], sourceGenerator: false, [library]);

        Assert.ThrowsExactly<XmlCodeGenerationException>(() => XmlCodeGenerator.Generate([orders], new XmlCodeGeneratorOptions { References = { Path.Combine(directory, "missing.dll") } }));
    }

    [TestMethod]
    public void SettingsAndCommandLineCarryTheOptions()
    {
        string directory = Path.Combine(Path.GetTempPath(), "xmlgen-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "shop.xmlgen.json");
        var settings = new XmlCodeGenerationSettings
        {
            Inputs = [Path.Combine(directory, "orders.xsd")],
            CollectionType = "Array",
            NamespaceMappings = new() { ["urn:a"] = "Shop.Orders" },
            References = [Path.Combine(directory, "lib", "Shared.dll")],
        };
        settings.Save(path);
        string json = File.ReadAllText(path);
        StringAssert.Contains(json, "\"lib/Shared.dll\"");

        XmlCodeGenerationSettings loaded = XmlCodeGenerationSettings.Load(path);
        XmlCodeGeneratorOptions options = loaded.ToOptions(new XmlCodeGeneratorOptions());
        Assert.AreEqual(XmlCollectionType.Array, options.CollectionType);
        Assert.AreEqual("Shop.Orders", options.NamespaceMappings["urn:a"]);
        Assert.AreEqual(Path.Combine(directory, "lib", "Shared.dll"), options.References.Single());

        File.WriteAllText(path, """{ "inputs": ["orders.xsd"], "collectionType": "Bag" }""");
        Assert.ThrowsExactly<XmlCodeGenerationException>(() => XmlCodeGenerationSettings.Load(path));
        File.WriteAllText(path, """{ "inputs": ["orders.xsd"], "namespaceMappings": { "urn:a": "not a namespace" } }""");
        Assert.ThrowsExactly<XmlCodeGenerationException>(() => XmlCodeGenerationSettings.Load(path));
    }
}
