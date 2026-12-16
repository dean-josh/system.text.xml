using System.Reflection;
using XmlNext.Text.Xml.Serialization;
using XmlNext.Text.Xml.Soap;
using System.Xml.Linq;
using System.Xml.Schema;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Tools.Tests;

/// <summary>
/// Code generation from WSDL 1.1: the schema types, one message contract per message, a service contract per port type
/// (XmlNext.Text.Xml.Soap's attributes) and the endpoints. The messages written through the generated contracts must be
/// valid against the WSDL's schemas.
/// </summary>
[TestClass]
public class WsdlImportTests
{
    internal const string OrdersWsdl = """
        <wsdl:definitions xmlns:wsdl="http://schemas.xmlsoap.org/wsdl/" xmlns:soap="http://schemas.xmlsoap.org/wsdl/soap/"
            xmlns:wsam="http://www.w3.org/2007/05/addressing/metadata" xmlns:tns="urn:orders" xmlns:xs="http://www.w3.org/2001/XMLSchema"
            targetNamespace="urn:orders" name="OrderService">
          <wsdl:types>
            <xs:schema targetNamespace="urn:orders" elementFormDefault="qualified">
              <xs:element name="GetOrder">
                <xs:complexType><xs:sequence><xs:element name="id" type="xs:int"/></xs:sequence></xs:complexType>
              </xs:element>
              <xs:element name="GetOrderResponse">
                <xs:complexType><xs:sequence><xs:element name="order" type="tns:order" minOccurs="0"/></xs:sequence></xs:complexType>
              </xs:element>
              <xs:complexType name="order">
                <xs:sequence>
                  <xs:element name="customer" type="xs:string"/>
                  <xs:element name="total" type="xs:decimal"/>
                </xs:sequence>
              </xs:complexType>
              <xs:element name="Ping"><xs:complexType><xs:sequence/></xs:complexType></xs:element>
              <xs:element name="OrderFault">
                <xs:complexType><xs:sequence><xs:element name="reason" type="xs:string"/></xs:sequence></xs:complexType>
              </xs:element>
              <xs:element name="session" type="xs:string"/>
            </xs:schema>
          </wsdl:types>
          <wsdl:message name="GetOrderIn"><wsdl:part name="parameters" element="tns:GetOrder"/></wsdl:message>
          <wsdl:message name="GetOrderOut"><wsdl:part name="parameters" element="tns:GetOrderResponse"/></wsdl:message>
          <wsdl:message name="PingIn"><wsdl:part name="parameters" element="tns:Ping"/></wsdl:message>
          <wsdl:message name="OrderFaultMessage"><wsdl:part name="detail" element="tns:OrderFault"/></wsdl:message>
          <wsdl:message name="SessionHeader"><wsdl:part name="session" element="tns:session"/></wsdl:message>
          <wsdl:portType name="IOrderService">
            <wsdl:documentation>Reads orders.</wsdl:documentation>
            <wsdl:operation name="GetOrder">
              <wsdl:input message="tns:GetOrderIn" wsam:Action="urn:orders/IOrderService/GetOrder"/>
              <wsdl:output message="tns:GetOrderOut" wsam:Action="urn:orders/IOrderService/GetOrderResponse"/>
              <wsdl:fault name="OrderFault" message="tns:OrderFaultMessage" wsam:Action="urn:orders/IOrderService/GetOrderOrderFaultFault"/>
            </wsdl:operation>
            <wsdl:operation name="Ping">
              <wsdl:input message="tns:PingIn"/>
            </wsdl:operation>
          </wsdl:portType>
          <wsdl:binding name="BasicHttpBinding_IOrderService" type="tns:IOrderService">
            <soap:binding transport="http://schemas.xmlsoap.org/soap/http"/>
            <wsdl:operation name="GetOrder">
              <soap:operation soapAction="urn:orders/IOrderService/GetOrder" style="document"/>
              <wsdl:input>
                <soap:header message="tns:SessionHeader" part="session" use="literal"/>
                <soap:body use="literal"/>
              </wsdl:input>
              <wsdl:output><soap:body use="literal"/></wsdl:output>
              <wsdl:fault name="OrderFault"><soap:fault name="OrderFault" use="literal"/></wsdl:fault>
            </wsdl:operation>
            <wsdl:operation name="Ping">
              <soap:operation soapAction="" style="document"/>
              <wsdl:input><soap:body use="literal"/></wsdl:input>
            </wsdl:operation>
          </wsdl:binding>
          <wsdl:service name="OrderService">
            <wsdl:port name="BasicHttpBinding_IOrderService" binding="tns:BasicHttpBinding_IOrderService">
              <soap:address location="http://localhost/orders.svc"/>
            </wsdl:port>
          </wsdl:service>
        </wsdl:definitions>
        """;

    internal const string CalculatorWsdl = """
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
          <message name="SwapRequest"><part name="p" type="tns:pair"/></message>
          <message name="SwapResponse"><part name="result" type="tns:pair"/></message>
          <portType name="Calculator">
            <operation name="Add"><input message="tns:AddRequest"/><output message="tns:AddResponse"/></operation>
            <operation name="Swap"><input message="tns:SwapRequest"/><output message="tns:SwapResponse"/></operation>
          </portType>
          <binding name="CalculatorSoap12" type="tns:Calculator">
            <soap12:binding style="rpc" transport="http://schemas.xmlsoap.org/soap/http"/>
            <operation name="Add">
              <soap12:operation soapAction="urn:calc#Add"/>
              <input><soap12:body use="literal" namespace="urn:calc"/></input>
              <output><soap12:body use="literal" namespace="urn:calc"/></output>
            </operation>
            <operation name="Swap">
              <soap12:operation soapAction="urn:calc#Swap"/>
              <input><soap12:body use="literal" namespace="urn:calc"/></input>
              <output><soap12:body use="literal" namespace="urn:calc"/></output>
            </operation>
          </binding>
          <service name="CalculatorService">
            <port name="CalculatorPort" binding="tns:CalculatorSoap12"><soap12:address location="http://localhost/calc"/></port>
          </service>
        </definitions>
        """;

    private static GeneratedCode Generate(string wsdl, bool sourceGenerator = false) =>
        GeneratedCode.From(null, sourceGenerator, ("service.wsdl", wsdl, true));

#pragma warning disable IL2026 // reflection on generated test contracts
    private static SoapServiceContract Contract(GeneratedCode generated, string interfaceName) => SoapServiceContract.FromType(generated.TypeNamed(interfaceName));
#pragma warning restore IL2026

    /// <summary>The body's first element of an envelope.</summary>
    private static XElement Body(string envelope) =>
        XDocument.Parse(envelope).Root!.Elements().First(e => e.Name.LocalName == "Body").Elements().First();

    /// <summary>Validates an element against the WSDL's schemas (as the generator reads them).</summary>
    private static void AssertValid(GeneratedCode generated, XElement element)
    {
        var warnings = new List<string>();
        XmlSchemaSet set = XmlCodeGenerator.CreateSchemaSet(warnings);
        var wsdl = new WsdlImporter(set, warnings);
        foreach (string path in generated.SchemaPaths)
        {
            wsdl.Load(XmlCodeGenerator.ToUri(path));
        }

        set.Compile();
        var errors = new List<string>();
        new XDocument(new XElement(element)).Validate(set, (_, e) =>
        {
            if (e.Severity == XmlSeverityType.Error)
            {
                errors.Add(e.Message);
            }
        });

        Assert.IsEmpty(errors, $"{string.Join("\n", errors)}\n{element}");
    }

    [TestMethod]
    public void DocumentLiteralServiceWithHeadersFaultsAndOneWay()
    {
        GeneratedCode generated = Generate(OrdersWsdl);
        string code = generated.Code;
        Assert.Contains("[SoapServiceContract(Name = \"IOrderService\", Namespace = \"urn:orders\")]", code);
        Assert.Contains("public partial interface IOrderService", code);
        Assert.Contains("GetOrderResponseMessage GetOrder(GetOrderRequestMessage request);", code);
        Assert.Contains("Task<GetOrderResponseMessage> GetOrderAsync(GetOrderRequestMessage request);", code);
        Assert.Contains("[SoapMessageContract(IsWrapped = false)]", code);
        Assert.Contains("public const string BasicHttpBindingIOrderService = \"http://localhost/orders.svc\";", code);
        Assert.Contains("/// Reads orders.", code);

        SoapServiceContract contract = Contract(generated, "IOrderService");
        Assert.AreEqual("IOrderService", contract.Name);
        Assert.AreEqual("urn:orders", contract.Namespace);

        SoapOperation getOrder = contract.FindOperation("GetOrder")!;
        Assert.AreEqual("urn:orders/IOrderService/GetOrder", getOrder.Action);
        Assert.AreEqual("urn:orders/IOrderService/GetOrderResponse", getOrder.ReplyAction);
        Assert.AreEqual(generated.TypeNamed("OrderFault"), getOrder.Faults.Single().DetailType);
        Assert.AreEqual("urn:orders/IOrderService/GetOrderOrderFaultFault", getOrder.Faults.Single().Action);
        Assert.AreEqual(SoapOperationStyle.Document, getOrder.Style);

        SoapOperation ping = contract.FindOperation("Ping")!;
        Assert.IsTrue(ping.IsOneWay);
        Assert.AreEqual(string.Empty, ping.Action);

        // The request: the header block and the body element, valid against the schema.
        object request = generated.Create("GetOrderRequestMessage");
        object body = generated.Create("GetOrder");
        GeneratedCode.Set(body, "Id", 5);
        GeneratedCode.Set(request, "GetOrder", body);
        GeneratedCode.Set(request, "Session", "s1");
        string envelope = SoapSerializer.SerializeRequest(getOrder, [request]);
        XElement written = Body(envelope);
        Assert.AreEqual(XName.Get("GetOrder", "urn:orders"), written.Name);
        AssertValid(generated, written);
        Assert.Contains(">s1<", envelope);

        // Read back, with another id.
        XDocument changed = XDocument.Parse(envelope);
        changed.Descendants(XName.Get("id", "urn:orders")).Single().Value = "7";
        object read = SoapSerializer.DeserializeRequest(getOrder, changed.ToString())[0]!;
        Assert.AreEqual(7, GeneratedCode.Get(GeneratedCode.Get(read, "GetOrder")!, "Id"));
        Assert.AreEqual("s1", GeneratedCode.Get(read, "Session"));

        // The reply.
        object reply = generated.Create("GetOrderResponseMessage");
        object response = generated.Create("GetOrderResponse");
        object order = generated.Create("Order");
        GeneratedCode.Set(order, "Customer", "Contoso");
        GeneratedCode.Set(order, "Total", 12.5m);
        GeneratedCode.Set(response, "Order", order);
        GeneratedCode.Set(reply, "GetOrderResponse", response);
        string replyEnvelope = SoapSerializer.SerializeReply(getOrder, reply);
        AssertValid(generated, Body(replyEnvelope));
        object readReply = SoapSerializer.DeserializeReply(getOrder, replyEnvelope)!;
        Assert.AreEqual(12.5m, GeneratedCode.Get(GeneratedCode.Get(GeneratedCode.Get(readReply, "GetOrderResponse")!, "Order")!, "Total"));

        object pingRequest = generated.Create("PingRequestMessage");
        GeneratedCode.Set(pingRequest, "Ping", generated.Create("Ping"));
        string pingEnvelope = SoapSerializer.SerializeRequest(ping, [pingRequest]);
        Assert.AreEqual(XName.Get("Ping", "urn:orders"), Body(pingEnvelope).Name);
    }

    [TestMethod]
    public void RpcLiteralServiceOverSoap12()
    {
        GeneratedCode generated = Generate(CalculatorWsdl);
        Assert.Contains("public partial interface ICalculator", generated.Code);
        Assert.Contains("Style = SoapOperationStyle.Rpc", generated.Code);
        Assert.Contains("public const string CalculatorPort = \"http://localhost/calc\";", generated.Code);

        SoapServiceContract contract = Contract(generated, "ICalculator");
        SoapOperation add = contract.FindOperation("Add")!;
        Assert.AreEqual("urn:calc#Add", add.Action);
        Assert.AreEqual(SoapOperationStyle.Rpc, add.Style);

        object request = generated.Create("AddRequestMessage");
        GeneratedCode.Set(request, "X", 2);
        GeneratedCode.Set(request, "Y", 3);
        XElement body = Body(SoapSerializer.SerializeRequest(add, [request]));
        Assert.AreEqual(XName.Get("Add", "urn:calc"), body.Name);
        Assert.AreEqual("2", body.Element("x")?.Value, body.ToString());
        Assert.AreEqual("3", body.Element("y")?.Value, body.ToString());

        object reply = generated.Create("AddResponseMessage");
        GeneratedCode.Set(reply, "Sum", 5);
        string replyEnvelope = SoapSerializer.SerializeReply(add, reply);
        XElement replyBody = Body(replyEnvelope);
        Assert.AreEqual(XName.Get("AddResponse", "urn:calc"), replyBody.Name);
        Assert.AreEqual("5", replyBody.Element("sum")?.Value, replyBody.ToString());
        Assert.AreEqual(5, GeneratedCode.Get(SoapSerializer.DeserializeReply(add, replyEnvelope)!, "Sum"));

        // A part of a complex type: its elements are unqualified (the schema's default form).
        SoapOperation swap = contract.FindOperation("Swap")!;
        object swapRequest = generated.Create("SwapRequestMessage");
        object pair = generated.Create("Pair");
        GeneratedCode.Set(pair, "A", 1);
        GeneratedCode.Set(pair, "B", 2);
        GeneratedCode.Set(swapRequest, "P", pair);
        XElement swapBody = Body(SoapSerializer.SerializeRequest(swap, [swapRequest]));
        Assert.AreEqual("1", swapBody.Element("p")?.Element("a")?.Value, swapBody.ToString());
    }

    [TestMethod]
    public void ImportedWsdlAndSchemaFiles()
    {
        GeneratedCode generated = GeneratedCode.From(null, false,
            ("main.wsdl", """
                <definitions xmlns="http://schemas.xmlsoap.org/wsdl/" xmlns:soap="http://schemas.xmlsoap.org/wsdl/soap/"
                    xmlns:tns="urn:main" xmlns:p="urn:parts" targetNamespace="urn:main">
                  <import namespace="urn:parts" location="parts.wsdl"/>
                  <binding name="Binding" type="p:Lookup">
                    <soap:binding style="document" transport="http://schemas.xmlsoap.org/soap/http"/>
                    <operation name="Find">
                      <soap:operation soapAction="urn:parts/Find"/>
                      <input><soap:body use="literal"/></input>
                      <output><soap:body use="literal"/></output>
                    </operation>
                  </binding>
                  <service name="Lookup"><port name="Port" binding="tns:Binding"><soap:address location="http://localhost/lookup"/></port></service>
                </definitions>
                """, true),
            ("parts.wsdl", """
                <definitions xmlns="http://schemas.xmlsoap.org/wsdl/" xmlns:xs="http://www.w3.org/2001/XMLSchema"
                    xmlns:t="urn:types" xmlns:tns="urn:parts" targetNamespace="urn:parts">
                  <types>
                    <xs:schema targetNamespace="urn:parts" elementFormDefault="qualified">
                      <xs:import namespace="urn:types" schemaLocation="types.xsd"/>
                      <xs:element name="Find"><xs:complexType><xs:sequence><xs:element name="key" type="xs:string"/></xs:sequence></xs:complexType></xs:element>
                      <xs:element name="FindResponse"><xs:complexType><xs:sequence><xs:element name="item" type="t:item" minOccurs="0" maxOccurs="unbounded"/></xs:sequence></xs:complexType></xs:element>
                    </xs:schema>
                  </types>
                  <message name="FindIn"><part name="parameters" element="tns:Find"/></message>
                  <message name="FindOut"><part name="parameters" element="tns:FindResponse"/></message>
                  <portType name="Lookup">
                    <operation name="Find"><input message="tns:FindIn"/><output message="tns:FindOut"/></operation>
                  </portType>
                </definitions>
                """, false),
            ("types.xsd", """
                <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema" targetNamespace="urn:types" elementFormDefault="qualified">
                  <xs:complexType name="item"><xs:sequence><xs:element name="name" type="xs:string"/></xs:sequence></xs:complexType>
                </xs:schema>
                """, false));

        Assert.Contains("[XmlType(\"item\", Namespace = \"urn:types\")]", generated.Code);
        Assert.Contains("public partial interface ILookup", generated.Code);
        Assert.Contains("public static partial class LookupEndpoints", generated.Code);
        SoapOperation find = Contract(generated, "ILookup").FindOperation("Find")!;
        Assert.AreEqual("urn:parts/Find", find.Action);
        Assert.AreEqual("urn:parts", find.Contract.Namespace);
    }

    [TestMethod]
    public void SourceGeneratedServiceContract()
    {
        GeneratedCode generated = Generate(OrdersWsdl, sourceGenerator: true);
        Assert.Contains("[XmlSerializable(typeof(IOrderService))]", generated.Code);

        Type contextType = generated.Assembly.GetTypes().Single(t => t.BaseType == typeof(XmlSerializerContext));
        object context = contextType.GetProperty("Default", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
        var contract = (SoapServiceContract)contextType.GetProperty("IOrderService")!.GetValue(context)!;
        SoapOperation getOrder = contract.FindOperation("GetOrder")!;
        Assert.AreEqual("urn:orders/IOrderService/GetOrder", getOrder.Action);

        object request = generated.Create("GetOrderRequestMessage");
        object body = generated.Create("GetOrder");
        GeneratedCode.Set(body, "Id", 9);
        GeneratedCode.Set(request, "GetOrder", body);
        string envelope = SoapSerializer.SerializeRequest(getOrder, [request]);
        AssertValid(generated, Body(envelope));
        Assert.AreEqual(9, GeneratedCode.Get(GeneratedCode.Get(SoapSerializer.DeserializeRequest(getOrder, envelope)[0]!, "GetOrder")!, "Id"));
    }
}
