using XmlNext.Text.Xml.Tools.Cli;
using System.Xml;
using System.Xml.Schema;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Tools.Tests;

/// <summary>Schema inference from samples (<see cref="XmlSchemaInferrer"/>, <c>dotnet xmlgen infer</c>), then code generation from it.</summary>
[TestClass]
public class SchemaInferenceTests
{
    private const string FirstOrder = """<order xmlns="urn:orders" id="42"><customer>Ann</customer><line><sku>A1</sku><quantity>3</quantity><price>9.5</price></line><line><sku>B2</sku><quantity>300</quantity><price>12.25</price></line><placed>2026-11-27</placed></order>""";

    private const string SecondOrder = """<order xmlns="urn:orders" id="7"><customer>Bo</customer><line><sku>C3</sku><quantity>2</quantity><price>4.75</price></line><note>gift</note></order>""";

    private static string Directory()
    {
        string directory = Path.Combine(Path.GetTempPath(), "xmlgen-tests", Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(directory);
        return directory;
    }

    private static string[] WriteSamples(string directory, params (string Name, string Xml)[] samples)
    {
        foreach ((string name, string xml) in samples)
        {
            File.WriteAllText(Path.Combine(directory, name), xml);
        }

        return samples.Select(s => Path.Combine(directory, s.Name)).ToArray();
    }

    [TestMethod]
    public void InferredSchemasGiveWorkingModels()
    {
        string directory = Directory();
        string[] samples = WriteSamples(directory, ("first.xml", FirstOrder), ("second.xml", SecondOrder));
        XmlSchemaSet schemas = XmlSchemaInferrer.Infer(samples);
        GeneratedCode.ValidateWith(schemas, FirstOrder, "the first sample");
        GeneratedCode.ValidateWith(schemas, SecondOrder, "the second sample");

        string text = GeneratedCode.SchemaText(schemas);
        Assert.Contains("type=\"xs:int\"", text, "quantity (3, 300, 2) and id are widened to xs:int");
        Assert.DoesNotContain("unsignedShort", text);
        Assert.DoesNotContain("unsignedByte", text);

        // Schema → code: the samples round-trip through the generated types. (The file as the CLI writes it: UTF-8; the text
        // above declares utf-16.)
        string file = Path.Combine(directory, "out", "orders.xsd");
        SchemaInference.Run(samples, new XmlSchemaInferrerOptions(), file);
        GeneratedCode generated = GeneratedCode.From(null, false, ("orders.xsd", File.ReadAllText(file), true));
        Assert.Contains("public int Quantity", generated.Code, GeneratedCode.Numbered(generated.Code));
        Assert.Contains("public decimal Price", generated.Code);
        Assert.Contains("DateOnly? Placed", generated.Code, "placed is only in the first sample: optional");
        Assert.Contains("string? Note", generated.Code, "note is only in the second sample: optional");
        generated.RoundTrip("Order", FirstOrder);
        generated.RoundTrip("Order", SecondOrder);
    }

    [TestMethod]
    public void TypesCanBeExactOrStrings()
    {
        string[] samples = WriteSamples(Directory(), ("first.xml", FirstOrder));
        string exact = GeneratedCode.SchemaText(XmlSchemaInferrer.Infer(samples, new XmlSchemaInferrerOptions { WidenTypes = false }));
        Assert.Contains("type=\"xs:unsignedShort\"", exact, "quantity 3 and 300");

        string strings = GeneratedCode.SchemaText(XmlSchemaInferrer.Infer(samples, new XmlSchemaInferrerOptions { InferTypes = false }));
        Assert.DoesNotContain("xs:int", strings);
        Assert.DoesNotContain("xs:decimal", strings);
        Assert.Contains("type=\"xs:string\"", strings);

        // Relaxed: every element (and attribute) optional, not only those a sample lacks.
        static int Optional(string schema) => schema.Split("minOccurs=\"0\"").Length - 1;
        string restricted = GeneratedCode.SchemaText(XmlSchemaInferrer.Infer(samples));
        string relaxed = GeneratedCode.SchemaText(XmlSchemaInferrer.Infer(samples, new XmlSchemaInferrerOptions { RelaxedOccurrence = true }));
        Assert.AreEqual(0, Optional(restricted), restricted);
        Assert.IsGreaterThanOrEqualTo(4, Optional(relaxed), relaxed);
    }

    [TestMethod]
    public void BadSamplesAreReported()
    {
        string directory = Directory();
        string[] samples = WriteSamples(directory, ("broken.xml", "<order><line></order>"));
        XmlCodeGenerationException broken = Assert.ThrowsExactly<XmlCodeGenerationException>(() => XmlSchemaInferrer.Infer(samples));
        Assert.Contains("broken.xml(1,", broken.Message);

        string[] dtd = WriteSamples(directory, ("dtd.xml", "<!DOCTYPE order [<!ENTITY e \"x\">]><order>&e;</order>"));
        Assert.ThrowsExactly<XmlCodeGenerationException>(() => XmlSchemaInferrer.Infer(dtd), "DTDs are not processed");
        Assert.ThrowsExactly<XmlCodeGenerationException>(() => XmlSchemaInferrer.Infer([Path.Combine(directory, "missing.xml")]));
        Assert.ThrowsExactly<XmlCodeGenerationException>(() => XmlSchemaInferrer.Infer([]));
    }

    [TestMethod]
    public void CommandLineWritesOneFilePerNamespace()
    {
        string directory = Directory();
        const string Shelf = """<shelf xmlns="urn:shelf" xmlns:c="urn:catalog"><c:item code="X1"><c:title>T</c:title></c:item><label>L</label></shelf>""";
        string[] samples = WriteSamples(directory, ("shelf.xml", Shelf));
        string output = Path.Combine(directory, "schemas");
        List<string> files = SchemaInference.Run(samples, new XmlSchemaInferrerOptions(), output);
        CollectionAssert.AreEquivalent(new[] { "catalog.xsd", "shelf.xsd" }, files.Select(Path.GetFileName).ToArray());

        var schemas = new XmlSchemaSet { XmlResolver = new XmlUrlResolver() };
        schemas.Add(null, Path.Combine(output, "shelf.xsd")); // imports catalog.xsd
        schemas.Compile();
        GeneratedCode.ValidateWith(schemas, Shelf, "the sample, against the written files");

        // No namespace: named after the first sample; a single schema can go to a file.
        string[] plain = WriteSamples(directory, ("orders.xml", "<orders><order id=\"1\"/></orders>"));
        CollectionAssert.AreEqual(new[] { "orders.xsd" }, SchemaInference.Run(plain, new XmlSchemaInferrerOptions(), output).Select(Path.GetFileName).ToArray());
        string single = Path.Combine(directory, "one", "mine.xsd");
        Assert.HasCount(1, SchemaInference.Run(plain, new XmlSchemaInferrerOptions(), single));
        Assert.IsTrue(File.Exists(single));
    }
}
