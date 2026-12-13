using System.Text.Xml.Serialization;
using System.Text.Xml.Soap;
using System.Xml;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SystemXmlSerializer = System.Xml.Serialization.XmlSerializer;

namespace System.Text.Xml.Tools.Tests;

/// <summary>
/// <c>dotnet xmlgen --wcf</c>: code for both WCF / System.Xml's XmlSerializer and System.Text.Xml. Both serializers must
/// read the same documents into the same values and write the same XML; the contracts must describe the same service as
/// the System.Text.Xml.Soap ones, and WCF must accept them.
/// </summary>
[TestClass]
public class WcfGenerationTests
{
    private const string Schema = """
        <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema" xmlns="urn:w" targetNamespace="urn:w" elementFormDefault="qualified">
          <xs:element name="order">
            <xs:complexType>
              <xs:sequence>
                <xs:element name="id" type="xs:int"/>
                <xs:element name="quantity" type="xs:int" minOccurs="0"/>
                <xs:element name="placed" type="xs:date"/>
                <xs:element name="due" type="xs:date" minOccurs="0"/>
                <xs:element name="note" type="xs:string" minOccurs="0"/>
                <xs:element name="discount" type="xs:decimal" nillable="true"/>
                <xs:element name="line" type="Line" maxOccurs="unbounded"/>
                <xs:choice maxOccurs="unbounded">
                  <xs:element name="email" type="xs:string"/>
                  <xs:element name="phone" type="xs:string"/>
                </xs:choice>
                <xs:element name="shape" type="Shape" minOccurs="0"/>
                <xs:any namespace="##other" processContents="lax" minOccurs="0" maxOccurs="unbounded"/>
              </xs:sequence>
              <xs:attribute name="priority" type="xs:int"/>
              <xs:attribute name="status" type="Status"/>
              <xs:attribute name="channel" type="xs:string" default="web"/>
              <xs:attribute name="tags" type="IntList"/>
              <xs:attribute name="count" type="xs:integer"/>
            </xs:complexType>
          </xs:element>
          <xs:complexType name="Line">
            <xs:sequence>
              <xs:element name="sku" type="xs:string"/>
              <xs:element name="price" type="xs:decimal"/>
            </xs:sequence>
          </xs:complexType>
          <xs:complexType name="Shape" abstract="true">
            <xs:attribute name="id" type="xs:string"/>
          </xs:complexType>
          <xs:complexType name="Circle">
            <xs:complexContent><xs:extension base="Shape"><xs:attribute name="r" type="xs:double"/></xs:extension></xs:complexContent>
          </xs:complexType>
          <xs:simpleType name="Status">
            <xs:restriction base="xs:string"><xs:enumeration value="open"/><xs:enumeration value="closed"/></xs:restriction>
          </xs:simpleType>
          <xs:simpleType name="IntList"><xs:list itemType="xs:int"/></xs:simpleType>
        </xs:schema>
        """;

    private const string Document = """
        <order xmlns="urn:w" xmlns:x="urn:x" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"
               priority="2" status="closed" tags="1 2 3" count="12345678901">
          <id>1</id>
          <quantity>4</quantity>
          <placed>2026-10-19</placed>
          <note>Leave at the door</note>
          <discount xsi:nil="true"/>
          <line><sku>A-1</sku><price>1.5</price></line>
          <line><sku>B-2</sku><price>20</price></line>
          <email>a@example.com</email>
          <phone>555</phone>
          <shape xsi:type="Circle" id="c" r="2"/>
          <x:extra>e</x:extra>
        </order>
        """;

    private static XmlCodeGeneratorOptions WcfOptions() =>
        new() { Namespace = "Wcf.Test" + Guid.NewGuid().ToString("N").Substring(0, 8), Wcf = true };

    /// <summary>XmlSerializer's output (no declaration, so it compares as an element).</summary>
    private static string WriteWithXmlSerializer(object value)
    {
        var serializer = new SystemXmlSerializer(value.GetType());
        var text = new StringWriter();
        using (var writer = XmlWriter.Create(text, new XmlWriterSettings { OmitXmlDeclaration = true }))
        {
            serializer.Serialize(writer, value);
        }

        return text.ToString();
    }

    [TestMethod]
    public void TypesUseXmlSerializerShapes()
    {
        GeneratedCode generated = GeneratedCode.From(WcfOptions(), false, ("w.xsd", Schema, true));
        string code = generated.Code;
        Assert.Contains("using System.Xml.Serialization;", code);
        Assert.DoesNotContain("System.Text.Xml.Serialization;", code);
        Assert.Contains("public int Quantity { get; set; }", code);
        Assert.Contains("public bool QuantitySpecified { get; set; }", code, "an optional value type: XmlSerializer's XSpecified");
        Assert.Contains("public bool StatusSpecified { get; set; }", code, "also for attributes (XmlSerializer cannot write Nullable attributes)");
        Assert.Contains("public DateTime Placed { get; set; }", code, "xs:date is a DateTime");
        Assert.Contains("public decimal? Discount { get; set; }", code, "nillable: a Nullable element with IsNullable");
        Assert.Contains("public string[] Items { get; set; } = [];", code, "a choice with an identifier is an array");
        Assert.Contains("ItemsElementName { get; set; } = [];", code);
        Assert.Contains("public int[] Tags { get; set; } = [];", code, "a list attribute is an array");
        Assert.Contains("public global::System.Xml.XmlElement[] Any { get; set; } = [];", code);
        Assert.Contains("public long Count { get; set; }", code);
        Assert.DoesNotContain("DataType = \"integer\"", code, "XmlSerializer allows that DataType on strings only");

        GeneratedCode.From(WcfOptions(), true, ("w.xsd", Schema, true)); // the source generator reads them too
    }

    [TestMethod]
    public void XmlSerializerAndSystemTextXmlAgree()
    {
        GeneratedCode generated = GeneratedCode.From(WcfOptions(), false, ("w.xsd", Schema, true));
        Type type = generated.TypeNamed("Order");

        // System.Text.Xml: the document round-trips (and is valid against the schema and the exported schema).
        object fromSystemTextXml = generated.RoundTrip("Order", Document);
        Assert.IsTrue((bool)GeneratedCode.Get(fromSystemTextXml, "QuantitySpecified")!, "reading a member sets XSpecified");
        Assert.IsFalse((bool)GeneratedCode.Get(fromSystemTextXml, "DueSpecified")!);

        // XmlSerializer: the same.
        object fromXmlSerializer = new SystemXmlSerializer(type).Deserialize(new StringReader(Document))!;
        GeneratedCode.AssertEquivalent(Document, WriteWithXmlSerializer(fromXmlSerializer));

        // Each writes what the other read.
        GeneratedCode.AssertEquivalent(Document, XmlSerializer.Serialize(fromXmlSerializer, type));
        GeneratedCode.AssertEquivalent(Document, WriteWithXmlSerializer(fromSystemTextXml));
        generated.Validate(WriteWithXmlSerializer(fromSystemTextXml));

        // A new object: unset optional members are left out by both.
        object created = generated.Create("Order");
        GeneratedCode.Set(created, "Id", 9);
        GeneratedCode.Set(created, "Placed", new DateTime(2026, 1, 2));
        GeneratedCode.Set(created, "Quantity", 3); // not specified: not written
        GeneratedCode.Set(created, "Tags", null); // (XmlSerializer writes an empty array as tags="")
        string bySystemTextXml = XmlSerializer.Serialize(created, type);
        GeneratedCode.AssertEquivalent(WriteWithXmlSerializer(created), bySystemTextXml);
        Assert.DoesNotContain("quantity", bySystemTextXml);
    }

    [TestMethod]
    public void ContractsDescribeTheSameServiceAsSystemTextXmlSoapOnes()
    {
        foreach ((string wsdl, string what) in new[] { (WsdlImportTests.OrdersWsdl, "document/literal"), (WsdlImportTests.CalculatorWsdl, "rpc/literal") })
        {
            GeneratedCode native = GeneratedCode.From(null, false, ("service.wsdl", wsdl, true));
            GeneratedCode wcf = GeneratedCode.From(WcfOptions(), false, ("service.wsdl", wsdl, true));
            Assert.Contains("[ServiceContract(", wcf.Code, what);
            Assert.Contains("[XmlSerializerFormat(", wcf.Code, what);
            Assert.Contains("using System.ServiceModel;", wcf.Code, what);
            Assert.DoesNotContain("[Soap", wcf.Code, what);

            Type nativeContract = native.Assembly.GetTypes().Single(t => t.IsInterface);
            Type wcfContract = wcf.Assembly.GetTypes().Single(t => t.IsInterface);
#pragma warning disable IL2026 // reflection on generated test contracts
            Assert.AreEqual(Describe(SoapServiceContract.FromType(nativeContract)), Describe(SoapServiceContract.FromType(wcfContract)), what);
#pragma warning restore IL2026

            // WCF builds its own description of the contract (operations, messages, XmlSerializer format).
            var description = System.ServiceModel.Description.ContractDescription.GetContract(wcfContract);
            Assert.AreEqual(SoapServiceContract.FromType(nativeContract).Name, description.Name, what);
            Assert.IsNotEmpty(description.Operations, what);

            GeneratedCode.From(WcfOptions(), true, ("service.wsdl", wsdl, true)); // and the source generator
        }

        // The same envelopes: document style (message contracts in both).
        GeneratedCode orders = GeneratedCode.From(null, false, ("service.wsdl", WsdlImportTests.OrdersWsdl, true));
        GeneratedCode ordersWcf = GeneratedCode.From(WcfOptions(), false, ("service.wsdl", WsdlImportTests.OrdersWsdl, true));
        Assert.AreEqual(Envelope(orders), Envelope(ordersWcf));

        // RPC style: WCF has no message contracts there, so the parts are parameters (as dotnet-svcutil writes them).
        GeneratedCode calculator = GeneratedCode.From(null, false, ("service.wsdl", WsdlImportTests.CalculatorWsdl, true));
        GeneratedCode calculatorWcf = GeneratedCode.From(WcfOptions(), false, ("service.wsdl", WsdlImportTests.CalculatorWsdl, true));
        Assert.Contains("int Add(int x, int y);", calculatorWcf.Code);
        Assert.Contains("Task<int> AddAsync(int x, int y);", calculatorWcf.Code);
        Assert.Contains("[return: MessageParameter(Name = \"sum\")]", calculatorWcf.Code);
        Assert.DoesNotContain("AddRequestMessage", calculatorWcf.Code);
#pragma warning disable IL2026
        SoapOperation add = SoapServiceContract.FromType(calculator.TypeNamed("ICalculator")).FindOperation("Add")!;
        SoapOperation addWcf = SoapServiceContract.FromType(calculatorWcf.TypeNamed("ICalculator")).FindOperation("Add")!;
#pragma warning restore IL2026
        object request = calculator.Create("AddRequestMessage");
        GeneratedCode.Set(request, "X", 2);
        GeneratedCode.Set(request, "Y", 3);
        Assert.AreEqual(SoapSerializer.SerializeRequest(add, [request]), SoapSerializer.SerializeRequest(addWcf, [2, 3]));

        object reply = calculator.Create("AddResponseMessage");
        GeneratedCode.Set(reply, "Sum", 5);
        Assert.AreEqual(SoapSerializer.SerializeReply(add, reply), SoapSerializer.SerializeReply(addWcf, 5));
    }

#pragma warning disable IL2026
    private static string Envelope(GeneratedCode generated)
    {
        SoapOperation operation = SoapServiceContract.FromType(generated.Assembly.GetTypes().Single(t => t.IsInterface)).FindOperation("GetOrder")!;
        object request = generated.Create("GetOrderRequestMessage");
        object body = generated.Create("GetOrder");
        GeneratedCode.Set(body, "Id", 5);
        GeneratedCode.Set(request, "GetOrder", body);
        GeneratedCode.Set(request, "Session", "s1");
        return SoapSerializer.SerializeRequest(operation, [request]);
    }
#pragma warning restore IL2026

    private static string Describe(SoapServiceContract contract) => string.Join("\n",
        new[] { $"{contract.Name} {contract.Namespace}" }.Concat(contract.Operations.OrderBy(o => o.MethodName, StringComparer.Ordinal).Select(o =>
            $"{o.MethodName}: {o.Name} {o.Action} {o.ReplyAction} oneWay={o.IsOneWay} {o.Style} xmlSerializer={o.IsXmlSerializerFormat} " +
            $"{(o.Style == SoapOperationStyle.Rpc ? string.Empty : $"{o.RequestType?.Name} {o.ResponseType?.Name}")} faults={string.Join(",", o.Faults.Select(f => $"{f.DetailType.Name}/{f.Name}/{f.Namespace}/{f.Action}"))}")));
}
