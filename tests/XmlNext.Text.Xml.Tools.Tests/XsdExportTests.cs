using XmlNext.Text.Xml.Schema;
using XmlNext.Text.Xml.Serialization;
using XmlNext.Text.Xml.Tools.Cli;
using System.Xml;
using System.Xml.Schema;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using XmlQualifiedName = System.Xml.XmlQualifiedName;

namespace XmlNext.Text.Xml.Tools.Tests;

[XmlRoot("catalog", Namespace = "urn:catalog")]
public class ExportCatalog
{
    [XmlAttribute("version")]
    public int Version { get; set; }

    [XmlAttribute("owner")]
    [XmlRequired]
    public string Owner { get; set; } = "";

    [XmlElement("item")]
    public List<ExportItem> Items { get; set; } = [];

    [XmlArray("tags")]
    [XmlArrayItem("tag")]
    public List<string> Tags { get; set; } = [];

    public ExportKind Kind { get; set; }

    public DateOnly? Released { get; set; }

    [XmlElement(IsNullable = true)]
    public string? Note { get; set; }

    [XmlElement("book", typeof(ExportBook))]
    [XmlElement("disc", typeof(ExportDisc))]
    public object? Featured { get; set; }

    [XmlAttribute("codes")]
    public List<int> Codes { get; set; } = [];

    [System.ComponentModel.DefaultValue(ExportKind.Book)]
    [XmlAttribute("defaultKind")]
    public ExportKind DefaultKind { get; set; } = ExportKind.Book;
}

public class ExportItem
{
    [XmlAttribute("sku")]
    public string Sku { get; set; } = "";

    [XmlText]
    public decimal Price { get; set; }
}

[XmlInclude(typeof(ExportBook))]
[XmlInclude(typeof(ExportDisc))]
public abstract class ExportProduct
{
    public string Title { get; set; } = "";
}

public class ExportBook : ExportProduct
{
    public int Pages { get; set; }
}

public class ExportDisc : ExportProduct
{
    public TimeSpan Length { get; set; }
}

public enum ExportKind
{
    Book,
    [XmlEnum("e-book")]
    EBook,
}

[XmlRoot("shelf", Namespace = "urn:shelf")]
[XmlType(Namespace = "urn:shelf")]
public class ExportShelf
{
    public List<ExportProduct> Products { get; set; } = [];

    [XmlElement(Namespace = "urn:catalog")]
    public ExportItem? Highlight { get; set; }

    [XmlAnyElement]
    public List<Nodes.XmlElementNode> Extra { get; set; } = [];
}

/// <summary>
/// XML Schema export (<see cref="XmlSchemaExporter"/>, <c>dotnet xmlgen export</c>): what XmlNext.Text.Xml writes for the
/// types must be valid against the exported schemas. (The import tests also check XSD → code → XSD for every schema.)
/// </summary>
[TestClass]
public class XsdExportTests
{
    private static ExportCatalog Catalog() => new()
    {
        Version = 3,
        Owner = "Contoso",
        Items = [new ExportItem { Sku = "A-1", Price = 9.5m }, new ExportItem { Sku = "B-2", Price = 20m }],
        Tags = ["new", "sale"],
        Kind = ExportKind.EBook,
        Released = new DateOnly(2026, 10, 15),
        Note = null,
        Featured = new ExportBook { Title = "XML", Pages = 300 },
        Codes = [1, 2, 3],
        DefaultKind = ExportKind.EBook,
    };

    [TestMethod]
    public void WrittenXmlIsValidAgainstTheExportedSchema()
    {
        // Separately: ExportProduct has no namespace of its own, so it is in the namespace of each document it is used in.
        XmlSchemaSet schemas = XmlSchemaExporter.GetXmlSchemas(new XmlSerializerOptions(), typeof(ExportCatalog));
        GeneratedCode.ValidateWith(schemas, XmlSerializer.Serialize(Catalog()), "the catalog");
        GeneratedCode.ValidateWith(schemas, XmlSerializer.Serialize(new ExportCatalog { Owner = "o", Featured = new ExportDisc { Title = "D", Length = TimeSpan.FromMinutes(45) } }), "a catalog with a disc");

        var shelf = new ExportShelf
        {
            Products = [new ExportBook { Title = "B", Pages = 1 }, new ExportDisc { Title = "D", Length = TimeSpan.FromSeconds(30) }],
            Highlight = new ExportItem { Sku = "H", Price = 1 },
        };
        GeneratedCode.ValidateWith(XmlSchemaExporter.GetXmlSchemas(new XmlSerializerOptions(), typeof(ExportShelf)), XmlSerializer.Serialize(shelf), "the shelf (xsi:type, another namespace)");
    }

    [TestMethod]
    public void SchemaDescribesTheMembers()
    {
        XmlSchemaSet schemas = XmlSchemaExporter.GetXmlSchemas(new XmlSerializerOptions(), typeof(ExportCatalog));
        var catalogName = new XmlQualifiedName("catalog", "urn:catalog");
        var catalog = (XmlSchemaElement)schemas.GlobalElements[catalogName]!;
        var type = (XmlSchemaComplexType)catalog.ElementSchemaType!;
        Assert.AreEqual(new XmlQualifiedName("ExportCatalog", "urn:catalog"), type.QualifiedName, "a type without a namespace goes where it is used");

        XmlSchemaObjectTable attributes = type.AttributeUses;
        Assert.AreEqual(XmlSchemaUse.Required, ((XmlSchemaAttribute)attributes[new XmlQualifiedName("owner")]!).Use);
        Assert.AreEqual(XmlSchemaUse.Optional, ((XmlSchemaAttribute)attributes[new XmlQualifiedName("version")]!).Use);
        Assert.AreEqual("Book", ((XmlSchemaAttribute)attributes[new XmlQualifiedName("defaultKind")]!).DefaultValue);
        Assert.AreEqual(XmlSchemaDatatypeVariety.List, ((XmlSchemaAttribute)attributes[new XmlQualifiedName("codes")]!).AttributeSchemaType!.Datatype!.Variety);

        var sequence = (XmlSchemaSequence)type.ContentTypeParticle;
        XmlSchemaElement item = sequence.Items.OfType<XmlSchemaElement>().Single(e => e.QualifiedName.Name == "item");
        Assert.AreEqual(decimal.MaxValue, item.MaxOccurs, "an inline collection is a repeated element");
        Assert.AreEqual(0m, item.MinOccurs);
        XmlSchemaElement kind = sequence.Items.OfType<XmlSchemaElement>().Single(e => e.QualifiedName.Name == "Kind");
        Assert.AreEqual(1m, kind.MinOccurs, "a non-nullable value type is always written");
        XmlSchemaElement released = sequence.Items.OfType<XmlSchemaElement>().Single(e => e.QualifiedName.Name == "Released");
        Assert.AreEqual(0m, released.MinOccurs, "a nullable value type is optional");
        XmlSchemaElement note = sequence.Items.OfType<XmlSchemaElement>().Single(e => e.QualifiedName.Name == "Note");
        Assert.IsTrue(note.IsNillable);
        Assert.IsTrue(sequence.Items.OfType<XmlSchemaChoice>().Any(), "two [XmlElement] types are a choice");

        var kindType = (XmlSchemaSimpleType)schemas.GlobalTypes[new XmlQualifiedName("ExportKind", "urn:catalog")]!;
        var facets = ((XmlSchemaSimpleTypeRestriction)kindType.Content!).Facets.OfType<XmlSchemaEnumerationFacet>().Select(f => f.Value).ToArray();
        CollectionAssert.AreEqual(new[] { "Book", "e-book" }, facets);

        var book = (XmlSchemaComplexType)schemas.GlobalTypes[new XmlQualifiedName("ExportBook", "urn:catalog")]!;
        Assert.AreEqual(new XmlQualifiedName("ExportProduct", "urn:catalog"), book.BaseXmlSchemaType!.QualifiedName);
        Assert.IsTrue(((XmlSchemaComplexType)book.BaseXmlSchemaType).IsAbstract);
    }

    [TestMethod]
    public void SourceGeneratedContractsGiveTheSameSchema()
    {
        XmlSchemaSet reflection = XmlSchemaExporter.GetXmlSchemas(new XmlSerializerOptions(), typeof(ExportCatalog));
        XmlSchemaSet generated = XmlSchemaExporter.GetXmlSchemas(ExportContext.Default.ExportCatalog);
        Assert.AreEqual(GeneratedCode.SchemaText(reflection), GeneratedCode.SchemaText(generated));
    }

    [TestMethod]
    public void CommandLineWritesOneFilePerNamespace()
    {
        string directory = Path.Combine(Path.GetTempPath(), "xmlgen-tests", Guid.NewGuid().ToString("N"));
        List<string> files = SchemaExport.Run(typeof(ExportShelf).Assembly.Location, [typeof(ExportShelf).FullName!], null, directory);
        CollectionAssert.AreEquivalent(new[] { "catalog.xsd", "shelf.xsd" }, files.Select(Path.GetFileName).ToArray());

        var schemas = new XmlSchemaSet { XmlResolver = new XmlUrlResolver() };
        schemas.Add(null, Path.Combine(directory, "shelf.xsd")); // imports catalog.xsd
        schemas.Compile();
        var shelf = new ExportShelf { Products = [new ExportBook { Title = "B" }], Highlight = new ExportItem { Sku = "H" } };
        GeneratedCode.ValidateWith(schemas, XmlSerializer.Serialize(shelf), "the shelf, against the written files");

        string single = Path.Combine(directory, "single", "catalog-only.xsd");
        Assert.HasCount(1, SchemaExport.Run(typeof(ExportItem).Assembly.Location, ["ExportProduct"], null, single));
        Assert.IsTrue(File.Exists(single));
    }
}

[XmlSerializable(typeof(ExportCatalog))]
[XmlSerializable(typeof(ExportProduct))] // the base of the choice types: without its contract they are exported flat
internal partial class ExportContext : XmlSerializerContext
{
}
