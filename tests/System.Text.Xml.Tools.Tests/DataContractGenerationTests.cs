using System.Runtime.Serialization;
using System.Text.RegularExpressions;
using System.Text.Xml.Serialization;
using System.Xml;
using System.Xml.Schema;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace System.Text.Xml.Tools.Tests;

// The data contracts whose schemas (exported by DataContractSerializer's XsdDataContractExporter) are imported.

[DataContract(Name = "Order", Namespace = "urn:dc-orders")]
public class DcgOrder
{
    [DataMember(Order = 1, IsRequired = true)]
    public int Id { get; set; }

    [DataMember(Order = 2)]
    public string? Customer { get; set; }

    [DataMember(Order = 3)]
    public List<DcgLine>? Lines { get; set; }

    [DataMember(Order = 4)]
    public DcgStatus Status { get; set; }

    [DataMember(Order = 6)]
    public DcgShape? Shape { get; set; }

    [DataMember(Order = 7)]
    public Guid Reference { get; set; }

    [DataMember(Order = 8)]
    public DateTime Placed { get; set; }

    [DataMember(Order = 9)]
    public TimeSpan Window { get; set; }

    [DataMember(Order = 10)]
    public byte[]? Data { get; set; }

    [DataMember(Order = 11)]
    public decimal? Discount { get; set; }

    [DataMember(Order = 12)]
    public DcgOptions Options { get; set; }

    [DataMember(Order = 13)]
    public DateTimeOffset Changed { get; set; }

    [DataMember(Order = 14)]
    public char Grade { get; set; }

    [DataMember(Order = 15)]
    public DcgTags? Tags { get; set; }
}

[DataContract(Name = "Line", Namespace = "urn:dc-orders")]
public class DcgLine
{
    [DataMember]
    public string? Sku { get; set; }

    [DataMember]
    public decimal Price { get; set; }
}

[DataContract(Name = "Shape", Namespace = "urn:dc-shapes")]
[KnownType(typeof(DcgCircle))]
public class DcgShape
{
    [DataMember]
    public string? Id { get; set; }
}

[DataContract(Name = "Circle", Namespace = "urn:dc-shapes")]
public class DcgCircle : DcgShape
{
    [DataMember]
    public double Radius { get; set; }
}

[DataContract(Name = "Status", Namespace = "urn:dc-orders")]
public enum DcgStatus
{
    [EnumMember(Value = "open")]
    Open,

    [EnumMember(Value = "closed")]
    Closed,
}

[Flags]
[DataContract(Name = "Options", Namespace = "urn:dc-orders")]
public enum DcgOptions
{
    [EnumMember]
    None = 0,

    [EnumMember]
    Gift = 1,

    [EnumMember]
    Express = 2,
}

[CollectionDataContract(Name = "Tags", Namespace = "urn:dc-orders", ItemName = "tag")]
public class DcgTags : List<string>
{
}

[DataContract(Name = "Inventory", Namespace = "urn:dc-inv")]
public class DcgInventory
{
    [DataMember]
    public Dictionary<string, int>? Counts { get; set; }
}

/// <summary>
/// <c>dotnet xmlgen --data-contract</c>: [DataContract] types from data contract schemas (.NET's XsdDataContractImporter),
/// compared with DataContractSerializer on the original types: both serializers read what the other writes.
/// </summary>
[TestClass]
public class DataContractGenerationTests
{
    private static XmlCodeGeneratorOptions Options(bool context = true) =>
        new() { Namespace = "Dcg.Test" + Guid.NewGuid().ToString("N").Substring(0, 8), DataContract = true, GenerateContext = context };

    /// <summary>The schemas of <see cref="DcgOrder"/>, one file per namespace (all inputs: the imports have no locations).</summary>
    private static (string Name, string Content, bool Input)[] OrderSchemas()
    {
        var exporter = new XsdDataContractExporter();
        exporter.Export(typeof(DcgOrder));
        var files = new List<(string, string, bool)>();
        int i = 0;
        foreach (XmlSchema schema in exporter.Schemas.Schemas())
        {
            var text = new Utf8StringWriter(); // the files are written as UTF-8, so the declaration must say so
            schema.Write(text);
            files.Add(($"schema{i++}.xsd", text.ToString(), true));
        }

        return [.. files];
    }

    private sealed class Utf8StringWriter : StringWriter
    {
        public override Encoding Encoding => Encoding.UTF8;
    }

    private static DcgOrder Sample() => new()
    {
        Id = 7,
        Customer = "Contoso",
        Lines = [new DcgLine { Sku = "A-1", Price = 9.5m }, new DcgLine { Sku = null, Price = 20m }],
        Status = DcgStatus.Closed,
        Shape = new DcgCircle { Id = "c", Radius = 2.5 },
        Reference = new Guid("6f9619ff-8b86-d011-b42d-00c04fc964ff"),
        Placed = new DateTime(2026, 11, 22, 10, 30, 0, DateTimeKind.Utc),
        Window = TimeSpan.FromMinutes(90),
        Data = [1, 2, 3],
        Discount = null,
        Options = DcgOptions.Gift | DcgOptions.Express,
        Changed = new DateTimeOffset(2026, 11, 22, 8, 0, 0, TimeSpan.FromHours(-5)),
        Grade = 'A',
        Tags = ["x", "y"],
    };

    private static string WriteWithDataContractSerializer(object value, Type type)
    {
        var text = new StringWriter();
        using (var writer = XmlWriter.Create(text, new XmlWriterSettings { OmitXmlDeclaration = true }))
        {
            new DataContractSerializer(type).WriteObject(writer, value);
        }

        return text.ToString();
    }

    private static object ReadWithDataContractSerializer(string xml, Type type)
    {
        using var reader = XmlReader.Create(new StringReader(xml));
        return new DataContractSerializer(type).ReadObject(reader)!;
    }

    [TestMethod]
    public void DataContractSchemasGiveDataContracts()
    {
        GeneratedCode generated = GeneratedCode.From(Options(context: false), false, OrderSchemas());
        string code = generated.Code;
        Assert.DoesNotContain("not data contracts", string.Join("\n", generated.Result.Warnings));
        Assert.Contains("using System.Runtime.Serialization;", code);
        Assert.Contains("[DataContract(Name = \"Order\", Namespace = \"urn:dc-orders\"", code);
        Assert.Contains("[DataMember(Name = \"Id\"", code, "names are explicit");
        Assert.Contains("IsRequired = true", code);
        Assert.Contains("public List<Line>? Lines { get; set; }", code, "collections with the default names are List<T>");
        Assert.Contains("[CollectionDataContract(", code);
        Assert.Contains("ItemName = \"tag\"", code);
        Assert.Contains("class Tags : List<string>", code, "other collections derive from List<T>");
        Assert.Contains("[KnownType(typeof(Circle))]", code);
        Assert.Contains("class Circle : Shape", code);
        Assert.Contains("public DateTimeOffset Changed { get; set; }", code);
        Assert.Contains("public decimal? Discount { get; set; }", code);
        Assert.Contains("public char Grade { get; set; }", code);
        Assert.Contains("[EnumMember(Value = \"closed\")]", code);
        Assert.Contains("[Flags]", code);
        Assert.Contains("Express = 2,", code);
        Assert.DoesNotContain("ExtensionData", code, "System.Text.Xml does not keep unknown members");
        Assert.DoesNotContain("[XmlElement", code);
        Assert.DoesNotContain("GeneratedCode(\"System.Runtime.Serialization\"", code);
    }

    [TestMethod]
    public void DataContractSerializerAndSystemTextXmlAgree()
    {
        GeneratedCode generated = GeneratedCode.From(Options(context: false), false, OrderSchemas());
        Type type = generated.TypeNamed("Order");
        string original = WriteWithDataContractSerializer(Sample(), typeof(DcgOrder));
        generated.Validate(original);

        // System.Text.Xml reads DataContractSerializer's document into the generated type and writes it back.
        object fromSystemTextXml = XmlSerializer.Deserialize(original, type) ?? throw new AssertFailedException("Deserialized null.");
        string written = XmlSerializer.Serialize(fromSystemTextXml, type);
        GeneratedCode.AssertEquivalent(original, written);

        // DataContractSerializer on the generated type: the same document, and it reads what System.Text.Xml wrote.
        object fromDataContractSerializer = ReadWithDataContractSerializer(original, type);
        GeneratedCode.AssertEquivalent(original, WriteWithDataContractSerializer(fromDataContractSerializer, type));
        GeneratedCode.AssertEquivalent(original, WriteWithDataContractSerializer(ReadWithDataContractSerializer(written, type), type));

        // And the original types read it.
        DcgOrder back = (DcgOrder)ReadWithDataContractSerializer(written, typeof(DcgOrder));
        Assert.AreEqual("Contoso", back.Customer);
        Assert.AreEqual(DcgOptions.Gift | DcgOptions.Express, back.Options);
        Assert.AreEqual(2.5, ((DcgCircle)back.Shape!).Radius);
        Assert.AreEqual(Sample().Changed, back.Changed);
    }

    [TestMethod]
    public void GeneratedContextsGiveTheSameXml()
    {
        GeneratedCode generated = GeneratedCode.From(Options(), true, OrderSchemas());
        Type type = generated.TypeNamed("Order");
        Type contextType = generated.Assembly.GetTypes().Single(t => t.IsSubclassOf(typeof(XmlSerializerContext)));
        var context = (XmlSerializerContext)contextType.GetProperty("Default")!.GetValue(null)!;
        string original = WriteWithDataContractSerializer(Sample(), typeof(DcgOrder));

        object value = XmlSerializer.Deserialize(original, type, context) ?? throw new AssertFailedException("Deserialized null.");
        GeneratedCode.AssertEquivalent(original, XmlSerializer.Serialize(value, type, context));
        Assert.AreEqual(XmlSerializer.Serialize(XmlSerializer.Deserialize(original, type)!, type), XmlSerializer.Serialize(value, type, context), "generated == reflection");
    }

    // A dictionary as .NET Framework's DataContractSerializer exports it (what WCF services publish): an anonymous
    // KeyValueOf type in the Arrays namespace, marked IsDictionary.
    private const string InventorySchema = """
        <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema" xmlns:tns="urn:dc-inv" xmlns:q1="http://schemas.microsoft.com/2003/10/Serialization/Arrays"
                   targetNamespace="urn:dc-inv" elementFormDefault="qualified">
          <xs:import namespace="http://schemas.microsoft.com/2003/10/Serialization/Arrays"/>
          <xs:complexType name="Inventory">
            <xs:sequence>
              <xs:element minOccurs="0" name="Counts" nillable="true" type="q1:ArrayOfKeyValueOfstringint"/>
            </xs:sequence>
          </xs:complexType>
          <xs:element name="Inventory" nillable="true" type="tns:Inventory"/>
        </xs:schema>
        """;

    private const string ArraysSchema = """
        <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema" xmlns:tns="http://schemas.microsoft.com/2003/10/Serialization/Arrays"
                   targetNamespace="http://schemas.microsoft.com/2003/10/Serialization/Arrays" elementFormDefault="qualified">
          <xs:complexType name="ArrayOfKeyValueOfstringint">
            <xs:annotation>
              <xs:appinfo><IsDictionary xmlns="http://schemas.microsoft.com/2003/10/Serialization/">true</IsDictionary></xs:appinfo>
            </xs:annotation>
            <xs:sequence>
              <xs:element minOccurs="0" maxOccurs="unbounded" name="KeyValueOfstringint">
                <xs:complexType>
                  <xs:sequence>
                    <xs:element name="Key" nillable="true" type="xs:string"/>
                    <xs:element name="Value" type="xs:int"/>
                  </xs:sequence>
                </xs:complexType>
              </xs:element>
            </xs:sequence>
          </xs:complexType>
          <xs:element name="ArrayOfKeyValueOfstringint" nillable="true" type="tns:ArrayOfKeyValueOfstringint"/>
        </xs:schema>
        """;

    [TestMethod]
    public void DictionariesAreDictionaries()
    {
        GeneratedCode generated = GeneratedCode.From(Options(context: false), false, ("inventory.xsd", InventorySchema, true), ("arrays.xsd", ArraysSchema, true));
        string warnings = string.Join("\n", generated.Result.Warnings);
        if (Environment.Version.Major < 11)
        {
            // .NET 10's importer (the runtime's DataContractSerializer) rejects them: the usual types, and a warning that says why.
            Assert.Contains("XmlSerializer-style types were generated instead", warnings);
            Assert.Contains("run dotnet-xmlgen on .NET 11", warnings);
            Assert.DoesNotContain("[DataContract", generated.Code);
            return;
        }

        Assert.DoesNotContain("not data contracts", warnings);
        Assert.Contains("Dictionary<string, int>", generated.Code, "a Dictionary member, or a collection data contract that derives from Dictionary");

        Type type = generated.TypeNamed("Inventory");
        string original = WriteWithDataContractSerializer(new DcgInventory { Counts = new() { ["one"] = 1, ["two"] = 2 } }, typeof(DcgInventory));
        object value = XmlSerializer.Deserialize(original, type) ?? throw new AssertFailedException("Deserialized null.");
        string written = XmlSerializer.Serialize(value, type);
        GeneratedCode.AssertEquivalent(original, written);
        GeneratedCode.AssertEquivalent(original, WriteWithDataContractSerializer(ReadWithDataContractSerializer(original, type), type));
        Assert.AreEqual(2, ((DcgInventory)ReadWithDataContractSerializer(written, typeof(DcgInventory))).Counts!["two"]);
    }

    [TestMethod]
    public void OtherSchemasFallBackToXmlSerializerTypes()
    {
        const string schema = """
            <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema" targetNamespace="urn:a" xmlns="urn:a" elementFormDefault="qualified">
              <xs:element name="item">
                <xs:complexType>
                  <xs:sequence><xs:element name="name" type="xs:string"/></xs:sequence>
                  <xs:attribute name="id" type="xs:int"/>
                </xs:complexType>
              </xs:element>
            </xs:schema>
            """;
        GeneratedCode generated = GeneratedCode.From(Options(context: false), false, ("a.xsd", schema, true));
        Assert.Contains("XmlSerializer-style types were generated instead", string.Join("\n", generated.Result.Warnings));
        Assert.DoesNotContain("[DataContract", generated.Code);
        Assert.Contains("[XmlAttribute(\"id\")]", generated.Code);
        generated.RoundTrip("Item", """<item xmlns="urn:a" id="1"><name>n</name></item>""");
    }

    [TestMethod]
    public void UpdatesKeepRenamesAndAreStable()
    {
        string directory = Path.Combine(Path.GetTempPath(), "xmlgen-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var schemaPaths = new List<string>();
        foreach ((string name, string content, _) in OrderSchemas())
        {
            string path = Path.Combine(directory, name);
            File.WriteAllText(path, content);
            schemaPaths.Add(path);
        }

        string models = Path.Combine(directory, "Models");
        XmlCodeGeneratorOptions options = Options(context: false);
        options.ToolVersion = "1.0.0";
        XmlCodeGenerator.GenerateFiles(schemaPaths, models, XmlCodeLayout.FilePerType, options).Write();

        // Renames in the code (a member and an enum value), then the same schemas again.
        string order = Path.Combine(models, "Order.cs");
        File.WriteAllText(order, File.ReadAllText(order).Replace("public string? Customer {", "public string? CustomerName {"));
        string status = Path.Combine(models, "Status.cs");
        string statusText = File.ReadAllText(status);
        Assert.Contains("    closed = 1,", statusText, "the importer's C# names are the XML values");
        File.WriteAllText(status, statusText.Replace("    closed = 1,", "    Closed = 1,"));
        XmlCodeUpdateResult update = XmlCodeGenerator.GenerateFiles(schemaPaths, models, XmlCodeLayout.FilePerType, options);
        Assert.IsEmpty(update.Changes, string.Join("\n", update.Changes));
        update.Write();

        string updated = File.ReadAllText(order);
        Assert.Contains("public string? CustomerName {", updated);
        Assert.DoesNotContain("public string? Customer {", updated);
        Assert.DoesNotContain("[Obsolete(", updated);
        string updatedStatus = File.ReadAllText(status);
        Assert.Contains("    Closed = 1,", updatedStatus, "the renamed enum value keeps its name ([EnumMember(Value)] is its key)");
        Assert.DoesNotContain("[Obsolete(", updatedStatus);
        Assert.Contains("class Tags : List<string>", File.ReadAllText(Path.Combine(models, "Tags.cs")), "a collection's base is not repeated");
        Assert.AreEqual(1, Regex.Matches(File.ReadAllText(Path.Combine(models, "Options.cs")), @"\[Flags\]").Count, "[Flags] is not repeated");

        // The renamed member still reads the document.
        GeneratedCode code = GeneratedCode.FromFiles([.. schemaPaths], Directory.GetFiles(models, "*.cs"));
        object value = XmlSerializer.Deserialize(WriteWithDataContractSerializer(Sample(), typeof(DcgOrder)), code.TypeNamed("Order"))!;
        Assert.AreEqual("Contoso", GeneratedCode.Get(value, "CustomerName"));
    }

    [TestMethod]
    public void TheOptionIsInSettingsFiles()
    {
        var settings = new XmlCodeGenerationSettings { DataContract = true };
        Assert.IsTrue(settings.ToOptions(new XmlCodeGeneratorOptions()).DataContract);
        Assert.IsTrue(new XmlCodeGenerationSettings().With(settings).DataContract);
    }
}
