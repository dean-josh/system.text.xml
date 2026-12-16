using System.Text.RegularExpressions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Tools.Tests;

/// <summary>
/// Updating models generated before (<see cref="XmlCodeGenerator.GenerateFiles"/>, <c>dotnet xmlgen</c> on existing
/// output): what the schema changed is applied, what the code changed is kept, what the schema removed is [Obsolete].
/// </summary>
[TestClass]
public class ModelMergeTests
{
    private const string OrdersV1 = """
        <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema" targetNamespace="urn:orders" xmlns="urn:orders" elementFormDefault="qualified">
          <xs:element name="order" type="Order"/>
          <xs:complexType name="Order">
            <xs:sequence>
              <xs:element name="customer" type="xs:string"/>
              <xs:element name="line" type="LineItem" maxOccurs="unbounded"/>
              <xs:element name="note" type="Note" minOccurs="0"/>
            </xs:sequence>
            <xs:attribute name="id" type="xs:int" use="required"/>
            <xs:attribute name="status" type="Status"/>
          </xs:complexType>
          <xs:complexType name="LineItem">
            <xs:sequence>
              <xs:element name="sku" type="xs:string"/>
              <xs:element name="quantity" type="xs:int" minOccurs="0"/>
              <xs:element name="price" type="xs:decimal"/>
            </xs:sequence>
          </xs:complexType>
          <xs:complexType name="Note">
            <xs:simpleContent><xs:extension base="xs:string"/></xs:simpleContent>
          </xs:complexType>
          <xs:simpleType name="Status">
            <xs:restriction base="xs:string">
              <xs:enumeration value="open"/>
              <xs:enumeration value="closed"/>
            </xs:restriction>
          </xs:simpleType>
        </xs:schema>
        """;

    // An element added (shipTo, of a new type), one removed (note, and its type), a type changed (price), an enum value
    // added (pending) and one removed (closed).
    private const string OrdersV2 = """
        <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema" targetNamespace="urn:orders" xmlns="urn:orders" elementFormDefault="qualified">
          <xs:element name="order" type="Order"/>
          <xs:complexType name="Order">
            <xs:sequence>
              <xs:element name="customer" type="xs:string"/>
              <xs:element name="shipTo" type="Address" minOccurs="0"/>
              <xs:element name="line" type="LineItem" maxOccurs="unbounded"/>
            </xs:sequence>
            <xs:attribute name="id" type="xs:int" use="required"/>
            <xs:attribute name="status" type="Status"/>
          </xs:complexType>
          <xs:complexType name="LineItem">
            <xs:sequence>
              <xs:element name="sku" type="xs:string"/>
              <xs:element name="quantity" type="xs:int" minOccurs="0"/>
              <xs:element name="price" type="xs:double"/>
            </xs:sequence>
          </xs:complexType>
          <xs:complexType name="Address">
            <xs:sequence><xs:element name="street" type="xs:string"/></xs:sequence>
          </xs:complexType>
          <xs:simpleType name="Status">
            <xs:restriction base="xs:string">
              <xs:enumeration value="open"/>
              <xs:enumeration value="pending"/>
            </xs:restriction>
          </xs:simpleType>
        </xs:schema>
        """;

    private const string OrderV2Document = """
        <order xmlns="urn:orders" id="7" status="pending">
          <customer>Contoso</customer>
          <shipTo><street>1 Main St</street></shipTo>
          <line><sku>A-1</sku><quantity>2</quantity><price>9.5</price></line>
          <line><sku>B-2</sku><price>20</price></line>
        </order>
        """;

    private static XmlCodeGeneratorOptions Options(bool context = false) =>
        new() { Namespace = "Merge.Test" + Guid.NewGuid().ToString("N").Substring(0, 8), GenerateContext = context, ToolVersion = "1.0.0" };

    private static string NewDirectory()
    {
        string directory = Path.Combine(Path.GetTempPath(), "xmlgen-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }

    /// <summary>Writes the schema (replacing the previous version) and generates into <paramref name="output"/>.</summary>
    private static XmlCodeUpdateResult Generate(string schemaPath, string schema, string output, XmlCodeLayout layout, XmlCodeGeneratorOptions options, bool overwrite = false)
    {
        File.WriteAllText(schemaPath, schema);
        XmlCodeUpdateResult result = XmlCodeGenerator.GenerateFiles([schemaPath], output, layout, options, overwrite);
        result.Write();
        return result;
    }

    /// <summary>What an IDE rename does: the identifier everywhere in the code (not in strings).</summary>
    private static void RenameEverywhere(string directory, string from, string to)
    {
        foreach (string file in Directory.GetFiles(directory, "*.cs"))
        {
            File.WriteAllText(file, Regex.Replace(File.ReadAllText(file), $"(?<![\"\\w]){Regex.Escape(from)}(?![\"\\w])", to));
        }
    }

    private static void Edit(string file, string from, string to)
    {
        string text = File.ReadAllText(file);
        Assert.Contains(from, text, $"The edit's anchor is not in {Path.GetFileName(file)}:\n{text}");
        File.WriteAllText(file, text.Replace(from, to));
    }

    /// <summary>The text of a member declaration (from its attributes or comments to its end) in a file.</summary>
    private static string Member(string code, string declaration)
    {
        int at = code.IndexOf(declaration, StringComparison.Ordinal);
        Assert.IsGreaterThanOrEqualTo(0, at, $"No '{declaration}' in:\n{code}");
        int start = code.LastIndexOf("\n\n", at, StringComparison.Ordinal);
        int brace = code.LastIndexOf('{', at);
        start = Math.Max(start, brace) + 1;
        int end = code.IndexOf('\n', at);
        return code.Substring(start, end - start);
    }

    private static string[] CodeFiles(string directory) => Directory.GetFiles(directory, "*.cs");

    [TestMethod]
    public void UpdateKeepsTheChangesOfTheCode()
    {
        string directory = NewDirectory();
        string schema = Path.Combine(directory, "orders.xsd");
        string models = Path.Combine(directory, "Models");
        XmlCodeGeneratorOptions options = Options();
        XmlCodeUpdateResult first = Generate(schema, OrdersV1, models, XmlCodeLayout.FilePerType, options);
        Assert.IsFalse(first.Updated);
        CollectionAssert.AreEquivalent(new[] { "Order.cs", "LineItem.cs", "Note.cs", "Status.cs" }, CodeFiles(models).Select(Path.GetFileName).ToArray());
        Assert.IsTrue(File.Exists(Path.Combine(models, "xmlgen.state.json")));

        // The changes of the code: renames (a type, a member), an added method, attribute and comment, a changed type.
        RenameEverywhere(models, "LineItem", "OrderLine");
        Edit(Path.Combine(models, "Order.cs"), "public string Customer {", "public string CustomerName {");
        Edit(Path.Combine(models, "Order.cs"), "    public int Id { get; set; }", "    public int Id { get; set; }\n\n    public int Count() => Line.Count;");
        string lines = Path.Combine(models, "LineItem.cs");
        Edit(lines, "public string Sku {", "[Description(\"The stock keeping unit.\")]\n    public string Sku {");
        Edit(lines, "    [XmlElement(\"price\"", "    /// <summary>The unit price.</summary>\n    [XmlElement(\"price\"");
        Edit(lines, "public int? Quantity {", "public long? Quantity {");
        GeneratedCode.FromFiles([schema], CodeFiles(models)); // still compiles

        XmlCodeUpdateResult update = Generate(schema, OrdersV2, models, XmlCodeLayout.FilePerType, options);
        Assert.IsTrue(update.Updated);
        string changes = string.Join("\n", update.Changes);

        string order = File.ReadAllText(Path.Combine(models, "Order.cs"));
        Assert.Contains("public partial class Order", order);
        Assert.Contains("[XmlElement(\"customer\")]", Member(order, "public string CustomerName {"), "the renamed member keeps its name and mapping");
        Assert.Contains("public int Count() => Line.Count;", order, "added code is kept");
        Assert.Contains("public List<OrderLine> Line {", order, "references use the renamed type");
        string shipTo = Member(order, "public Address? ShipTo {");
        Assert.Contains("[XmlElement(\"shipTo\")]", shipTo);
        Assert.IsLessThan(order.IndexOf("ShipTo {", StringComparison.Ordinal), order.IndexOf("CustomerName {", StringComparison.Ordinal), "a new member goes after its predecessor");
        Assert.IsLessThan(order.IndexOf("Line {", StringComparison.Ordinal), order.IndexOf("ShipTo {", StringComparison.Ordinal));
        string note = Member(order, "public Note? Note {");
        Assert.Contains("[Obsolete(", note);
        Assert.Contains("[XmlIgnore]", note);
        Assert.DoesNotContain("XmlElement", note, "a removed member no longer maps to XML");

        string line = File.ReadAllText(lines);
        Assert.Contains("public partial class OrderLine", line, "the renamed type keeps its name");
        Assert.Contains("[XmlType(\"LineItem\", Namespace = \"urn:orders\")]", line);
        Assert.Contains("[Description(\"The stock keeping unit.\")]", Member(line, "public string Sku {"), "added attributes are kept");
        string price = Member(line, " Price {");
        Assert.Contains("/// <summary>The unit price.</summary>", price, "comments are kept");
        Assert.Contains("public double Price {", price, "the type the schema changed is updated");
        Assert.Contains("public long? Quantity {", line, "the type the code changed is kept");

        Assert.Contains("[Obsolete(", File.ReadAllText(Path.Combine(models, "Note.cs")), "a removed type is obsolete");
        Assert.Contains("public partial class Address", File.ReadAllText(Path.Combine(models, "Address.cs")), "a new type has a file of its own");
        string status = File.ReadAllText(Path.Combine(models, "Status.cs"));
        Assert.Contains("[XmlEnum(\"pending\")]", status);
        Assert.Contains("[Obsolete(", Member(status, "Closed,"));
        Assert.Contains("Added class Address.", changes);
        Assert.Contains("Marked class Note [Obsolete]", changes);

        // The updated models read and write the new documents (and the files compile together without warnings).
        GeneratedCode code = GeneratedCode.FromFiles([schema], CodeFiles(models));
        object value = code.RoundTrip("Order", OrderV2Document);
        Assert.AreEqual("Contoso", GeneratedCode.Get(value, "CustomerName"));
        Assert.AreEqual(2, GeneratedCode.Count(value, "Line"));
        Assert.AreEqual(2L, GeneratedCode.Get(((System.Collections.IList)GeneratedCode.Get(value, "Line")!)[0]!, "Quantity"));

        // Again: nothing to do.
        XmlCodeUpdateResult again = XmlCodeGenerator.GenerateFiles([schema], models, XmlCodeLayout.FilePerType, options);
        Assert.IsEmpty(again.Changes, string.Join("\n", again.Changes));
        Assert.IsEmpty(again.Files, string.Join("\n", again.Files.Select(f => f.Path + ":\n" + f.Content)));
    }

    [TestMethod]
    public void RegeneratingUnchangedSchemasChangesNothing()
    {
        string directory = NewDirectory();
        string schema = Path.Combine(directory, "orders.xsd");
        string file = Path.Combine(directory, "Orders.cs");
        XmlCodeGeneratorOptions options = Options();
        Generate(schema, OrdersV1, file, XmlCodeLayout.SingleFile, options);
        string before = File.ReadAllText(file);

        XmlCodeUpdateResult again = Generate(schema, OrdersV1, file, XmlCodeLayout.SingleFile, options);
        Assert.IsTrue(again.Updated);
        Assert.IsEmpty(again.Changes, string.Join("\n", again.Changes));
        Assert.IsEmpty(again.Files);
        Assert.AreEqual(before, File.ReadAllText(file));
    }

    [TestMethod]
    public void SingleFileUpdateWithChoicesAndAnonymousTypes()
    {
        const string v1 = """
            <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema" targetNamespace="urn:feed" elementFormDefault="qualified">
              <xs:element name="feed">
                <xs:complexType>
                  <xs:sequence>
                    <xs:choice maxOccurs="unbounded">
                      <xs:element name="title" type="xs:string"/>
                      <xs:element name="summary" type="xs:string"/>
                    </xs:choice>
                  </xs:sequence>
                  <xs:attribute name="lang" type="xs:string"/>
                </xs:complexType>
              </xs:element>
            </xs:schema>
            """;
        const string v2 = """
            <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema" targetNamespace="urn:feed" xmlns="urn:feed" elementFormDefault="qualified">
              <xs:element name="feed">
                <xs:complexType>
                  <xs:sequence>
                    <xs:choice maxOccurs="unbounded">
                      <xs:element name="title" type="xs:string"/>
                      <xs:element name="link" type="xs:string"/>
                      <xs:element name="summary" type="xs:string"/>
                    </xs:choice>
                    <xs:element name="author" type="Person" minOccurs="0"/>
                  </xs:sequence>
                  <xs:attribute name="lang" type="xs:string"/>
                  <xs:attribute name="rating" type="xs:int"/>
                </xs:complexType>
              </xs:element>
              <xs:complexType name="Person">
                <xs:sequence><xs:element name="name" type="xs:string"/></xs:sequence>
              </xs:complexType>
            </xs:schema>
            """;

        string directory = NewDirectory();
        string schema = Path.Combine(directory, "feed.xsd");
        string file = Path.Combine(directory, "Feed.cs");
        XmlCodeGeneratorOptions options = Options();
        Generate(schema, v1, file, XmlCodeLayout.SingleFile, options);
        string generated = File.ReadAllText(file);
        Assert.Contains("[XmlChoiceIdentifier(\"ItemsElementName\")]", generated);

        // Renames of the anonymous type, of the choice identifier (and its enum).
        RenameEverywhere(directory, "Feed", "NewsFeed");
        RenameEverywhere(directory, "FeedItemsChoiceType", "EntryKind");
        RenameEverywhere(directory, "ItemsElementName", "Kinds");
        Edit(file, "[XmlChoiceIdentifier(\"ItemsElementName\")]", "[XmlChoiceIdentifier(\"Kinds\")]");
        GeneratedCode.FromFiles([schema], [file]);

        XmlCodeUpdateResult update = Generate(schema, v2, file, XmlCodeLayout.SingleFile, options);
        string code = File.ReadAllText(file);
        Assert.AreEqual(1, Regex.Matches(code, @"partial class NewsFeed\b").Count, code);
        Assert.DoesNotContain("class Feed", code);
        Assert.DoesNotContain("FeedItemsChoiceType", code);
        string items = Member(code, "public List<string> Items {");
        Assert.Contains("[XmlElement(\"link\", typeof(string))]", items);
        Assert.Contains("[XmlChoiceIdentifier(\"Kinds\")]", items, "the choice identifier is the renamed member");
        Assert.Contains("public List<EntryKind> Kinds {", code);
        Assert.Contains("public Person? Author {", code);
        Assert.Contains("public int? Rating {", code);
        Assert.Contains("public partial class Person", code);
        Assert.Contains("Link", Member(code, "    Link,"), "the new option is a value of the renamed enum");
        Assert.IsNotEmpty(update.Changes);

        GeneratedCode compiled = GeneratedCode.FromFiles([schema], [file]);
        object value = compiled.RoundTrip("NewsFeed", """
            <feed xmlns="urn:feed" lang="en" rating="4"><title>T</title><link>L</link><summary>S</summary><author><name>N</name></author></feed>
            """);
        Assert.AreEqual(3, GeneratedCode.Count(value, "Kinds"));

        XmlCodeUpdateResult again = XmlCodeGenerator.GenerateFiles([schema], file, XmlCodeLayout.SingleFile, options);
        Assert.IsEmpty(again.Files, string.Join("\n", again.Changes));
    }

    [TestMethod]
    public void WsdlUpdateAddsOperations()
    {
        const string v1 = """
            <definitions xmlns="http://schemas.xmlsoap.org/wsdl/" xmlns:soap12="http://schemas.xmlsoap.org/wsdl/soap12/"
                xmlns:tns="urn:calc" xmlns:xs="http://www.w3.org/2001/XMLSchema" targetNamespace="urn:calc">
              <types>
                <xs:schema targetNamespace="urn:calc">
                  <xs:complexType name="pair">
                    <xs:sequence><xs:element name="a" type="xs:int"/><xs:element name="b" type="xs:int"/></xs:sequence>
                  </xs:complexType>
                </xs:schema>
              </types>
              <message name="AddRequest"><part name="x" type="xs:int"/><part name="y" type="xs:int"/></message>
              <message name="AddResponse"><part name="sum" type="xs:int"/></message>
              <!--SWAP-MESSAGES-->
              <portType name="Calculator">
                <operation name="Add"><input message="tns:AddRequest"/><output message="tns:AddResponse"/></operation>
                <!--SWAP-OPERATION-->
              </portType>
              <binding name="CalculatorSoap12" type="tns:Calculator">
                <soap12:binding style="rpc" transport="http://schemas.xmlsoap.org/soap/http"/>
                <operation name="Add">
                  <soap12:operation soapAction="urn:calc#Add"/>
                  <input><soap12:body use="literal" namespace="urn:calc"/></input>
                  <output><soap12:body use="literal" namespace="urn:calc"/></output>
                </operation>
                <!--SWAP-BINDING-->
              </binding>
              <service name="CalculatorService">
                <port name="CalculatorPort" binding="tns:CalculatorSoap12"><soap12:address location="http://localhost/calc"/></port>
              </service>
            </definitions>
            """;
        string v2 = v1
            .Replace("<!--SWAP-MESSAGES-->", """<message name="SwapRequest"><part name="p" type="tns:pair"/></message><message name="SwapResponse"><part name="result" type="tns:pair"/></message>""")
            .Replace("<!--SWAP-OPERATION-->", """<operation name="Swap"><input message="tns:SwapRequest"/><output message="tns:SwapResponse"/></operation>""")
            .Replace("<!--SWAP-BINDING-->", """
                <operation name="Swap">
                  <soap12:operation soapAction="urn:calc#Swap"/>
                  <input><soap12:body use="literal" namespace="urn:calc"/></input>
                  <output><soap12:body use="literal" namespace="urn:calc"/></output>
                </operation>
                """)
            .Replace("http://localhost/calc", "https://calc.example.com/");

        string directory = NewDirectory();
        string wsdl = Path.Combine(directory, "calc.wsdl");
        string models = Path.Combine(directory, "Service");
        XmlCodeGeneratorOptions options = Options(context: true);
        Generate(wsdl, v1, models, XmlCodeLayout.FilePerType, options);
        RenameEverywhere(models, "ICalculator", "ICalc");
        RenameEverywhere(models, "AddRequestMessage", "AddInput");
        GeneratedCode.FromFiles([wsdl], CodeFiles(models), sourceGenerator: true);

        XmlCodeUpdateResult update = Generate(wsdl, v2, models, XmlCodeLayout.FilePerType, options);
        string contract = File.ReadAllText(Path.Combine(models, "ICalculator.cs"));
        Assert.Contains("public partial interface ICalc", contract);
        Assert.Contains("AddResponseMessage Add(AddInput request);", contract, "the renamed message is used");
        Assert.Contains("SwapResponseMessage Swap(SwapRequestMessage request);", contract);
        Assert.Contains("Task<SwapResponseMessage> SwapAsync(SwapRequestMessage request);", contract);
        Assert.IsTrue(File.Exists(Path.Combine(models, "SwapRequestMessage.cs")));
        Assert.Contains("\"https://calc.example.com/\"", File.ReadAllText(Path.Combine(models, "CalculatorServiceEndpoints.cs")), "constants follow the WSDL");
        Assert.Contains("Added ICalc.Swap.", string.Join("\n", update.Changes));

        GeneratedCode code = GeneratedCode.FromFiles([wsdl], CodeFiles(models), sourceGenerator: true);
        Assert.IsNotNull(code.TypeNamed("ICalc").GetMethod("SwapAsync"));
        Assert.IsEmpty(XmlCodeGenerator.GenerateFiles([wsdl], models, XmlCodeLayout.FilePerType, options).Files);
    }

    [TestMethod]
    public void UpdateKeepsTheLineEndsOfTheFile()
    {
        string directory = NewDirectory();
        string schema = Path.Combine(directory, "orders.xsd");
        string file = Path.Combine(directory, "Orders.cs");
        XmlCodeGeneratorOptions options = Options();
        Generate(schema, OrdersV1, file, XmlCodeLayout.SingleFile, options);
        File.WriteAllText(file, File.ReadAllText(file).Replace("\n", "\r\n"));

        Generate(schema, OrdersV2, file, XmlCodeLayout.SingleFile, options);
        string code = File.ReadAllText(file);
        Assert.Contains("public Address? ShipTo {", code);
        Assert.Contains("public partial class Address", code);
        Assert.DoesNotContain("\n", code.Replace("\r\n", string.Empty), "every line ends with CRLF");
        GeneratedCode.FromFiles([schema], [file]).RoundTrip("Order", OrderV2Document);
    }

    [TestMethod]
    public void WithoutAStateFileTheTypesOfTheCodeAreKept()
    {
        string directory = NewDirectory();
        string schema = Path.Combine(directory, "orders.xsd");
        string file = Path.Combine(directory, "Orders.cs");
        XmlCodeGeneratorOptions options = Options();
        Generate(schema, OrdersV1, file, XmlCodeLayout.SingleFile, options);
        File.Delete(XmlCodeGenerator.StateFileFor(file, XmlCodeLayout.SingleFile));
        Edit(file, "public int? Quantity {", "public long? Quantity {");

        XmlCodeUpdateResult update = Generate(schema, OrdersV2, file, XmlCodeLayout.SingleFile, options);
        string code = File.ReadAllText(file);
        Assert.Contains("public long? Quantity {", code);
        Assert.Contains("public decimal Price {", code, "without a record, a difference is the code's");
        Assert.IsTrue(update.Warnings.Any(w => w.Contains("Quantity", StringComparison.Ordinal)), string.Join("\n", update.Warnings));
        Assert.IsTrue(File.Exists(XmlCodeGenerator.StateFileFor(file, XmlCodeLayout.SingleFile)), "the update writes the record");
    }

    [TestMethod]
    public void OverwriteRegeneratesFromScratch()
    {
        string directory = NewDirectory();
        string schema = Path.Combine(directory, "orders.xsd");
        string models = Path.Combine(directory, "Models");
        XmlCodeGeneratorOptions options = Options();
        Generate(schema, OrdersV1, models, XmlCodeLayout.FilePerType, options);
        File.WriteAllText(Path.Combine(models, "Extensions.cs"), "namespace Mine; public static class Extensions { }");
        Edit(Path.Combine(models, "Order.cs"), "public string Customer {", "public string CustomerName {");

        XmlCodeUpdateResult result = Generate(schema, OrdersV2, models, XmlCodeLayout.FilePerType, options, overwrite: true);
        Assert.IsFalse(result.Updated);
        CollectionAssert.AreEquivalent(new[] { "Address.cs", "Extensions.cs", "LineItem.cs", "Order.cs", "Status.cs" }, CodeFiles(models).Select(Path.GetFileName).ToArray());
        Assert.Contains("public string Customer {", File.ReadAllText(Path.Combine(models, "Order.cs")));
        Assert.DoesNotContain("<auto-generated>", File.ReadAllText(Path.Combine(models, "Order.cs")));

        options.AutoGenerated = true;
        string obj = Path.Combine(directory, "obj", "orders.g.cs");
        Generate(schema, OrdersV2, obj, XmlCodeLayout.SingleFile, options, overwrite: true);
        Assert.StartsWith("// <auto-generated>", File.ReadAllText(obj));
    }

    [TestMethod]
    public void CommandLineUpdatesInPlace()
    {
        string directory = NewDirectory();
        string schema = Path.Combine(directory, "orders.xsd");
        string models = Path.Combine(directory, "Models");
        File.WriteAllText(schema, OrdersV1);
        TextWriter original = Console.Out;
        try
        {
            var output = new StringWriter();
            Console.SetOut(output);
            Assert.AreEqual(0, Cli.Program.Main([schema, "-o", models, "-n", "Cli.Models", "-q"]));
            Assert.Contains("Wrote 4 types", output.ToString());
            Assert.IsTrue(File.Exists(Path.Combine(models, "Order.cs")));

            File.WriteAllText(schema, OrdersV2);
            output = new StringWriter();
            Console.SetOut(output);
            Assert.AreEqual(0, Cli.Program.Main([schema, "-o", models, "-n", "Cli.Models", "-q"]));
            Assert.Contains("Updated", output.ToString());
            Assert.IsTrue(File.Exists(Path.Combine(models, "Address.cs")));

            output = new StringWriter();
            Console.SetOut(output);
            Assert.AreEqual(0, Cli.Program.Main([schema, "-o", models, "-n", "Cli.Models", "-q"]));
            Assert.Contains("up to date", output.ToString());
        }
        finally
        {
            Console.SetOut(original);
        }
    }
}
