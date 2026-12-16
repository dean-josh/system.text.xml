using System.ServiceModel.Description;
using XmlNext.Text.Xml.Soap;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Tools.Tests;

/// <summary>
/// <c>dotnet xmlgen --data-contract</c> on WSDL as WCF publishes it for its default format (DataContractSerializer): wrapped
/// operations become plain-parameter methods, as dotnet-svcutil generates them, and the types are data contracts.
/// </summary>
[TestClass]
public class DataContractWsdlTests
{
    internal const string CalculatorWsdl = """
        <wsdl:definitions name="CalculatorService" targetNamespace="http://tempuri.org/"
            xmlns:wsdl="http://schemas.xmlsoap.org/wsdl/" xmlns:soap="http://schemas.xmlsoap.org/wsdl/soap/"
            xmlns:xsd="http://www.w3.org/2001/XMLSchema" xmlns:tns="http://tempuri.org/">
          <wsdl:types>
            <xsd:schema targetNamespace="http://tempuri.org/" elementFormDefault="qualified" xmlns:q1="urn:dc-calc">
              <xsd:import namespace="urn:dc-calc"/>
              <xsd:element name="Add">
                <xsd:complexType>
                  <xsd:sequence>
                    <xsd:element minOccurs="0" name="a" type="xsd:int"/>
                    <xsd:element minOccurs="0" name="b" type="xsd:int"/>
                  </xsd:sequence>
                </xsd:complexType>
              </xsd:element>
              <xsd:element name="AddResponse">
                <xsd:complexType>
                  <xsd:sequence><xsd:element minOccurs="0" name="AddResult" type="xsd:int"/></xsd:sequence>
                </xsd:complexType>
              </xsd:element>
              <xsd:element name="Submit">
                <xsd:complexType>
                  <xsd:sequence><xsd:element minOccurs="0" name="order" nillable="true" type="q1:Order"/></xsd:sequence>
                </xsd:complexType>
              </xsd:element>
              <xsd:element name="SubmitResponse">
                <xsd:complexType>
                  <xsd:sequence><xsd:element minOccurs="0" name="SubmitResult" nillable="true" type="xsd:string"/></xsd:sequence>
                </xsd:complexType>
              </xsd:element>
              <xsd:element name="Ping">
                <xsd:complexType><xsd:sequence/></xsd:complexType>
              </xsd:element>
            </xsd:schema>
            <xsd:schema targetNamespace="urn:dc-calc" elementFormDefault="qualified" xmlns:tns="urn:dc-calc">
              <xsd:complexType name="Order">
                <xsd:sequence>
                  <xsd:element minOccurs="0" name="Id" type="xsd:int"/>
                  <xsd:element minOccurs="0" name="Note" nillable="true" type="xsd:string"/>
                </xsd:sequence>
              </xsd:complexType>
              <xsd:element name="Order" nillable="true" type="tns:Order"/>
              <xsd:complexType name="CalcFault">
                <xsd:sequence><xsd:element minOccurs="0" name="Reason" nillable="true" type="xsd:string"/></xsd:sequence>
              </xsd:complexType>
              <xsd:element name="CalcFault" nillable="true" type="tns:CalcFault"/>
            </xsd:schema>
          </wsdl:types>
          <wsdl:message name="ICalculator_Add_InputMessage"><wsdl:part name="parameters" element="tns:Add"/></wsdl:message>
          <wsdl:message name="ICalculator_Add_OutputMessage"><wsdl:part name="parameters" element="tns:AddResponse"/></wsdl:message>
          <wsdl:message name="ICalculator_Submit_InputMessage"><wsdl:part name="parameters" element="tns:Submit"/></wsdl:message>
          <wsdl:message name="ICalculator_Submit_OutputMessage"><wsdl:part name="parameters" element="tns:SubmitResponse"/></wsdl:message>
          <wsdl:message name="ICalculator_Submit_CalcFaultFault_FaultMessage"><wsdl:part name="detail" element="q1:CalcFault" xmlns:q1="urn:dc-calc"/></wsdl:message>
          <wsdl:message name="ICalculator_Ping_InputMessage"><wsdl:part name="parameters" element="tns:Ping"/></wsdl:message>
          <wsdl:portType name="ICalculator">
            <wsdl:operation name="Add">
              <wsdl:input message="tns:ICalculator_Add_InputMessage"/>
              <wsdl:output message="tns:ICalculator_Add_OutputMessage"/>
            </wsdl:operation>
            <wsdl:operation name="Submit">
              <wsdl:input message="tns:ICalculator_Submit_InputMessage"/>
              <wsdl:output message="tns:ICalculator_Submit_OutputMessage"/>
              <wsdl:fault name="CalcFaultFault" message="tns:ICalculator_Submit_CalcFaultFault_FaultMessage"/>
            </wsdl:operation>
            <wsdl:operation name="Ping">
              <wsdl:input message="tns:ICalculator_Ping_InputMessage"/>
            </wsdl:operation>
          </wsdl:portType>
          <wsdl:binding name="BasicHttpBinding_ICalculator" type="tns:ICalculator">
            <soap:binding transport="http://schemas.xmlsoap.org/soap/http"/>
            <wsdl:operation name="Add">
              <soap:operation soapAction="http://tempuri.org/ICalculator/Add" style="document"/>
              <wsdl:input><soap:body use="literal"/></wsdl:input>
              <wsdl:output><soap:body use="literal"/></wsdl:output>
            </wsdl:operation>
            <wsdl:operation name="Submit">
              <soap:operation soapAction="http://tempuri.org/ICalculator/Submit" style="document"/>
              <wsdl:input><soap:body use="literal"/></wsdl:input>
              <wsdl:output><soap:body use="literal"/></wsdl:output>
              <wsdl:fault name="CalcFaultFault"><soap:fault name="CalcFaultFault" use="literal"/></wsdl:fault>
            </wsdl:operation>
            <wsdl:operation name="Ping">
              <soap:operation soapAction="http://tempuri.org/ICalculator/Ping" style="document"/>
              <wsdl:input><soap:body use="literal"/></wsdl:input>
            </wsdl:operation>
          </wsdl:binding>
          <wsdl:service name="CalculatorService">
            <wsdl:port name="BasicHttpBinding_ICalculator" binding="tns:BasicHttpBinding_ICalculator">
              <soap:address location="http://localhost/calculator.svc"/>
            </wsdl:port>
          </wsdl:service>
        </wsdl:definitions>
        """;

    private static XmlCodeGeneratorOptions Options(bool wcf = false, bool clients = false) =>
        new() { Namespace = "Dcw.Test" + Guid.NewGuid().ToString("N").Substring(0, 8), DataContract = true, Wcf = wcf, GenerateClients = clients };

#pragma warning disable IL2026, IL3050 // reflection on generated test contracts
    private static SoapServiceContract Contract(GeneratedCode generated) => SoapServiceContract.FromType(generated.TypeNamed("ICalculator"));
#pragma warning restore IL2026, IL3050

    private static XElement Body(string envelope) =>
        XDocument.Parse(envelope).Root!.Elements().First(e => e.Name.LocalName == "Body").Elements().First();

    /// <summary>Validates an element against the WSDL's schemas.</summary>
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
    public void WrappedOperationsTakeParameters()
    {
        GeneratedCode generated = GeneratedCode.From(Options(clients: true), true, ("calculator.wsdl", CalculatorWsdl, true));
        string code = generated.Code;
        Assert.Contains("class CalculatorClient", code, "the generated client compiles with plain-parameter operations");
        Assert.DoesNotContain("not data contracts", string.Join("\n", generated.Result.Warnings));
        Assert.Contains("[SoapDataContractFormat]", code);
        Assert.Contains("int Add(int a, int b);", code);
        Assert.Contains("Task<int> AddAsync(int a, int b);", code);
        Assert.Contains("string? Submit(Order? order);", code);
        Assert.Contains("void Ping();", code);
        Assert.Contains("SoapFaultContract(typeof(CalcFault)", code);
        Assert.Contains("[DataContract(Name = \"Order\", Namespace = \"urn:dc-calc\"", code);
        Assert.DoesNotContain("class Add\n", code, "the wrappers are the parameters, not types");
        Assert.DoesNotContain("class AddResponse", code);
        Assert.DoesNotContain("RequestMessage", code, "no message contracts");

        // The messages are WCF's: the wrapper in the contract's namespace, the parameters in it, DataContractSerializer's rules.
        SoapServiceContract contract = Contract(generated);
        SoapOperation add = contract.FindOperation("Add")!;
        Assert.IsFalse(add.IsXmlSerializerFormat);
        Assert.AreEqual("http://tempuri.org/ICalculator/Add", add.Action);
        XElement addBody = Body(SoapSerializer.SerializeRequest(add, [2, 3]));
        GeneratedCode.AssertEquivalent("""<Add xmlns="http://tempuri.org/"><a>2</a><b>3</b></Add>""", addBody.ToString());
        AssertValid(generated, addBody);
        XElement addReply = Body(SoapSerializer.SerializeReply(add, 5));
        GeneratedCode.AssertEquivalent("""<AddResponse xmlns="http://tempuri.org/"><AddResult>5</AddResult></AddResponse>""", addReply.ToString());
        AssertValid(generated, addReply);
        object?[] read = SoapSerializer.DeserializeRequest(add, SoapSerializer.SerializeRequest(add, [2, 3]));
        Assert.AreEqual(3, read[1]);

        SoapOperation submit = contract.FindOperation("Submit")!;
        object order = generated.Create("Order");
        GeneratedCode.Set(order, "Id", 9);
        XElement submitBody = Body(SoapSerializer.SerializeRequest(submit, [order]));
        AssertValid(generated, submitBody);
        Assert.AreEqual("9", submitBody.Descendants().Single(e => e.Name.LocalName == "Id").Value);
        Assert.AreEqual("true", submitBody.Descendants().Single(e => e.Name.LocalName == "Note").Attribute(XName.Get("nil", "http://www.w3.org/2001/XMLSchema-instance"))?.Value, "a null data member is xsi:nil");
        AssertValid(generated, Body(SoapSerializer.SerializeReply(submit, "ok")));
        Assert.IsNotNull(submit.FindFault(generated.TypeNamed("CalcFault")));

        Assert.IsTrue(contract.FindOperation("Ping")!.IsOneWay);
    }

    [TestMethod]
    public void WcfContractsUseItsDefaultFormat()
    {
        GeneratedCode generated = GeneratedCode.From(Options(wcf: true), false, ("calculator.wsdl", CalculatorWsdl, true));
        string code = generated.Code;
        Assert.Contains("[ServiceContract(", code);
        Assert.DoesNotContain("XmlSerializerFormat", code, "DataContractSerializer is WCF's default format");
        Assert.Contains("int Add(int a, int b);", code);

        // WCF describes it with its DataContractSerializer formatter, and XmlNext.Text.Xml writes the same messages as for
        // the native contract.
        Type type = generated.TypeNamed("ICalculator");
        ContractDescription description = ContractDescription.GetContract(type);
        Assert.IsTrue(description.Operations.Find("Add").OperationBehaviors.OfType<DataContractSerializerOperationBehavior>().Any());
        Assert.IsTrue(description.Operations.Find("Ping").IsOneWay);

        SoapOperation add = Contract(generated).FindOperation("Add")!;
        Assert.IsFalse(add.IsXmlSerializerFormat);
        GeneratedCode.AssertEquivalent("""<Add xmlns="http://tempuri.org/"><a>2</a><b>3</b></Add>""", Body(SoapSerializer.SerializeRequest(add, [2, 3])).ToString());
    }

    [TestMethod]
    public void NotWrappedOperationsAreMessageContracts()
    {
        // A wrapper in another namespace than the contract's is not WCF's wrapped form: message contracts, as before.
        string wsdl = CalculatorWsdl.Replace("""<xsd:schema targetNamespace="http://tempuri.org/" elementFormDefault="qualified" xmlns:q1="urn:dc-calc">""",
            """<xsd:schema targetNamespace="urn:other" elementFormDefault="qualified" xmlns:q1="urn:dc-calc">""")
            .Replace("element=\"tns:AddResponse\"", "element=\"o:AddResponse\" xmlns:o=\"urn:other\"")
            .Replace("element=\"tns:Add\"", "element=\"o:Add\" xmlns:o=\"urn:other\"")
            .Replace("element=\"tns:SubmitResponse\"", "element=\"o:SubmitResponse\" xmlns:o=\"urn:other\"")
            .Replace("element=\"tns:Submit\"", "element=\"o:Submit\" xmlns:o=\"urn:other\"")
            .Replace("element=\"tns:Ping\"", "element=\"o:Ping\" xmlns:o=\"urn:other\"");
        Assert.DoesNotContain("tns:Add", wsdl);
        GeneratedCode generated = GeneratedCode.From(Options(), true, ("calculator.wsdl", wsdl, true));
        Assert.Contains("AddRequestMessage", generated.Code);
        Assert.Contains("[SoapDataContractFormat]", generated.Code);

        SoapOperation add = Contract(generated).FindOperation("Add")!;
        Assert.IsFalse(add.IsXmlSerializerFormat);
        object request = generated.Create("AddRequestMessage");
        object wrapper = generated.Create("Add");
        GeneratedCode.Set(wrapper, "a", 2);
        GeneratedCode.Set(wrapper, "b", 3);
        GeneratedCode.Set(request, "Add", wrapper);
        XElement body = Body(SoapSerializer.SerializeRequest(add, [request]));
        GeneratedCode.AssertEquivalent("""<Add xmlns="urn:other"><a>2</a><b>3</b></Add>""", body.ToString());
        AssertValid(generated, body);
    }
}
