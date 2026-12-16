using System.Text.Json;
using XmlNext.Text.Xml.Tools.Cli;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Tools.Tests;

/// <summary>
/// Settings files (<c>*.xmlgen.json</c>): <c>dotnet xmlgen init</c> saves the inputs and options of a generation, and
/// <c>dotnet xmlgen</c> runs them (command-line options override them).
/// </summary>
[TestClass]
public class SettingsFileTests
{
    private const string Schema = """
        <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema" targetNamespace="urn:s" xmlns="urn:s" elementFormDefault="qualified">
          <xs:element name="item" type="Item"/>
          <xs:complexType name="Item">
            <xs:sequence>
              <xs:element name="count" type="xs:integer"/>
              <xs:element name="day" type="xs:date"/>
            </xs:sequence>
          </xs:complexType>
        </xs:schema>
        """;

    private const string Other = """
        <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema" targetNamespace="urn:s" xmlns="urn:s" elementFormDefault="qualified">
          <xs:complexType name="Extra"><xs:sequence><xs:element name="name" type="xs:string"/></xs:sequence></xs:complexType>
        </xs:schema>
        """;

    private static string NewDirectory()
    {
        string directory = Path.Combine(Path.GetTempPath(), "xmlgen-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }

    /// <summary>Runs the command line in <paramref name="directory"/>; returns the exit code and what it printed.</summary>
    private static (int Exit, string Output) Cli(string directory, params string[] args)
    {
        TextWriter output = Console.Out;
        TextWriter error = Console.Error;
        string current = Directory.GetCurrentDirectory();
        var writer = new StringWriter();
        try
        {
            Console.SetOut(writer);
            Console.SetError(writer);
            Directory.SetCurrentDirectory(directory);
            int exit = Program.Main(args);
            return (exit, writer.ToString());
        }
        finally
        {
            Directory.SetCurrentDirectory(current);
            Console.SetOut(output);
            Console.SetError(error);
        }
    }

    [TestMethod]
    public void InitWritesEveryOptionWithRelativePaths()
    {
        string directory = NewDirectory();
        Directory.CreateDirectory(Path.Combine(directory, "Schemas"));
        File.WriteAllText(Path.Combine(directory, "Schemas", "items.xsd"), Schema);

        (int exit, string output) = Cli(directory, "init", "Schemas/items.xsd", "-o", "Models", "-n", "Contoso.Items", "--integer-type", "decimal");
        Assert.AreEqual(0, exit, output);
        string file = Path.Combine(directory, "items.xmlgen.json");
        Assert.IsTrue(File.Exists(file), output);
        Assert.IsFalse(Directory.Exists(Path.Combine(directory, "Models")), "init only writes the settings");

        using JsonDocument json = JsonDocument.Parse(File.ReadAllText(file));
        JsonElement root = json.RootElement;
        Assert.AreEqual("Schemas/items.xsd", root.GetProperty("inputs")[0].GetString());
        Assert.AreEqual("Models", root.GetProperty("output").GetString());
        Assert.AreEqual("per-type", root.GetProperty("layout").GetString());
        Assert.AreEqual("Contoso.Items", root.GetProperty("namespace").GetString());
        Assert.AreEqual("ItemsXmlContext", root.GetProperty("contextName").GetString(), "the defaults are written out");
        Assert.IsTrue(root.GetProperty("generateContext").GetBoolean());
        Assert.IsFalse(root.GetProperty("internal").GetBoolean());
        Assert.AreEqual("decimal", root.GetProperty("integerType").GetString());
        Assert.AreEqual("DateOnly", root.GetProperty("dateType").GetString());
        Assert.AreEqual("DateTime", root.GetProperty("dateTimeType").GetString());

        // Not replaced without --force.
        Assert.AreEqual(2, Cli(directory, "init", "Schemas/items.xsd").Exit);
        Assert.AreEqual(0, Cli(directory, "init", "Schemas/items.xsd", "--force", "-s", "items.xmlgen.json").Exit);
    }

    [TestMethod]
    public void RunningASettingsFileGeneratesAndUpdates()
    {
        string directory = NewDirectory();
        string schemas = Path.Combine(directory, "Schemas");
        Directory.CreateDirectory(schemas);
        File.WriteAllText(Path.Combine(schemas, "items.xsd"), Schema);
        Assert.AreEqual(0, Cli(directory, "init", "Schemas", "-o", "Models", "-n", "Contoso.Items", "--integer-type", "decimal", "--no-context", "-s", "config/items.xmlgen.json").Exit);

        Assert.Contains("\"../Models\"", File.ReadAllText(Path.Combine(directory, "config", "items.xmlgen.json")), "relative to the settings file");

        // From another directory: the paths are the settings file's.
        string elsewhere = NewDirectory();
        (int exit, string output) = Cli(elsewhere, Path.Combine(directory, "config", "items.xmlgen.json"));
        Assert.AreEqual(0, exit, output);
        string item = File.ReadAllText(Path.Combine(directory, "Models", "Item.cs"));
        Assert.Contains("namespace Contoso.Items;", item);
        Assert.Contains("public decimal Count {", item, "the saved --integer-type");
        Assert.IsFalse(File.Exists(Path.Combine(directory, "Models", "ItemsXmlContext.cs")), "the saved --no-context");

        // A directory input picks up new schemas; a run updates what is there.
        File.WriteAllText(Path.Combine(schemas, "extra.xsd"), Other);
        (exit, output) = Cli(Path.Combine(directory, "config"), "--settings", "items.xmlgen.json");
        Assert.AreEqual(0, exit, output);
        Assert.Contains("Updated", output);
        Assert.IsTrue(File.Exists(Path.Combine(directory, "Models", "Extra.cs")));

        // Command-line options override the file's.
        (exit, output) = Cli(Path.Combine(directory, "config"), "items.xmlgen.json", "--date-type", "DateTime");
        Assert.AreEqual(0, exit, output);
        Assert.Contains("public DateTime Day {", File.ReadAllText(Path.Combine(directory, "Models", "Item.cs")), "a changed schema type is applied");
    }

    [TestMethod]
    public void WithoutArgumentsEverySettingsFileOfTheDirectoryRuns()
    {
        string directory = NewDirectory();
        File.WriteAllText(Path.Combine(directory, "a.xsd"), Schema);
        File.WriteAllText(Path.Combine(directory, "b.xsd"), Other);
        Assert.AreEqual(0, Cli(directory, "init", "a.xsd", "-n", "A").Exit);
        Assert.AreEqual(0, Cli(directory, "init", "b.xsd", "-n", "B", "-o", "B.cs").Exit);
        CollectionAssert.AreEqual(
            new[] { "a.xmlgen.json", "b.xmlgen.json" },
            Program.FindSettings(directory).Select(Path.GetFileName).ToArray());

        (int exit, string output) = Cli(directory);
        Assert.AreEqual(0, exit, output);
        Assert.Contains("namespace A;", File.ReadAllText(Path.Combine(directory, "a.cs")));
        Assert.Contains("namespace B;", File.ReadAllText(Path.Combine(directory, "B.cs")));

        Assert.AreEqual(2, Cli(NewDirectory()).Exit, "nothing to do is a usage error");
    }

    [TestMethod]
    public void SettingsRoundTripThroughTheApi()
    {
        string directory = NewDirectory();
        string schema = Path.Combine(directory, "items.xsd");
        File.WriteAllText(schema, Schema);
        var settings = new XmlCodeGenerationSettings
        {
            Inputs = [schema, "https://example.com/service?wsdl"],
            Output = Path.Combine(directory, "Generated", "Items.cs"),
            Namespace = "Api.Items",
            DateTimeType = "DateTimeOffset",
            Internal = true,
        };
        string file = Path.Combine(directory, "settings", "items.xmlgen.json");
        settings.Save(file);
        Assert.Contains("\"../items.xsd\"", File.ReadAllText(file));
        Assert.Contains("\"https://example.com/service?wsdl\"", File.ReadAllText(file), "URLs are kept");
        Assert.DoesNotContain("integerType", File.ReadAllText(file), "unset options are left out (Save; init writes them all)");

        XmlCodeGenerationSettings loaded = XmlCodeGenerationSettings.Load(file);
        CollectionAssert.AreEqual(settings.Inputs, loaded.Inputs);
        Assert.AreEqual(settings.Output, loaded.Output);
        Assert.AreEqual(XmlCodeLayout.SingleFile, loaded.ResolveLayout());
        XmlCodeGeneratorOptions options = loaded.ToOptions(new XmlCodeGeneratorOptions());
        Assert.AreEqual("Api.Items", options.Namespace);
        Assert.IsTrue(options.UseDateTimeOffset);
        Assert.IsTrue(options.Internal);
        Assert.AreEqual(XmlIntegerMapping.Int64, options.IntegerType);

        loaded.Inputs.RemoveAt(1);
        XmlCodeUpdateResult result = XmlCodeGenerator.GenerateFiles(loaded);
        result.Write();
        Assert.Contains("internal partial class Item", File.ReadAllText(settings.Output));
    }

    [TestMethod]
    public void InvalidSettingsAreReported()
    {
        string directory = NewDirectory();
        File.WriteAllText(Path.Combine(directory, "items.xsd"), Schema);
        string file = Path.Combine(directory, "items.xmlgen.json");

        File.WriteAllText(file, """
            {
              // comments and trailing commas are fine
              "inputs": ["items.xsd"],
              "namespce": "Typo",
            }
            """);
        var error = Assert.ThrowsExactly<XmlCodeGenerationException>(() => XmlCodeGenerationSettings.Load(file));
        Assert.Contains("namespce", error.Message, "an unknown option is an error");

        File.WriteAllText(file, """{ "inputs": ["items.xsd"], "integerType": "huge" }""");
        error = Assert.ThrowsExactly<XmlCodeGenerationException>(() => XmlCodeGenerationSettings.Load(file));
        Assert.Contains("huge", error.Message);
        Assert.Contains("items.xmlgen.json", error.Message);

        File.WriteAllText(file, """{ "inputs": ["missing.xsd"] }""");
        (int exit, string output) = Cli(directory, "items.xmlgen.json");
        Assert.AreEqual(1, exit);
        Assert.Contains("missing.xsd", output);

        File.WriteAllText(file, """{ "inputs": ["items.xsd"], }""");
        Assert.AreEqual(2, Cli(directory, "items.xmlgen.json", "items.xsd").Exit, "schemas and settings files together");
        Assert.AreEqual(0, Cli(directory, "items.xmlgen.json").Exit);
        Assert.IsTrue(File.Exists(Path.Combine(directory, "items.cs")), "the default output is next to the settings file");
    }

    [TestMethod]
    public void DependenciesAreTheFilesTheCodeComesFrom()
    {
        string directory = NewDirectory();
        string common = Path.Combine(directory, "common");
        Directory.CreateDirectory(common);
        File.WriteAllText(Path.Combine(common, "types.xsd"), """
            <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema" targetNamespace="urn:t" elementFormDefault="qualified">
              <xs:complexType name="Money"><xs:simpleContent><xs:extension base="xs:decimal"/></xs:simpleContent></xs:complexType>
            </xs:schema>
            """);
        File.WriteAllText(Path.Combine(directory, "parts.xsd"), """
            <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema" targetNamespace="urn:o" elementFormDefault="qualified">
              <xs:complexType name="Part"><xs:sequence><xs:element name="sku" type="xs:string"/></xs:sequence></xs:complexType>
            </xs:schema>
            """);
        File.WriteAllText(Path.Combine(directory, "order.xsd"), """
            <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema" xmlns:t="urn:t" xmlns:o="urn:o" targetNamespace="urn:o" elementFormDefault="qualified">
              <xs:import namespace="urn:t" schemaLocation="common/types.xsd"/>
              <xs:include schemaLocation="parts.xsd"/>
              <xs:element name="order">
                <xs:complexType><xs:sequence>
                  <xs:element name="part" type="o:Part"/>
                  <xs:element name="total" type="t:Money"/>
                </xs:sequence></xs:complexType>
              </xs:element>
            </xs:schema>
            """);

        XmlCodeGenerationResult result = XmlCodeGenerator.Generate([Path.Combine(directory, "order.xsd")]);
        CollectionAssert.AreEquivalent(
            new[] { "order.xsd", "parts.xsd", "types.xsd" },
            result.Dependencies.Select(Path.GetFileName).ToArray(),
            "the input, its include and its import");
        Assert.IsTrue(result.Dependencies.All(Path.IsPathRooted));

        // The command line writes them (and the settings files) for MSBuild's incremental build.
        Assert.AreEqual(0, Cli(directory, "init", "order.xsd", "-o", "Order.cs").Exit);
        string deps = Path.Combine(directory, "obj", "order.g.cs.deps");
        (int exit, string output) = Cli(directory, "order.xmlgen.json", "--dependency-file", deps);
        Assert.AreEqual(0, exit, output);
        CollectionAssert.AreEquivalent(
            new[] { "order.xmlgen.json", "order.xsd", "parts.xsd", "types.xsd" },
            File.ReadAllLines(deps).Select(Path.GetFileName).ToArray());

        // Unchanged: the file is left as it was.
        DateTime written = File.GetLastWriteTimeUtc(deps);
        File.SetLastWriteTimeUtc(deps, written.AddHours(-1));
        Assert.AreEqual(0, Cli(directory, "order.xmlgen.json", "--dependency-file", deps).Exit);
        Assert.AreEqual(written.AddHours(-1), File.GetLastWriteTimeUtc(deps));
    }
}
